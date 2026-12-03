using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

#if ANDROID
using Android.Graphics;
#endif

namespace KakiEQ_Android.Helpers
{
    public enum CoverImageSize
    {
        Thumb, // 128px list thumbnails
        Card,  // 280px album/track grid cards
        Hero,  // 720px detail / fullscreen cover
        Blur   // 120px gaussian-blurred now-playing backdrop
    }

    /// <summary>
    /// Serves disk-cached, resolution-appropriate cover art over the MAUI BlazorWebView
    /// virtual file provider (/_kakicover/{size}/{key}.jpg) for 120 FPS scrolling and minimal RAM.
    /// Falls back to base64 data URIs if needed.
    /// </summary>
    public static class CoverImageHelper
    {
        private static readonly ConcurrentDictionary<string, string> _pathToKey = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, string> _keyToPath = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, long> _versionCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, object> _renderLocks = new(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Threading.SemaphoreSlim _decodeGate = new(2, 2);
        private static readonly object _thumbDirInitLock = new();
        private static string? _thumbCacheDir;

        public static string GetThumbCacheDir()
        {
            if (_thumbCacheDir != null) return _thumbCacheDir;
            lock (_thumbDirInitLock)
            {
                if (_thumbCacheDir == null)
                {
                    string baseDir = FileSystem.AppDataDirectory;
                    if (string.IsNullOrEmpty(baseDir))
                    {
                        baseDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakiEQ");
                    }
                    _thumbCacheDir = System.IO.Path.Combine(baseDir, "CoverThumbs");
                    Directory.CreateDirectory(_thumbCacheDir);
                }
            }
            return _thumbCacheDir;
        }

        public static string? GetImageSrc(string? filePath) => GetImageUrl(filePath, CoverImageSize.Card);

        public static string? GetImageUrl(string? filePath, CoverImageSize size = CoverImageSize.Card)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            if (filePath.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("_kakicover/", StringComparison.OrdinalIgnoreCase))
            {
                return filePath;
            }

            if (filePath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("_content/", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("/_content/", StringComparison.OrdinalIgnoreCase))
            {
                return filePath.TrimStart('/');
            }

            string key = GetOrRegisterKey(filePath);
            if (string.IsNullOrEmpty(key)) return null;

            string folder = size switch
            {
                CoverImageSize.Thumb => "thumb",
                CoverImageSize.Card => "card",
                CoverImageSize.Hero => "hero",
                CoverImageSize.Blur => "blur",
                _ => "card"
            };

            if (_versionCache.TryGetValue(filePath, out long ver) && ver > 0)
                return $"_kakicover/{folder}/{key}.jpg?v={ver}";

            return $"_kakicover/{folder}/{key}.jpg";
        }

        private static string GetOrRegisterKey(string filePath)
        {
            if (_pathToKey.TryGetValue(filePath, out var existing))
            {
                _keyToPath[existing] = filePath;
                return existing;
            }

            using var md5 = MD5.Create();
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(filePath.Trim()));
            string key = Convert.ToHexString(hash).ToLowerInvariant();
            _pathToKey[filePath] = key;
            _keyToPath[key] = filePath;
            return key;
        }

        public static string? ResolveSourcePathFromKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            string cleanKey = System.IO.Path.GetFileNameWithoutExtension(key);
            return _keyToPath.TryGetValue(cleanKey, out var path) ? path : null;
        }

