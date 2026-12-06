using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MilkFrog
{
    internal enum SoundMode
    {
        Mokugyo = 0,
        SingleRing = 1,
        SequentialRing = 2,
        NotFat = 3,
        Ao = 4,
        Gua = 5
    }

    /// <summary>
    /// Zero-dependency, non-blocking, multi-track sound effect player.
    /// Runs all MP3 MCI aliases on a single dedicated STA worker thread so UI-thread
    /// Play() calls return in &lt;0.01ms and never stutter animations.
    /// </summary>
    internal sealed class SoundEffectPlayer : IDisposable
    {
        // Track 0 = mokugyo, Tracks 1..10 = ring_1..ring_10,
        // Track 11 = kskbl, Track 12 = zdjd, Track 13 = ao, Track 14 = gua
        // Laugh uses a dedicated 4-channel pool; Piano uses 8 polyphonic channels (C4..C5)
        private const int TrackCount = 15;
        private const int TrackMokugyo = 0;
        private const int TrackRing1 = 1;
        private const int TrackKskbl = 11;
        private const int TrackZdjd = 12;
        private const int TrackAo = 13;
        private const int TrackGua = 14;
        private const int LaughChannelCount = 4;
        private const int PianoNoteCount = 8;
        private const int PolyVoices = 4;

        private readonly string[] _filePaths = new string[TrackCount];
        private readonly string[,] _mciAliases = new string[TrackCount, PolyVoices];
        private readonly int[] _voiceCounts = new int[TrackCount];
        private readonly int[] _nextVoice = new int[TrackCount];
        private readonly bool[] _isWav = new bool[TrackCount];
        private readonly byte[][] _wavBuffers = new byte[TrackCount][];
        private readonly GCHandle[] _wavPins = new GCHandle[TrackCount];

        private readonly string _laughPath;
        private readonly string[] _laughAliases = new string[LaughChannelCount];
        private readonly int[] _laughCmd = new int[LaughChannelCount]; // 0=none, 1=play, 2=stop
        private readonly bool[] _laughInUse = new bool[LaughChannelCount];
        private int _nextLaughChannel;

        private readonly string[] _pianoPaths = new string[PianoNoteCount];
        private readonly string[,] _pianoAliases = new string[PianoNoteCount, PolyVoices];
        private readonly int[] _pianoNextVoice = new int[PianoNoteCount];
        private int _pendingPianoMask;

        private readonly ConcurrentQueue<int> _pendingTracks = new ConcurrentQueue<int>();
        private readonly AutoResetEvent _playSignal;
        private readonly Thread _workerThread;
        private volatile bool _disposed;
        private int _pendingStopAllLaughs = 0;
        private bool _muted;

        private SoundMode _mode = SoundMode.Gua;
        private int _ringSeqIndex = 0;   // 0..9 -> tracks 1..10
        private int _notFatSeqIndex = 0; // 0 -> kskbl, 1 -> zdjd

        public bool Muted
        {
            get { return _muted; }
            set
            {
                _muted = value;
                if (value)
                {
                    StopAllLaughs();
                }
            }
        }

        public SoundMode Mode
        {
            get { return _mode; }
            set
            {
                _mode = value;
                if (value == SoundMode.SequentialRing)
                {
                    _ringSeqIndex = 0;
                }
                else if (value == SoundMode.NotFat)
                {
                    _notFatSeqIndex = 0;
                }
            }
        }

        public SoundEffectPlayer(
            string mokugyoPath,
            string[] ringPaths,
            string kskblPath,
            string zdjdPath,
            string aoPath,
            string guaPath,
            string laughPath,
            string[] pianoPaths)
        {
            string prefix = "mf_" + Guid.NewGuid().ToString("N").Substring(0, 8) + "_";

            _filePaths[0] = mokugyoPath;
            for (int i = 0; i < 10; i++)
            {
                _filePaths[i + 1] = (ringPaths != null && i < ringPaths.Length) ? ringPaths[i] : null;
            }
            _filePaths[TrackKskbl] = kskblPath;
            _filePaths[TrackZdjd] = zdjdPath;
            _filePaths[TrackAo] = aoPath;
            _filePaths[TrackGua] = guaPath;

            if (!string.IsNullOrEmpty(laughPath) && File.Exists(laughPath))
            {
                _laughPath = laughPath;
                for (int c = 0; c < LaughChannelCount; c++)
                {
                    _laughAliases[c] = prefix + "laugh_" + c;
                }
            }

            bool hasMciTrack = (_laughPath != null);

            if (pianoPaths != null)
            {
                for (int n = 0; n < PianoNoteCount && n < pianoPaths.Length; n++)
                {
                    if (!string.IsNullOrEmpty(pianoPaths[n]) && File.Exists(pianoPaths[n]))
                    {
                        _pianoPaths[n] = pianoPaths[n];
                        for (int v = 0; v < PolyVoices; v++)
                        {
                            _pianoAliases[n, v] = prefix + "piano_" + n + "_" + v;
                        }
                        hasMciTrack = true;
                    }
                }
            }
            for (int i = 0; i < TrackCount; i++)
            {
                string path = _filePaths[i];
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    _filePaths[i] = null;
                    continue;
                }

                string ext = Path.GetExtension(path);
                if (string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase))
                {
                    _isWav[i] = true;
                    _wavBuffers[i] = File.ReadAllBytes(path);
                    _wavPins[i] = GCHandle.Alloc(_wavBuffers[i], GCHandleType.Pinned);
                }
                else
                {
                    _isWav[i] = false;
                    // Short tap SFX get 4-voice polyphony so rapid clicks & multi-frog taps overlap naturally
                    int voices = (i == TrackMokugyo || i == TrackRing1 || i == TrackAo || i == TrackGua)
                        ? PolyVoices
                        : 1;
                    _voiceCounts[i] = voices;
                    for (int v = 0; v < voices; v++)
                    {
                        _mciAliases[i, v] = prefix + i + "_" + v;
                    }
                    hasMciTrack = true;
                }
            }

            if (hasMciTrack)
            {
                _playSignal = new AutoResetEvent(false);
                _workerThread = new Thread(MciWorkerLoop)
                {
                    IsBackground = true,
                    Name = "MilkFrogAudio"
                };
                _workerThread.SetApartmentState(ApartmentState.STA);
                _workerThread.Start();
            }
        }

        public void Play()
        {
            if (_disposed || Muted)
            {
                return;
            }

            int trackIndex;
            switch (_mode)
            {
                case SoundMode.SingleRing:
                    trackIndex = 1;
                    break;
                case SoundMode.SequentialRing:
                    trackIndex = 1 + _ringSeqIndex;
                    _ringSeqIndex = (_ringSeqIndex + 1) % 10;
                    break;
                case SoundMode.NotFat:
                    trackIndex = (_notFatSeqIndex == 0) ? TrackKskbl : TrackZdjd;
                    _notFatSeqIndex = 1 - _notFatSeqIndex;
                    break;
                case SoundMode.Ao:
                    trackIndex = TrackAo;
                    break;
                case SoundMode.Gua:
                    trackIndex = TrackGua;
                    break;
                default:
                    trackIndex = 0;
                    break;
            }

            PlayTrack(trackIndex);
        }

        /// <summary>
        /// Starts laugh.mp3 on an independent channel and returns the channel token (0..3), or -1 if muted/unavailable.
        /// </summary>
        public int PlayLaugh()
        {
            if (_disposed || _muted || _laughPath == null || _playSignal == null)
            {
                return -1;
            }

            // Pick a free channel so multiple frogs can laugh independently without cutting each other off
            int ch = -1;
            for (int i = 0; i < LaughChannelCount; i++)
            {
                if (!_laughInUse[i])
                {
                    ch = i;
                    break;
                }
            }
            if (ch < 0)
            {
                ch = _nextLaughChannel;
                _nextLaughChannel = (_nextLaughChannel + 1) % LaughChannelCount;
            }

            _laughInUse[ch] = true;
            Interlocked.Exchange(ref _laughCmd[ch], 1);
            _playSignal.Set();
            return ch;
        }

        public void StopLaugh(int channel)
        {
            if (_disposed || channel < 0 || channel >= LaughChannelCount)
            {
                return;
            }

            _laughInUse[channel] = false;
            if (_playSignal != null)
            {
                Interlocked.Exchange(ref _laughCmd[channel], 2);
                _playSignal.Set();
            }
        }

        /// <summary>
        /// Polyphonic piano note trigger (0=C4 .. 7=C5). Uses a lock-free bitmask so chords and rapid arpeggios never drop notes.
        /// </summary>
        public void PlayPianoNote(int noteIndex)
        {
            if (_disposed || _muted || noteIndex < 0 || noteIndex >= PianoNoteCount)
            {
                return;
            }

            if (_pianoPaths[noteIndex] == null || _playSignal == null)
            {
                return;
            }

            int bit = 1 << noteIndex;
            int prev, next;
            do
            {
                prev = _pendingPianoMask;
                next = prev | bit;
            } while (Interlocked.CompareExchange(ref _pendingPianoMask, next, prev) != prev);

            _playSignal.Set();
        }

        public void StopAllLaughs()
        {
            if (_disposed)
            {
                return;
            }

            for (int i = 0; i < LaughChannelCount; i++)
            {
                _laughInUse[i] = false;
            }

            if (_playSignal != null)
            {
                Interlocked.Exchange(ref _pendingStopAllLaughs, 1);
                _playSignal.Set();
            }
        }

        private void PlayTrack(int trackIndex)
        {
            if (trackIndex < 0 || trackIndex >= TrackCount || _filePaths[trackIndex] == null)
            {
                return;
            }

            if (_isWav[trackIndex])
            {
                if (_wavPins[trackIndex].IsAllocated)
                {
                    NativeMethods.PlaySound(
                        _wavPins[trackIndex].AddrOfPinnedObject(),
                        IntPtr.Zero,
                        NativeMethods.SND_MEMORY | NativeMethods.SND_ASYNC | NativeMethods.SND_NODEFAULT);
                }
            }
            else if (_playSignal != null)
            {
                // Cap queue depth so frantic clicking stays responsive without building lag
                if (_pendingTracks.Count < 8)
                {
                    _pendingTracks.Enqueue(trackIndex);
                }
                _playSignal.Set();
            }
        }

        private void MciWorkerLoop()
        {
            StringBuilder sb = new StringBuilder(128);
            bool[,] opened = new bool[TrackCount, PolyVoices];
            bool[] laughOpened = new bool[LaughChannelCount];
            bool[,] pianoOpened = new bool[PianoNoteCount, PolyVoices];

            // Pre-open voice 0 of each track for instant first click; extra polyphony voices open lazily
            for (int i = 0; i < TrackCount; i++)
            {
                if (_filePaths[i] == null || _isWav[i] || _voiceCounts[i] <= 0)
                {
                    continue;
                }

                string openCmd = string.Format("open \"{0}\" type mpegvideo alias {1}", _filePaths[i], _mciAliases[i, 0]);
                if (NativeMethods.mciSendString(openCmd, sb, sb.Capacity, IntPtr.Zero) == 0)
                {
                    opened[i, 0] = true;
                }
            }

            // Pre-open channel 0 for instant first laugh; channels 1..3 open lazily when multiple frogs laugh
            if (_laughPath != null)
            {
                string openCmd = string.Format("open \"{0}\" type mpegvideo alias {1}", _laughPath, _laughAliases[0]);
                if (NativeMethods.mciSendString(openCmd, sb, sb.Capacity, IntPtr.Zero) == 0)
                {
                    laughOpened[0] = true;
                }
            }

            // Pre-open voice 0 of all 8 piano notes for zero-latency first strike; voices 1..3 open lazily
            for (int n = 0; n < PianoNoteCount; n++)
            {
                if (_pianoPaths[n] != null)
                {
                    string openCmd = string.Format("open \"{0}\" type mpegvideo alias {1}", _pianoPaths[n], _pianoAliases[n, 0]);
                    if (NativeMethods.mciSendString(openCmd, sb, sb.Capacity, IntPtr.Zero) == 0)
                    {
                        pianoOpened[n, 0] = true;
                    }
                }
            }

            try
            {
                while (!_disposed)
                {
                    _playSignal.WaitOne();
                    if (_disposed)
                    {
                        break;
                    }

                    if (Interlocked.Exchange(ref _pendingStopAllLaughs, 0) != 0)
                    {
                        for (int c = 0; c < LaughChannelCount; c++)
                        {
                            Interlocked.Exchange(ref _laughCmd[c], 0);
                            if (laughOpened[c])
                            {
                                NativeMethods.mciSendString(string.Format("stop {0}", _laughAliases[c]), sb, sb.Capacity, IntPtr.Zero);
                            }
                        }
                    }

                    // Process independent laugh channels
                    for (int c = 0; c < LaughChannelCount; c++)
                    {
                        int cmd = Interlocked.Exchange(ref _laughCmd[c], 0);
                        if (cmd == 1 && _laughPath != null)
                        {
                            if (!laughOpened[c])
                            {
                                string openCmd = string.Format("open \"{0}\" type mpegvideo alias {1}", _laughPath, _laughAliases[c]);
                                if (NativeMethods.mciSendString(openCmd, sb, sb.Capacity, IntPtr.Zero) == 0)
                                {
                                    laughOpened[c] = true;
                                }
                            }

                            if (laughOpened[c])
                            {
                                // Stop short tap voice clips on the triggering tap so they don't talk over laugh
                                StopAllVoices(TrackKskbl, opened, sb);
                                StopAllVoices(TrackZdjd, opened, sb);
                                StopAllVoices(TrackAo, opened, sb);
                                StopAllVoices(TrackGua, opened, sb);

                                NativeMethods.mciSendString(string.Format("play {0} from 0", _laughAliases[c]), sb, sb.Capacity, IntPtr.Zero);
                            }
                        }
                        else if (cmd == 2 && laughOpened[c])
                        {
                            NativeMethods.mciSendString(string.Format("stop {0}", _laughAliases[c]), sb, sb.Capacity, IntPtr.Zero);
                        }
                    }

                    // Process polyphonic piano notes (4-voice round-robin per key so repeated strikes ring out)
                    int pianoMask = Interlocked.Exchange(ref _pendingPianoMask, 0);
                    if (pianoMask != 0)
                    {
                        for (int n = 0; n < PianoNoteCount; n++)
                        {
                            if ((pianoMask & (1 << n)) != 0 && _pianoPaths[n] != null)
                            {
                                int v = _pianoNextVoice[n];
                                _pianoNextVoice[n] = (v + 1) % PolyVoices;

                                if (!pianoOpened[n, v])
                                {
                                    string openCmd = string.Format("open \"{0}\" type mpegvideo alias {1}", _pianoPaths[n], _pianoAliases[n, v]);
                                    if (NativeMethods.mciSendString(openCmd, sb, sb.Capacity, IntPtr.Zero) == 0)
                                    {
                                        pianoOpened[n, v] = true;
                                    }
                                }

                                if (pianoOpened[n, v])
                                {
                                    NativeMethods.mciSendString(string.Format("play {0} from 0", _pianoAliases[n, v]), sb, sb.Capacity, IntPtr.Zero);
                                }
                            }
                        }
                    }

                    // Process queued tap sounds with round-robin polyphony (does NOT interrupt laugh channels!)
                    int idx;
                    while (_pendingTracks.TryDequeue(out idx))
                    {
                        if (idx < 0 || idx >= TrackCount || _filePaths[idx] == null || _voiceCounts[idx] <= 0)
                        {
                            continue;
                        }

                        // Interrupt the paired voice line in "我真没胖" mode so voices don't babble over each other
                        if (idx == TrackKskbl)
                        {
                            StopAllVoices(TrackZdjd, opened, sb);
                        }
                        else if (idx == TrackZdjd)
                        {
                            StopAllVoices(TrackKskbl, opened, sb);
                        }

                        int voiceCount = _voiceCounts[idx];
                        int v = _nextVoice[idx];
                        _nextVoice[idx] = (v + 1) % voiceCount;

                        if (!opened[idx, v])
                        {
                            string openCmd = string.Format("open \"{0}\" type mpegvideo alias {1}", _filePaths[idx], _mciAliases[idx, v]);
                            if (NativeMethods.mciSendString(openCmd, sb, sb.Capacity, IntPtr.Zero) == 0)
                            {
                                opened[idx, v] = true;
                            }
                        }

                        if (opened[idx, v])
                        {
                            string playCmd = string.Format("play {0} from 0", _mciAliases[idx, v]);
                            NativeMethods.mciSendString(playCmd, sb, sb.Capacity, IntPtr.Zero);
                        }
                    }
                }
            }
            finally
            {
                for (int i = 0; i < TrackCount; i++)
                {
                    int vc = _voiceCounts[i];
                    for (int v = 0; v < vc; v++)
                    {
                        if (opened[i, v])
                        {
                            NativeMethods.mciSendString(string.Format("close {0}", _mciAliases[i, v]), sb, sb.Capacity, IntPtr.Zero);
                        }
                    }
                }
                for (int c = 0; c < LaughChannelCount; c++)
                {
                    if (laughOpened[c])
                    {
                        NativeMethods.mciSendString(string.Format("close {0}", _laughAliases[c]), sb, sb.Capacity, IntPtr.Zero);
                    }
                }
                for (int n = 0; n < PianoNoteCount; n++)
                {
                    for (int v = 0; v < PolyVoices; v++)
                    {
                        if (pianoOpened[n, v])
                        {
                            NativeMethods.mciSendString(string.Format("close {0}", _pianoAliases[n, v]), sb, sb.Capacity, IntPtr.Zero);
                        }
                    }
                }
            }
        }

        private void StopAllVoices(int trackIdx, bool[,] opened, StringBuilder sb)
        {
            int vc = _voiceCounts[trackIdx];
            for (int v = 0; v < vc; v++)
            {
                if (opened[trackIdx, v])
                {
                    NativeMethods.mciSendString(string.Format("stop {0}", _mciAliases[trackIdx, v]), sb, sb.Capacity, IntPtr.Zero);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_playSignal != null)
            {
                _playSignal.Set();
            }

            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(500);
            }

            if (_playSignal != null)
            {
                _playSignal.Dispose();
            }

            bool anyWav = false;
            for (int i = 0; i < TrackCount; i++)
            {
                if (_wavPins[i].IsAllocated)
                {
                    anyWav = true;
                    _wavPins[i].Free();
                }
                _wavBuffers[i] = null;
            }

            if (anyWav)
            {
                NativeMethods.PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
            }
        }
    }
}
