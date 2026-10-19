using System;
using System.IO;
using System.Threading.Tasks;

namespace KakiEQ_Android.Helpers
{
    public static class ImageBlurHelper
    {
        public static Task<string?> GetBlurredCoverAsync(string? originalCoverPath)
        {
            if (string.IsNullOrEmpty(originalCoverPath) || !File.Exists(originalCoverPath))
                return Task.FromResult<string?>(null);

            // On modern mobile web/views, blur is hardware-accelerated directly in the renderer via CSS/RenderEffect
            return Task.FromResult<string?>(originalCoverPath);
        }
    }
}
