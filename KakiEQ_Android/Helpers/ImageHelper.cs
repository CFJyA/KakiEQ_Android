using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;

#if ANDROID
using Android.Graphics;
#endif

namespace KakiEQ_Android.Helpers
{
    public static class ImageHelper
    {
        private static readonly ConcurrentDictionary<string, string?> _resolvedPathCache =
            new(StringComparer.OrdinalIgnoreCase);

        public static void InvalidateCache(string? path = null)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                _resolvedPathCache.Clear();
                CoverImageHelper.ClearCache();
                return;
            }

            _resolvedPathCache.TryRemove(path, out _);
            CoverImageHelper.Invalidate(path);
        }

        public static bool IsJxl(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.EndsWith(".jxl", StringComparison.OrdinalIgnoreCase)) return true;

            if (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                if (File.Exists(path))
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    byte[] header = new byte[12];
                    int read = fs.Read(header, 0, header.Length);
                    if (read >= 2 && header[0] == 0xFF && header[1] == 0x0A) return true;
                    if (read >= 12 && header[4] == 0x4A && header[5] == 0x58 && header[6] == 0x4C && header[7] == 0x20) return true;
                }
            }
            catch { }

            return false;
        }

        public static string? EnsureDisplayableImage(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            if (path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("_kakicover/", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            return _resolvedPathCache.GetOrAdd(path, static rawPath =>
            {
                if (!File.Exists(rawPath))
                    return null;

                return rawPath;
            });
        }

        public static byte[] EnsureDisplayableBytes(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length == 0)
                return Array.Empty<byte>();

#if ANDROID
            try
            {
                // Android BitmapFactory handles JPEG/PNG/WebP/BMP/HEIF; normalize oversized embedded art cleanly on scan
                var opts = new BitmapFactory.Options { InJustDecodeBounds = true };
                BitmapFactory.DecodeByteArray(rawBytes, 0, rawBytes.Length, opts);
                if (opts.OutWidth > 1200 || opts.OutHeight > 1200)
                {
                    int sample = 1;
                    while ((opts.OutWidth / sample) > 1000 && (opts.OutHeight / sample) > 1000) sample *= 2;
                    opts.InJustDecodeBounds = false;
                    opts.InSampleSize = sample;
                    opts.InPreferredConfig = Bitmap.Config.Argb8888;
                    using var bmp = BitmapFactory.DecodeByteArray(rawBytes, 0, rawBytes.Length, opts);
                    if (bmp != null)
                    {
                        float ratio = Math.Min(900f / bmp.Width, 900f / bmp.Height);
                        int w = Math.Max(1, (int)(bmp.Width * ratio));
                        int h = Math.Max(1, (int)(bmp.Height * ratio));
                        using var scaled = ratio < 0.99f ? Bitmap.CreateScaledBitmap(bmp, w, h, true) : null;
                        using var ms = new MemoryStream();
                        (scaled ?? bmp).Compress(Bitmap.CompressFormat.Jpeg!, 92, ms);
                        return ms.ToArray();
                    }
                }
            }
            catch { }
#endif
            return rawBytes;
        }

        public static string? FindCoverInDirectory(string audioFilePath)
        {
            try
            {
                string? dir = System.IO.Path.GetDirectoryName(audioFilePath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

                string[] searchNames =
                {
                    "cover.jpg", "folder.jpg", "front.jpg", "album.jpg", "artwork.jpg",
                    "cover.png", "folder.png", "front.png", "album.png", "artwork.png",
                    "cover.webp", "folder.webp", "front.webp",
                    "cover.jxl", "folder.jxl", "front.jxl", "album.jxl", "artwork.jxl"
                };

                foreach (var name in searchNames)
                {
                    string candidate = System.IO.Path.Combine(dir, name);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch { }

            return null;
        }
    }
}
