using KakiEQ_Android.Helpers;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.FileProviders;

namespace KakiEQ_Android.Controls
{
    public class KakiBlazorWebView : BlazorWebView
    {
        public override IFileProvider CreateFileProvider(string contentRootDir)
        {
            var baseProvider = base.CreateFileProvider(contentRootDir);
            return new CompositeFileProvider(baseProvider, new KakiMediaFileProvider());
        }
    }
}
