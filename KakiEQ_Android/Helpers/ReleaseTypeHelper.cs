using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace KakiEQ_Android.Helpers
{
    public static class ReleaseTypeHelper
    {
        public const string TypeAlbum = "Álbum";
        public const string TypeEp = "EP";
        public const string TypeSingle = "Sencillo";

        public static string GetReleaseTypeFromTag(TagLib.File tfile)
        {
            if (tfile?.Tag == null)
                return string.Empty;

            try
            {
                if (tfile.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
                {
                    string? relType = xiph.GetFirstField("RELEASETYPE")
                                   ?? xiph.GetFirstField("MUSICBRAINZ_ALBUMTYPE")
                                   ?? xiph.GetFirstField("ALBUMTYPE");

                    if (!string.IsNullOrWhiteSpace(relType))
                    {
                        var norm = NormalizeReleaseType(relType);
                        if (!string.IsNullOrEmpty(norm)) return norm;
                    }
                }

                if (tfile.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3v2)
                {
                    foreach (string desc in new[] { "RELEASETYPE", "MusicBrainz Album Type", "ALBUMTYPE" })
                    {
                        var txxx = TagLib.Id3v2.UserTextInformationFrame.Get(id3v2, desc, false);
                        string? text = txxx?.Text?.FirstOrDefault();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            var norm = NormalizeReleaseType(text);
                            if (!string.IsNullOrEmpty(norm)) return norm;
                        }
                    }
                }

                if (tfile.GetTag(TagLib.TagTypes.Apple, false) is TagLib.Mpeg4.AppleTag apple)
                {
                    string? dashRel = apple.GetDashBox("com.apple.iTunes", "RELEASETYPE")
                                   ?? apple.GetDashBox("com.apple.iTunes", "MusicBrainz Album Type")
                                   ?? apple.GetDashBox("com.apple.iTunes", "ALBUMTYPE");

                    if (!string.IsNullOrWhiteSpace(dashRel))
                    {
                        var norm = NormalizeReleaseType(dashRel);
                        if (!string.IsNullOrEmpty(norm)) return norm;
                    }
                }

                if (tfile.GetTag(TagLib.TagTypes.Asf, false) is TagLib.Asf.Tag asf)
                {
                    string? asfRel = asf.GetDescriptorString("RELEASETYPE")
                                  ?? asf.GetDescriptorString("MusicBrainz/Album Type")
                                  ?? asf.GetDescriptorString("ALBUMTYPE");

                    if (!string.IsNullOrWhiteSpace(asfRel))
                    {
                        var norm = NormalizeReleaseType(asfRel);
                        if (!string.IsNullOrEmpty(norm)) return norm;
                    }
                }
            }
            catch { }

            return string.Empty;
        }

        public static void SetReleaseTypeInTag(TagLib.File tfile, string releaseType)
        {
            if (tfile?.Tag == null) return;

            string canonical = NormalizeReleaseType(releaseType);
            if (string.IsNullOrEmpty(canonical)) canonical = TypeAlbum;

            string tagValue = canonical switch
            {
                TypeSingle => "single",
                TypeEp => "ep",
                _ => "album"
            };

            try
            {
                bool isFlac = tfile is TagLib.Flac.File ||
                              (!string.IsNullOrEmpty(tfile.Name) && tfile.Name.EndsWith(".flac", StringComparison.OrdinalIgnoreCase));

                bool isVorbisOrOgg = isFlac || tfile is TagLib.Ogg.File ||
                                     (!string.IsNullOrEmpty(tfile.Name) &&
                                      (tfile.Name.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                                       tfile.Name.EndsWith(".opus", StringComparison.OrdinalIgnoreCase)));

                bool isAppleMp4 = tfile is TagLib.Mpeg4.File ||
                                  (!string.IsNullOrEmpty(tfile.Name) &&
                                   (tfile.Name.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) ||
                                    tfile.Name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                                    tfile.Name.EndsWith(".aac", StringComparison.OrdinalIgnoreCase)));

                bool isAsf = tfile is TagLib.Asf.File ||
                             (!string.IsNullOrEmpty(tfile.Name) && tfile.Name.EndsWith(".wma", StringComparison.OrdinalIgnoreCase));

                if (isFlac)
                {
                    tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                    if (tfile.GetTag(TagLib.TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
                    {
                        xiph.SetField("RELEASETYPE", tagValue);
                        xiph.SetField("MUSICBRAINZ_ALBUMTYPE", tagValue);
                    }
                }
                else if (isVorbisOrOgg)
                {
                    if (tfile.GetTag(TagLib.TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
                    {
                        xiph.SetField("RELEASETYPE", tagValue);
                        xiph.SetField("MUSICBRAINZ_ALBUMTYPE", tagValue);
                    }
                }
                else if (isAppleMp4)
                {
                    if (tfile.GetTag(TagLib.TagTypes.Apple, true) is TagLib.Mpeg4.AppleTag apple)
                    {
                        apple.SetDashBox("com.apple.iTunes", "RELEASETYPE", tagValue);
                        apple.SetDashBox("com.apple.iTunes", "MusicBrainz Album Type", tagValue);
                    }
                }
                else if (isAsf)
                {
                    if (tfile.GetTag(TagLib.TagTypes.Asf, true) is TagLib.Asf.Tag asf)
                    {
                        asf.SetDescriptorString(tagValue, "RELEASETYPE");
                        asf.SetDescriptorString(tagValue, "MusicBrainz/Album Type");
                    }
                }
                else
                {
                    if (tfile.GetTag(TagLib.TagTypes.Id3v2, true) is TagLib.Id3v2.Tag id3v2)
                    {
                        var txxxRel = TagLib.Id3v2.UserTextInformationFrame.Get(id3v2, "RELEASETYPE", true);
                        if (txxxRel != null) txxxRel.Text = new[] { tagValue };

                        var txxxMb = TagLib.Id3v2.UserTextInformationFrame.Get(id3v2, "MusicBrainz Album Type", true);
                        if (txxxMb != null) txxxMb.Text = new[] { tagValue };
                    }
                }
            }
            catch { }
        }

        public static string NormalizeReleaseType(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            string trimmed = raw.Trim().ToLowerInvariant();

            if (Regex.IsMatch(trimmed, @"\b(single|sencillo)\b"))
                return TypeSingle;

            if (Regex.IsMatch(trimmed, @"\bep\b"))
                return TypeEp;

            if (trimmed.Contains("album") || trimmed.Contains("álbum") || Regex.IsMatch(trimmed, @"\blp\b") || trimmed.Contains("compilation"))
                return TypeAlbum;

            return TypeAlbum;
        }

        public static string DetectReleaseType(string? albumTitle, int trackCount = 0, string? existingTagType = null)
        {
            if (!string.IsNullOrWhiteSpace(existingTagType))
            {
                string norm = NormalizeReleaseType(existingTagType);
                if (!string.IsNullOrEmpty(norm)) return norm;
            }

            if (!string.IsNullOrWhiteSpace(albumTitle))
            {
                string title = albumTitle.Trim();
                if (Regex.IsMatch(title, @"(\b|_|-|\(|\[)single(\b|_|-|\)|\])", RegexOptions.IgnoreCase))
                    return TypeSingle;

                if (Regex.IsMatch(title, @"(\b|_|-|\(|\[)ep(\b|_|-|\)|\])", RegexOptions.IgnoreCase))
                    return TypeEp;
            }

            if (trackCount == 1)
                return TypeSingle;

            if (trackCount >= 2 && trackCount <= 6)
                return TypeEp;

            return TypeAlbum;
        }
    }
}
