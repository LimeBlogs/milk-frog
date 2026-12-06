using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace MilkFrog
{
    /// <summary>
    /// Manages shared heavyweight assets (source sprite, audio engine, single tray icon, About dialog)
    /// across all spawned PetForm instances so cloning extra pets adds almost zero memory.
    /// </summary>
    internal sealed class PetAppContext : ApplicationContext
    {
        private static readonly string[] PianoNoteFiles = new[]
        {
            "C4.mp3", "D4.mp3", "E4.mp3", "F4.mp3", "G4.mp3", "A4.mp3", "B4.mp3", "C5.mp3"
        };

        private static readonly string[] PianoNoteLabels = new[]
        {
            "Do", "Re", "Mi", "Fa", "Sol", "La", "Si", "Do↑"
        };

        private readonly List<PetForm> _pets = new List<PetForm>();
        private readonly List<PetForm> _pianoPets = new List<PetForm>();
        private readonly Random _rng = new Random();
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _trayMenu;
        private readonly ContextMenuStrip _petCloseMenu;
        private readonly ToolStripMenuItem _closeThisItem;
        private readonly ToolStripMenuItem _pianoModeItem;
        private readonly ToolStripMenuItem _trayTopMostItem;
        private readonly ToolStripMenuItem _trayMuteItem;
        private readonly List<ToolStripMenuItem> _traySoundItems = new List<ToolStripMenuItem>();
        private readonly List<ToolStripMenuItem> _traySizeItems = new List<ToolStripMenuItem>();
        private readonly List<ToolStripMenuItem> _trayFeelItems = new List<ToolStripMenuItem>();

        private PetForm _menuTargetPet;
        private Bitmap _sourceOriginal;
        private SoundEffectPlayer _sound;
        private IntPtr _trayIconHandle;
        private AboutForm _aboutForm;
        private bool _exiting;
        private bool _closingPianoGroup;

        public Bitmap SourceOriginal { get { return _sourceOriginal; } }
        public SoundEffectPlayer Sound { get { return _sound; } }
        public bool IsTopMost { get; private set; }
        public int CurrentPetSize { get; private set; }
        public int CurrentPresetIndex { get; private set; }
        public int PetCount { get { return _pets.Count; } }

        public PetAppContext()
        {
            IsTopMost = true;
            CurrentPetSize = 180;
            CurrentPresetIndex = 1;

            using (var raw = ResourceLoader.LoadBitmap("main_body.png"))
            {
                if (raw == null)
                {
                    MessageBox.Show(
                        "找不到宠物图片：main_body.png",
                        "MilkFrog",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    Environment.Exit(1);
                }

                _sourceOriginal = ConvertToPArgb(raw, raw.Width, raw.Height);
            }

            string mokugyoPath = ResourceLoader.EnsureAudioFile("mokugyo.mp3");
            string[] ringPaths = new string[10];
            for (int i = 0; i < 10; i++)
            {
                ringPaths[i] = ResourceLoader.EnsureAudioFile("ring_" + (i + 1) + ".mp3");
            }
            string kskblPath = ResourceLoader.EnsureAudioFile("kskbl.mp3");
            string zdjdPath = ResourceLoader.EnsureAudioFile("zdjd.mp3");
            string aoPath = ResourceLoader.EnsureAudioFile("ao.mp3");
            string guaPath = ResourceLoader.EnsureAudioFile("gua.mp3");
            string laughAudioPath = ResourceLoader.EnsureAudioFile("laugh.mp3");
            string[] pianoPaths = new string[PianoNoteFiles.Length];
            for (int i = 0; i < PianoNoteFiles.Length; i++)
            {
                pianoPaths[i] = ResourceLoader.EnsureAudioFile(PianoNoteFiles[i]);
            }

            _sound = new SoundEffectPlayer(mokugyoPath, ringPaths, kskblPath, zdjdPath, aoPath, guaPath, laughAudioPath, pianoPaths);

            // Single shared system tray menu holding ALL configuration options
            _trayMenu = new ContextMenuStrip();

            var addOneItem = new ToolStripMenuItem("加一");
            addOneItem.Click += (s, e) => SpawnPet(_pets.Count > 0 ? _pets[_pets.Count - 1] : null);

            var addCenterItem = new ToolStripMenuItem("在正中间加一");
            addCenterItem.Click += (s, e) => SpawnPetAtCenter();

            _pianoModeItem = new ToolStripMenuItem("钢琴模式 (8只)") { Checked = false, CheckOnClick = true };
            _pianoModeItem.Click += (s, e) => SetPianoMode(_pianoModeItem.Checked);

            // Lightweight shared right-click menu on individual pets
            _petCloseMenu = new ContextMenuStrip();
            _closeThisItem = new ToolStripMenuItem("关闭此只");
            _closeThisItem.Click += (s, e) =>
            {
                PetForm target = _menuTargetPet;
                _menuTargetPet = null;
                if (target != null && !target.IsDisposed)
                {
                    if (target.IsPianoPet)
                    {
                        SetPianoMode(false);
                    }
                    else
                    {
                        target.Close();
                    }
                }
            };
            _petCloseMenu.Items.Add(_closeThisItem);

            _trayTopMostItem = new ToolStripMenuItem("置顶显示") { Checked = true, CheckOnClick = true };
            _trayTopMostItem.Click += (s, e) => SetTopMostAll(_trayTopMostItem.Checked);

            _trayMuteItem = new ToolStripMenuItem("静音") { Checked = false, CheckOnClick = true };
            _trayMuteItem.Click += (s, e) => SetMuted(_trayMuteItem.Checked);

            var soundMenu = new ToolStripMenuItem("打击音效");
            AddTraySoundItem(soundMenu, "呱", SoundMode.Gua);
            AddTraySoundItem(soundMenu, "木鱼", SoundMode.Mokugyo);
            AddTraySoundItem(soundMenu, "铃声", SoundMode.SingleRing);
            AddTraySoundItem(soundMenu, "顺序铃声 (1~10)", SoundMode.SequentialRing);
            AddTraySoundItem(soundMenu, "我真没胖", SoundMode.NotFat);
            AddTraySoundItem(soundMenu, "嗷", SoundMode.Ao);

            var sizeMenu = new ToolStripMenuItem("宠物大小");
            AddTraySizeItem(sizeMenu, "小 (128px)", 128);
            AddTraySizeItem(sizeMenu, "中 (180px)", 180);
            AddTraySizeItem(sizeMenu, "大 (240px)", 240);

            var feelMenu = new ToolStripMenuItem("回弹手感");
            for (int i = 0; i < JellyPreset.All.Length; i++)
            {
                AddTrayFeelItem(feelMenu, JellyPreset.All[i].Name, i);
            }

            var aboutItem = new ToolStripMenuItem("关于");
            aboutItem.Click += (s, e) => ShowAboutDialog();

            var exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += (s, e) => ExitAll();

            _trayMenu.Items.Add(addOneItem);
            _trayMenu.Items.Add(addCenterItem);
            _trayMenu.Items.Add(_pianoModeItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayTopMostItem);
            _trayMenu.Items.Add(_trayMuteItem);
            _trayMenu.Items.Add(soundMenu);
            _trayMenu.Items.Add(sizeMenu);
            _trayMenu.Items.Add(feelMenu);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(aboutItem);
            _trayMenu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon
            {
                Text = "MilkFrog 桌宠",
                ContextMenuStrip = _trayMenu,
                Icon = CreateTrayIcon(_sourceOriginal, out _trayIconHandle),
                Visible = true
            };

            SpawnPet(null);
        }

        public void SpawnPet(PetForm nearPet)
        {
            var pet = new PetForm(this, CurrentPetSize, CurrentPresetIndex, -1, null);
            pet.FormClosed += OnPetClosed;
            _pets.Add(pet);

            if (nearPet != null)
            {
                // Place new pet near the source pet with a playful offset, clamped to screen
                Rectangle area = Screen.FromControl(nearPet).WorkingArea;
                int offsetX = (_rng.Next(2) == 0 ? -1 : 1) * _rng.Next(60, 120);
                int offsetY = _rng.Next(-50, 51);
                int x = Clamp(nearPet.Left + offsetX, area.Left - pet.Width / 4, area.Right - pet.Width * 3 / 4);
                int y = Clamp(nearPet.Top + offsetY, area.Top - pet.Height / 4, area.Bottom - pet.Height * 3 / 4);
                pet.Location = new Point(x, y);
            }
            else
            {
                pet.PlaceNearBottomRight();
            }

            pet.Show();
            if (nearPet != null)
            {
                pet.PlaySpawnBounce();
            }
        }

        public void SpawnPetAtCenter()
        {
            var pet = new PetForm(this, CurrentPetSize, CurrentPresetIndex, -1, null);
            pet.FormClosed += OnPetClosed;
            _pets.Add(pet);

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int centerX = area.Left + (area.Width - pet.Width) / 2;
            int centerY = area.Top + (area.Height - pet.Height) / 2;
            pet.Location = new Point(centerX, centerY);

            pet.Show();
            pet.PlaySpawnBounce();
        }

        public void SetPianoMode(bool enabled)
        {
            _pianoModeItem.Checked = enabled;

            if (enabled)
            {
                if (_pianoPets.Count > 0)
                {
                    return;
                }

                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                int count = PianoNoteLabels.Length;
                int canvasSize = (int)Math.Ceiling(CurrentPetSize * 1.95f);

                // Fit all 8 frogs neatly in one horizontal row centered near the bottom of the screen
                int maxSpan = Math.Max(1, area.Width - CurrentPetSize - 32);
                int step = Math.Min((int)(CurrentPetSize * 0.92f), maxSpan / (count - 1));
                int totalRowWidth = step * (count - 1);
                int startCenterX = area.Left + (area.Width - totalRowWidth) / 2;
                int formY = area.Bottom - canvasSize - 8;

                for (int i = 0; i < count; i++)
                {
                    var pet = new PetForm(this, CurrentPetSize, CurrentPresetIndex, i, PianoNoteLabels[i]);
                    pet.FormClosed += OnPetClosed;
                    _pets.Add(pet);
                    _pianoPets.Add(pet);

                    int centerX = startCenterX + i * step;
                    pet.Location = new Point(centerX - pet.Width / 2, formY);
                    pet.Show();
                    pet.PlaySpawnBounce();
                }
            }
            else
            {
                if (_pianoPets.Count == 0)
                {
                    return;
                }

                _closingPianoGroup = true;
                try
                {
                    var snapshot = _pianoPets.ToArray();
                    _pianoPets.Clear();
                    for (int i = 0; i < snapshot.Length; i++)
                    {
                        if (!snapshot[i].IsDisposed)
                        {
                            snapshot[i].Close();
                        }
                    }
                }
                finally
                {
                    _closingPianoGroup = false;
                }

                // Keep at least one normal frog alive if the user closed the piano group
                if (!_exiting && _pets.Count == 0)
                {
                    SpawnPet(null);
                }
            }
        }

        public void ShowPetCloseMenu(PetForm target, Point screenPos)
        {
            _menuTargetPet = target;
            _closeThisItem.Text = (target != null && target.IsPianoPet) ? "关闭钢琴组" : "关闭此只";
            _petCloseMenu.Show(screenPos);
        }

        public void SetPetSizeAll(int size)
        {
            CurrentPetSize = size;
            for (int i = 0; i < _traySizeItems.Count; i++)
            {
                _traySizeItems[i].Checked = ((int)_traySizeItems[i].Tag == size);
            }
            for (int i = 0; i < _pets.Count; i++)
            {
                _pets[i].SetPetSize(size);
            }
        }

        public void SetFeelPresetAll(int presetIndex)
        {
            if (presetIndex < 0 || presetIndex >= JellyPreset.All.Length)
            {
                return;
            }

            CurrentPresetIndex = presetIndex;
            for (int i = 0; i < _trayFeelItems.Count; i++)
            {
                _trayFeelItems[i].Checked = ((int)_trayFeelItems[i].Tag == presetIndex);
            }
            for (int i = 0; i < _pets.Count; i++)
            {
                _pets[i].SetFeelPreset(presetIndex);
            }
        }

        public void SetTopMostAll(bool topMost)
        {
            IsTopMost = topMost;
            _trayTopMostItem.Checked = topMost;
            for (int i = 0; i < _pets.Count; i++)
            {
                _pets[i].ApplyTopMost(topMost);
            }
        }

        public void SetMuted(bool muted)
        {
            _sound.Muted = muted;
            _trayMuteItem.Checked = muted;
        }

        public void SetSoundMode(SoundMode mode)
        {
            _sound.Mode = mode;
            for (int i = 0; i < _traySoundItems.Count; i++)
            {
                _traySoundItems[i].Checked = ((SoundMode)_traySoundItems[i].Tag == mode);
            }
        }

        public void ShowAboutDialog()
        {
            if (_aboutForm != null && !_aboutForm.IsDisposed)
            {
                _aboutForm.BringToFront();
                _aboutForm.Activate();
                return;
            }

            _aboutForm = new AboutForm();
            _aboutForm.FormClosed += (s, e) => _aboutForm = null;
            _aboutForm.Show();
        }

        public void ExitAll()
        {
            if (_exiting)
            {
                return;
            }

            _exiting = true;

            var snapshot = _pets.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (!snapshot[i].IsDisposed)
                {
                    snapshot[i].Close();
                }
            }

            ExitThread();
        }

        private void OnPetClosed(object sender, FormClosedEventArgs e)
        {
            var pet = sender as PetForm;
            if (pet != null)
            {
                _pets.Remove(pet);
                _pianoPets.Remove(pet);
            }

            if (_pianoPets.Count == 0 && _pianoModeItem != null)
            {
                _pianoModeItem.Checked = false;
            }

            if (!_exiting && !_closingPianoGroup && _pets.Count == 0)
            {
                ExitThread();
            }
        }

        private void AddTraySoundItem(ToolStripMenuItem parent, string text, SoundMode mode)
        {
            var item = new ToolStripMenuItem(text)
            {
                Tag = mode,
                Checked = (_sound.Mode == mode)
            };
            item.Click += (s, e) => SetSoundMode(mode);
            _traySoundItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        private void AddTraySizeItem(ToolStripMenuItem parent, string text, int size)
        {
            var item = new ToolStripMenuItem(text)
            {
                Tag = size,
                Checked = (CurrentPetSize == size)
            };
            item.Click += (s, e) => SetPetSizeAll(size);
            _traySizeItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        private void AddTrayFeelItem(ToolStripMenuItem parent, string text, int presetIndex)
        {
            var item = new ToolStripMenuItem(text)
            {
                Tag = presetIndex,
                Checked = (CurrentPresetIndex == presetIndex)
            };
            item.Click += (s, e) => SetFeelPresetAll(presetIndex);
            _trayFeelItems.Add(item);
            parent.DropDownItems.Add(item);
        }

        public static Bitmap ConvertToPArgb(Bitmap src, int width, int height)
        {
            var dest = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(dest))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, width, height);
            }
            return dest;
        }

        private static Icon CreateTrayIcon(Bitmap src, out IntPtr hIcon)
        {
            using (var small = ConvertToPArgb(src, 32, 32))
            {
                hIcon = small.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_aboutForm != null && !_aboutForm.IsDisposed)
                {
                    _aboutForm.Close();
                    _aboutForm.Dispose();
                    _aboutForm = null;
                }

                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    if (_trayIcon.Icon != null)
                    {
                        _trayIcon.Icon.Dispose();
                    }
                    _trayIcon.Dispose();
                }

                if (_trayIconHandle != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(_trayIconHandle);
                    _trayIconHandle = IntPtr.Zero;
                }

                if (_petCloseMenu != null) _petCloseMenu.Dispose();
                if (_trayMenu != null) _trayMenu.Dispose();
                if (_sound != null) _sound.Dispose();
                if (_sourceOriginal != null) _sourceOriginal.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

