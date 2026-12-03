using System;
using System.IO;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace KakiEQ_Android.Helpers
{
    /// <summary>
    /// Virtual IFileProvider mounted inside MAUI BlazorWebView so resized album covers,
    /// artist photos, and blurred backdrops stream directly to Chromium with zero base64 bloat.
    /// </summary>
    public sealed class KakiMediaFileProvider : IFileProvider
    {
        public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;

        public IFileInfo GetFileInfo(string subpath)
        {
            if (string.IsNullOrWhiteSpace(subpath))
                return new NotFoundFileInfo(subpath ?? string.Empty);

            string clean = subpath.TrimStart('/').Split('?', '#')[0];
            if (!clean.StartsWith("_kakicover/", StringComparison.OrdinalIgnoreCase))
                return new NotFoundFileInfo(subpath);

            string rest = clean.Substring("_kakicover/".Length);
            int slash = rest.IndexOf('/');
            if (slash <= 0 || slash >= rest.Length - 1)
                return new NotFoundFileInfo(subpath);

            string sizePart = rest.Substring(0, slash).ToLowerInvariant();
            string fileName = rest.Substring(slash + 1);
            string key = Path.GetFileNameWithoutExtension(fileName);

            CoverImageSize size = sizePart switch
            {
                "thumb" => CoverImageSize.Thumb,
                "card" => CoverImageSize.Card,
                "hero" => CoverImageSize.Hero,
                "blur" => CoverImageSize.Blur,
                _ => CoverImageSize.Card
            };

            string? resolvedFile = CoverImageHelper.EnsureSizedThumbnailFile(key, size);
            if (string.IsNullOrEmpty(resolvedFile) || !File.Exists(resolvedFile))
                return new NotFoundFileInfo(subpath);

            return new PhysicalDiskFileInfo(resolvedFile, fileName);
        }

        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

        private sealed class PhysicalDiskFileInfo : IFileInfo
        {
            private readonly FileInfo _fi;
            public PhysicalDiskFileInfo(string physicalPath, string logicalName)
            {
                _fi = new FileInfo(physicalPath);
                Name = logicalName;
            }

            public bool Exists => _fi.Exists;
            public long Length => _fi.Length;
            public string? PhysicalPath => _fi.FullName;
            public string Name { get; }
            public DateTimeOffset LastModified => _fi.LastWriteTimeUtc;
            public bool IsDirectory => false;
            public Stream CreateReadStream() => new FileStream(_fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
    }
}