        public static string? EnsureSizedThumbnailFile(string key, CoverImageSize size)
        {
            string? srcPath = ResolveSourcePathFromKey(key);
            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath))
                return null;

            string cleanKey = System.IO.Path.GetFileNameWithoutExtension(key);
            string cacheDir = GetThumbCacheDir();
            string targetPath = System.IO.Path.Combine(cacheDir, $"{cleanKey}_{size}.jpg");

            if (File.Exists(targetPath))
            {
                try
                {
                    if (new FileInfo(targetPath).Length > 0 &&
                        File.GetLastWriteTimeUtc(targetPath) >= File.GetLastWriteTimeUtc(srcPath))
                    {
                        return targetPath;
                    }
                }
                catch { }
            }

            object lockObj = _renderLocks.GetOrAdd($"{cleanKey}_{size}", static _ => new object());
            lock (lockObj)
            {
                if (File.Exists(targetPath))
                {
                    try
                    {
                        if (new FileInfo(targetPath).Length > 0 &&
                            File.GetLastWriteTimeUtc(targetPath) >= File.GetLastWriteTimeUtc(srcPath))
                        {
                            return targetPath;
                        }
                    }
                    catch { }
                }

                try
                {
                    int targetSize = size switch
                    {
                        CoverImageSize.Thumb => 128,
                        CoverImageSize.Card => 280,
                        CoverImageSize.Hero => 720,
                        CoverImageSize.Blur => 120,
                        _ => 280
                    };

#if ANDROID
                    _decodeGate.Wait();
                    try
                    {
                        var fi = new FileInfo(srcPath);
                        if (!fi.Exists || fi.Length == 0) return null;

                        var boundsOpts = new BitmapFactory.Options { InJustDecodeBounds = true };
                        BitmapFactory.DecodeFile(srcPath, boundsOpts);
                        if (boundsOpts.OutWidth <= 0 || boundsOpts.OutHeight <= 0)
                            return srcPath;

                        int sampleSize = 1;
                        while ((boundsOpts.OutWidth / sampleSize) > targetSize * 2 &&
                               (boundsOpts.OutHeight / sampleSize) > targetSize * 2)
                        {
                            sampleSize *= 2;
                        }

                        var decodeOpts = new BitmapFactory.Options
                        {
                            InJustDecodeBounds = false,
                            InSampleSize = sampleSize,
                            InPreferredConfig = Bitmap.Config.Argb8888
                        };

                        using var decoded = BitmapFactory.DecodeFile(srcPath, decodeOpts);
                        if (decoded == null) return srcPath;

                        int destW = decoded.Width;
                        int destH = decoded.Height;
                        if (decoded.Width > targetSize || decoded.Height > targetSize)
                        {
                            float ratio = Math.Min((float)targetSize / decoded.Width, (float)targetSize / decoded.Height);
                            destW = Math.Max(1, (int)(decoded.Width * ratio));
                            destH = Math.Max(1, (int)(decoded.Height * ratio));
                        }

                        Bitmap working = (destW != decoded.Width || destH != decoded.Height)
                            ? Bitmap.CreateScaledBitmap(decoded, destW, destH, true)!
                            : decoded;

                        try
                        {
                            if (size == CoverImageSize.Blur)
                            {
                                working = ApplyFastBoxBlurAndroid(working, destW, destH, radius: 4, passes: 2);
                            }

                            int quality = size switch
                            {
                                CoverImageSize.Thumb => 82,
                                CoverImageSize.Card => 86,
                                CoverImageSize.Blur => 78,
                                _ => 92
                            };

                            string tmp = targetPath + ".tmp";
                            using (var fs = File.Create(tmp))
                            {
                                working.Compress(Bitmap.CompressFormat.Jpeg!, quality, fs);
                            }
                            File.Move(tmp, targetPath, overwrite: true);
                            return targetPath;
                        }
                        finally
                        {
                            if (!ReferenceEquals(working, decoded))
                            {
                                working.Recycle();
                                working.Dispose();
                            }
                        }
                    }
                    finally
                    {
                        _decodeGate.Release();
                    }
#else
                    return srcPath;
#endif
                }
                catch
                {
                    return srcPath;
                }
            }
        }

#if ANDROID
        private static Bitmap ApplyFastBoxBlurAndroid(Bitmap src, int w, int h, int radius, int passes)
        {
            int[] pixels = new int[w * h];
            int[] buffer = new int[w * h];
            src.GetPixels(pixels, 0, w, 0, 0, w, h);

            for (int p = 0; p < passes; p++)
            {
                for (int y = 0; y < h; y++)
                {
                    int rowOffset = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int r = 0, g = 0, b = 0, count = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int nx = Math.Clamp(x + k, 0, w - 1);
                            int c = pixels[rowOffset + nx];
                            r += (c >> 16) & 0xFF;
                            g += (c >> 8) & 0xFF;
                            b += c & 0xFF;
                            count++;
                        }
                        buffer[rowOffset + x] = (unchecked((int)0xFF000000)) | ((r / count) << 16) | ((g / count) << 8) | (b / count);
                    }
                }

                for (int x = 0; x < w; x++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        int r = 0, g = 0, b = 0, count = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int ny = Math.Clamp(y + k, 0, h - 1);
                            int c = buffer[ny * w + x];
                            r += (c >> 16) & 0xFF;
                            g += (c >> 8) & 0xFF;
                            b += c & 0xFF;
                            count++;
                        }
                        pixels[y * w + x] = (unchecked((int)0xFF000000)) | ((r / count) << 16) | ((g / count) << 8) | (b / count);
                    }
                }
            }

            if (!ReferenceEquals(src, null) && src.IsMutable)
            {
                src.SetPixels(pixels, 0, w, 0, 0, w, h);
                return src;
            }

            var blurred = Bitmap.CreateBitmap(pixels, w, h, Bitmap.Config.Argb8888!);
            return blurred!;
        }
#endif

        public static Task<string?> GetImageSrcAsync(string? filePath) =>
            Task.FromResult(GetImageUrl(filePath, CoverImageSize.Card));

        public static void Invalidate(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;

            _versionCache[filePath] = DateTime.UtcNow.Ticks;
            string key = GetOrRegisterKey(filePath);
            string cacheDir = GetThumbCacheDir();
            foreach (CoverImageSize size in Enum.GetValues(typeof(CoverImageSize)))
            {
                string thumbFile = System.IO.Path.Combine(cacheDir, $"{key}_{size}.jpg");
                try { if (File.Exists(thumbFile)) File.Delete(thumbFile); } catch { }
            }
        }

        public static void ClearCache()
        {
            _versionCache.Clear();
            try
            {
                string cacheDir = GetThumbCacheDir();
                if (Directory.Exists(cacheDir))
                {
                    foreach (var f in Directory.EnumerateFiles(cacheDir, "*.jpg"))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
        }
    }
}
