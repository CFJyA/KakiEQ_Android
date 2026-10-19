using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Concurrent;

#if ANDROID
using Android.Graphics;
#endif

namespace KakiEQ_Android.Helpers
{
    /// <summary>
    /// Converts local file system image paths to lightweight base64 data URIs so that
    /// MAUI Blazor Hybrid WebView can display them without out-of-memory crashes.
    /// Downscales images to max 256x256 to ensure silky-smooth 60+ FPS scrolling.
    /// </summary>
    public static class CoverImageHelper
    {
        private static readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
        private const int MaxCacheEntries = 1200;
        private const int ThumbnailSize = 768;

        public static string? GetImageSrc(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            // 1. If already a data URI or remote HTTP/HTTPS URL, return as-is
            if (filePath.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return filePath;
            }

            // 2. If relative asset path inside wwwroot (e.g. "assets/images/..." or "/assets/images/...")
            if (filePath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("_content/", StringComparison.OrdinalIgnoreCase) ||
                filePath.StartsWith("/_content/", StringComparison.OrdinalIgnoreCase))
            {
                return filePath.TrimStart('/');
            }

            // 3. Native file system path
            if (!File.Exists(filePath))
                return null;

            if (_cache.TryGetValue(filePath, out var cached))
                return cached;

            try
            {
#if ANDROID
                string? androidDataUri = GetAndroidThumbnailBase64(filePath, ThumbnailSize);
                if (androidDataUri != null)
                {
                    AddToCache(filePath, androidDataUri);
                    return androidDataUri;
                }
#endif

                // Standard fallback (Windows / Desktop / Others)
                var fileInfo = new FileInfo(filePath);
                if (fileInfo.Length == 0) return null;

                byte[] bytes = File.ReadAllBytes(filePath);
                string ext = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
                string mime = ext switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".png"            => "image/png",
                    ".webp"           => "image/webp",
                    ".gif"            => "image/gif",
                    ".bmp"            => "image/bmp",
                    _                 => "image/jpeg"
                };

                string dataUri = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                AddToCache(filePath, dataUri);
                return dataUri;
            }
            catch
            {
                return null;
            }
        }

#if ANDROID
        private static string? GetAndroidThumbnailBase64(string filePath, int targetSize)
        {
            try
            {
                var fileInfo = new FileInfo(filePath);
                if (!fileInfo.Exists || fileInfo.Length == 0) return null;

                var options = new BitmapFactory.Options
                {
                    InJustDecodeBounds = true
                };
                BitmapFactory.DecodeFile(filePath, options);

                int width = options.OutWidth;
                int height = options.OutHeight;
                if (width <= 0 || height <= 0) return null;

                string ext = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
                string mime = ext switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".png"            => "image/png",
                    ".webp"           => "image/webp",
                    ".gif"            => "image/gif",
                    ".bmp"            => "image/bmp",
                    _                 => "image/jpeg"
                };

                // If image is already moderately sized (<= 800px and <= 450KB),
                // read the original raw bytes directly to prevent any generation loss or re-compression artifacts
                if (width <= 800 && height <= 800 && fileInfo.Length <= 450 * 1024)
                {
                    byte[] rawBytes = File.ReadAllBytes(filePath);
                    return $"data:{mime};base64,{Convert.ToBase64String(rawBytes)}";
                }

                // For very large images (e.g. 1500x1500+ or several MBs),
                // scale down to 768px with 32-bit true color and 95% quality for crisp display
                int sampleSize = 1;
                while ((width / sampleSize) > targetSize * 1.5 && (height / sampleSize) > targetSize * 1.5)
                {
                    sampleSize *= 2;
                }

                options.InJustDecodeBounds = false;
                options.InSampleSize = sampleSize;
                options.InPreferredConfig = Bitmap.Config.Argb8888; // 32-bit true color, eliminates banding

                using var bitmap = BitmapFactory.DecodeFile(filePath, options);
                if (bitmap == null) return null;

                Bitmap scaled;
                if (bitmap.Width > targetSize || bitmap.Height > targetSize)
                {
                    float ratio = Math.Min((float)targetSize / bitmap.Width, (float)targetSize / bitmap.Height);
                    int destW = Math.Max(1, (int)(bitmap.Width * ratio));
                    int destH = Math.Max(1, (int)(bitmap.Height * ratio));
                    scaled = Bitmap.CreateScaledBitmap(bitmap, destW, destH, true)!;
                }
                else
                {
                    scaled = bitmap;
                }

                using var ms = new MemoryStream();
                scaled.Compress(Bitmap.CompressFormat.Jpeg!, 95, ms); // 95% quality: high-fidelity, crystal clear
                if (scaled != bitmap) scaled.Recycle();

                byte[] compressedBytes = ms.ToArray();
                return $"data:image/jpeg;base64,{Convert.ToBase64String(compressedBytes)}";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CoverImageHelper] Android thumb error: {ex.Message}");
                return null;
            }
        }
#endif

        private static void AddToCache(string key, string dataUri)
        {
            if (_cache.Count >= MaxCacheEntries)
            {
                int removeCount = 0;
                foreach (var k in _cache.Keys)
                {
                    _cache.TryRemove(k, out _);
                    if (++removeCount > 40) break;
                }
            }
            _cache[key] = dataUri;
        }

        public static async Task<string?> GetImageSrcAsync(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return null;
            if (_cache.TryGetValue(filePath, out var cached)) return cached;

            return await Task.Run(() => GetImageSrc(filePath));
        }

        public static void Invalidate(string? filePath)
        {
            if (!string.IsNullOrEmpty(filePath))
            {
                _cache.TryRemove(filePath, out _);
            }
        }

        public static void ClearCache() => _cache.Clear();
    }
}
