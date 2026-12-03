using System;
using System.IO;
using System.Threading.Tasks;

namespace KakiEQ_Android.Helpers
{
    public static class ImageBlurHelper
    {
        public static Task<string?> GetBlurredCoverAsync(string? originalCoverPath)
        {
            if (string.IsNullOrWhiteSpace(originalCoverPath) || !File.Exists(originalCoverPath))
                return Task.FromResult<string?>(null);

            string? url = CoverImageHelper.GetImageUrl(originalCoverPath, CoverImageSize.Blur);
            return Task.FromResult(url);
        }
    }
}
