using System;
using System.IO;
using System.Threading.Tasks;

namespace KakiEQ_Android.Helpers
{
    public static class AssetHelper
    {
        public static string NormalizeAssetFileName(string? assetPathOrName)
        {
            if (string.IsNullOrWhiteSpace(assetPathOrName))
                return string.Empty;

            string trimmed = assetPathOrName.Trim();
            const string msAppxPrefix = "ms-appx:///Assets/";
            if (trimmed.StartsWith(msAppxPrefix, StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(msAppxPrefix.Length);
            else if (trimmed.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.StartsWith("Assets\\", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(7);

            return trimmed.Replace('\\', '/').TrimStart('/');
        }

        public static string GetWebImageUrl(string? assetPathOrName)
        {
            string norm = NormalizeAssetFileName(assetPathOrName);
            if (string.IsNullOrEmpty(norm))
                return string.Empty;

            if (norm.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                return norm;

            return $"assets/images/{norm}";
        }

        public static async Task<string?> EnsureRawAssetExtractedAsync(string assetFileName)
        {
            if (string.IsNullOrWhiteSpace(assetFileName)) return null;

            string name = Path.GetFileName(NormalizeAssetFileName(assetFileName));
            string cacheDir = Path.Combine(FileSystem.AppDataDirectory, "AssetCache");
            Directory.CreateDirectory(cacheDir);
            string localPath = Path.Combine(cacheDir, name);

            if (File.Exists(localPath) && new FileInfo(localPath).Length > 0)
                return localPath;

            try
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync(name);
                string tmp = localPath + ".tmp";
                await using (var fs = File.Create(tmp))
                {
                    await stream.CopyToAsync(fs);
                }
                File.Move(tmp, localPath, overwrite: true);
                return localPath;
            }
            catch
            {
                return null;
            }
        }
    }
}
