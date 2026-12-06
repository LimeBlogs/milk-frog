using System;
using System.Drawing;
using System.IO;
using System.Reflection;

namespace MilkFrog
{
    /// <summary>
    /// Loads assets with external-file override and embedded-resource fallback,
    /// allowing MilkFrog.exe to run as a completely standalone single executable.
    /// </summary>
    internal static class ResourceLoader
    {
        private const string EmbeddedPrefix = "MilkFrog.resources.";
        private static readonly Assembly CurrentAssembly = Assembly.GetExecutingAssembly();
        private static readonly string CacheDir = Path.Combine(Path.GetTempPath(), "MilkFrogCache");

        public static Stream OpenStream(string fileName)
        {
            string externalPath = ResolveExternalPath(fileName);
            if (externalPath != null)
            {
                return File.OpenRead(externalPath);
            }

            return CurrentAssembly.GetManifestResourceStream(EmbeddedPrefix + fileName);
        }

        public static Bitmap LoadBitmap(string fileName)
        {
            using (Stream stream = OpenStream(fileName))
            {
                if (stream == null)
                {
                    return null;
                }

                // Clone out of stream so the stream can be closed immediately
                using (var temp = new Bitmap(stream))
                {
                    return new Bitmap(temp);
                }
            }
        }

        /// <summary>
        /// Returns a disk path for audio files (required by winmm MCI).
        /// Uses an external file next to the exe if present; otherwise extracts the
        /// embedded resource once into %TEMP%\MilkFrogCache\.
        /// </summary>
        public static string EnsureAudioFile(string fileName)
        {
            string externalPath = ResolveExternalPath(fileName);
            if (externalPath != null)
            {
                return externalPath;
            }

            using (Stream stream = CurrentAssembly.GetManifestResourceStream(EmbeddedPrefix + fileName))
            {
                if (stream == null)
                {
                    return null;
                }

                Directory.CreateDirectory(CacheDir);
                string cachedPath = Path.Combine(CacheDir, fileName);

                // Skip disk write if already extracted with matching length
                if (File.Exists(cachedPath))
                {
                    var fi = new FileInfo(cachedPath);
                    if (fi.Length == stream.Length)
                    {
                        return cachedPath;
                    }
                }

                using (var fs = new FileStream(cachedPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    stream.CopyTo(fs);
                }

                return cachedPath;
            }
        }

        private static string ResolveExternalPath(string fileName)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string direct = Path.Combine(baseDir, fileName);
            if (File.Exists(direct))
            {
                return direct;
            }

            string inResources = Path.Combine(Path.Combine(baseDir, "resources"), fileName);
            if (File.Exists(inResources))
            {
                return inResources;
            }

            return null;
        }
    }
}

