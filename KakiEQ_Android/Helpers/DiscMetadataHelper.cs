using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KakiEQ_Android.Models;

namespace KakiEQ_Android.Helpers
{
    public static class DiscMetadataHelper
    {
        public static string GetDiscFromTag(TagLib.File tfile)
        {
            if (tfile?.Tag == null)
                return string.Empty;

            try
            {
                if (tfile.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
                {
                    string? subtitle = xiph.GetFirstField("DISCSUBTITLE");
                    if (!string.IsNullOrWhiteSpace(subtitle))
                        return NormalizeSavedDiscValue(subtitle);

                    string? discNum = xiph.GetFirstField("DISCNUMBER") ?? xiph.GetFirstField("DISC");
                    if (!string.IsNullOrWhiteSpace(discNum))
                        return NormalizeSavedDiscValue(discNum);
                }

                if (tfile.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3v2)
                {
                    var tsst = TagLib.Id3v2.TextInformationFrame.Get(id3v2, "TSST", false);
                    string? tsstText = tsst?.Text?.FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(tsstText))
                        return NormalizeSavedDiscValue(tsstText);

                    var txxxSubtitle = TagLib.Id3v2.UserTextInformationFrame.Get(id3v2, "DISCSUBTITLE", false);
                    string? txxxSubText = txxxSubtitle?.Text?.FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(txxxSubText))
                        return NormalizeSavedDiscValue(txxxSubText);

                    var tpos = TagLib.Id3v2.TextInformationFrame.Get(id3v2, "TPOS", false);
                    string? tposText = tpos?.Text?.FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(tposText))
                        return NormalizeSavedDiscValue(tposText);
                }

                if (tfile.GetTag(TagLib.TagTypes.Apple, false) is TagLib.Mpeg4.AppleTag apple)
                {
                    string? dashSub = apple.GetDashBox("com.apple.iTunes", "DISCSUBTITLE");
                    if (!string.IsNullOrWhiteSpace(dashSub))
                        return NormalizeSavedDiscValue(dashSub);

                    string? dashDisc = apple.GetDashBox("com.apple.iTunes", "DISC");
                    if (!string.IsNullOrWhiteSpace(dashDisc))
                        return NormalizeSavedDiscValue(dashDisc);
                }

                if (tfile.GetTag(TagLib.TagTypes.Asf, false) is TagLib.Asf.Tag asf)
                {
                    string? partOfSet = asf.GetDescriptorString("WM/PartOfSet");
                    if (!string.IsNullOrWhiteSpace(partOfSet))
                        return NormalizeSavedDiscValue(partOfSet);
                }

                if (tfile.Tag.Disc > 0)
                    return tfile.Tag.Disc.ToString();
            }
            catch
            {
                if (tfile.Tag.Disc > 0)
                    return tfile.Tag.Disc.ToString();
            }

            return string.Empty;
        }

        public static void SetDiscInTag(TagLib.File tfile, string? rawDiscInput)
        {
            if (tfile?.Tag == null) return;

            string cleaned = NormalizeSavedDiscValue(rawDiscInput);
            if (string.IsNullOrEmpty(cleaned))
            {
                tfile.Tag.Disc = 0;
                ClearCustomDiscTags(tfile);
                return;
            }

            if (uint.TryParse(cleaned, out uint numericDisc))
            {
                ClearCustomDiscTags(tfile);
                tfile.Tag.Disc = numericDisc;
                return;
            }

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

            tfile.Tag.Disc = 0;

            if (isFlac)
            {
                tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                if (tfile.GetTag(TagLib.TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
                {
                    xiph.SetField("DISCNUMBER", cleaned);
                    xiph.SetField("DISCSUBTITLE", cleaned);
                }
            }
            else if (isVorbisOrOgg)
            {
                if (tfile.GetTag(TagLib.TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
                {
                    xiph.SetField("DISCNUMBER", cleaned);
                    xiph.SetField("DISCSUBTITLE", cleaned);
                }
            }
            else if (isAppleMp4)
            {
                if (tfile.GetTag(TagLib.TagTypes.Apple, true) is TagLib.Mpeg4.AppleTag apple)
                {
                    apple.SetDashBox("com.apple.iTunes", "DISCSUBTITLE", cleaned);
                    apple.SetDashBox("com.apple.iTunes", "DISC", cleaned);
                }
            }
            else if (isAsf)
            {
                if (tfile.GetTag(TagLib.TagTypes.Asf, true) is TagLib.Asf.Tag asf)
                {
                    asf.SetDescriptorString(cleaned, "WM/PartOfSet");
                }
            }
            else
            {
                if (tfile.GetTag(TagLib.TagTypes.Id3v2, true) is TagLib.Id3v2.Tag id3v2)
                {
                    var tpos = TagLib.Id3v2.TextInformationFrame.Get(id3v2, "TPOS", true);
                    if (tpos != null) tpos.Text = new[] { cleaned };

                    var tsst = TagLib.Id3v2.TextInformationFrame.Get(id3v2, "TSST", true);
                    if (tsst != null) tsst.Text = new[] { cleaned };
                }
            }
        }

        private static void ClearCustomDiscTags(TagLib.File tfile)
        {
            try
            {
                bool isFlac = tfile is TagLib.Flac.File ||
                              (!string.IsNullOrEmpty(tfile.Name) && tfile.Name.EndsWith(".flac", StringComparison.OrdinalIgnoreCase));

                if (isFlac)
                {
                    tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                }

                if (tfile.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
                {
                    xiph.RemoveField("DISCSUBTITLE");
                    xiph.RemoveField("DISC");
                }

                if (!isFlac && tfile.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3v2)
                {
                    id3v2.RemoveFrames("TSST");
                    var txxxSub = TagLib.Id3v2.UserTextInformationFrame.Get(id3v2, "DISCSUBTITLE", false);
                    if (txxxSub != null) id3v2.RemoveFrame(txxxSub);
                }

                if (tfile.GetTag(TagLib.TagTypes.Apple, false) is TagLib.Mpeg4.AppleTag apple)
                {
                    apple.SetDashBox("com.apple.iTunes", "DISCSUBTITLE", string.Empty);
                    apple.SetDashBox("com.apple.iTunes", "DISC", string.Empty);
                }

                if (tfile.GetTag(TagLib.TagTypes.Asf, false) is TagLib.Asf.Tag asf)
                {
                    asf.RemoveDescriptors("WM/PartOfSet");
                }
            }
            catch { }
        }

        public static string NormalizeSavedDiscValue(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            string trimmed = raw.Trim();
            int slashIdx = trimmed.IndexOf('/');
            if (slashIdx > 0)
            {
                string firstPart = trimmed.Substring(0, slashIdx).Trim();
                string secondPart = trimmed.Substring(slashIdx + 1).Trim();
                if (int.TryParse(firstPart, out int discNum) && (string.IsNullOrEmpty(secondPart) || int.TryParse(secondPart, out _)))
                {
                    return discNum > 0 ? discNum.ToString() : string.Empty;
                }
            }

            if (int.TryParse(trimmed, out int parsedNum))
                return parsedNum > 0 ? parsedNum.ToString() : string.Empty;

            return trimmed;
        }

        public static Dictionary<Track, string> ExtractMissingDiscUpdates(IEnumerable<Track> tracks)
        {
            var updates = new Dictionary<Track, string>();
            foreach (var t in tracks)
            {
                if (t == null || !string.IsNullOrWhiteSpace(t.Disc) || string.IsNullOrEmpty(t.FilePath) || !File.Exists(t.FilePath))
                    continue;

                try
                {
                    using var tfile = TagLib.File.Create(t.FilePath);
                    string disc = GetDiscFromTag(tfile);
                    if (!string.IsNullOrWhiteSpace(disc))
                        updates[t] = disc;
                }
                catch { }
            }
            return updates;
        }

        public static string NormalizeDiscGroupKey(string? discValue)
        {
            string normalized = NormalizeSavedDiscValue(discValue);
            return string.IsNullOrEmpty(normalized) ? "1" : normalized;
        }

        public static int CompareDiscKeys(string? a, string? b)
        {
            string sa = NormalizeDiscGroupKey(a);
            string sb = NormalizeDiscGroupKey(b);

            bool aIsNum = int.TryParse(sa, out int numA);
            bool bIsNum = int.TryParse(sb, out int numB);

            if (aIsNum && bIsNum) return numA.CompareTo(numB);
            if (!aIsNum && !bIsNum) return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
            return aIsNum ? -1 : 1;
        }

        public static string FormatDiscHeaderTitle(string discKey)
        {
            string clean = NormalizeDiscGroupKey(discKey);
            if (clean.StartsWith("Disco ", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("Disc ", StringComparison.OrdinalIgnoreCase))
            {
                return clean;
            }
            return $"Disco {clean}";
        }

        public static (List<Track> OrderedPlayableTracks, List<Track> DisplayTracks) BuildAlbumTrackLists(
            IEnumerable<Track> rawAlbumTracks,
            IReadOnlyDictionary<Track, string>? discOverrides = null)
        {
            var trackList = rawAlbumTracks?.Where(t => !t.IsDiscHeader).ToList() ?? new List<Track>();
            if (trackList.Count == 0)
                return (new List<Track>(), new List<Track>());

            var discGroups = trackList
                .GroupBy(t => NormalizeDiscGroupKey(discOverrides != null && discOverrides.TryGetValue(t, out var ov) ? ov : t.Disc), StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            discGroups.Sort((g1, g2) => CompareDiscKeys(g1.Key, g2.Key));

            var orderedPlayable = new List<Track>(trackList.Count);
            var displayList = new List<Track>(trackList.Count + discGroups.Count);
            bool hasMultipleDiscs = discGroups.Count > 1;

            foreach (var group in discGroups)
            {
                var sortedGroupTracks = group
                    .OrderBy(t => t.TrackNumber > 0 ? t.TrackNumber : int.MaxValue)
                    .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();

                if (hasMultipleDiscs)
                {
                    displayList.Add(new Track
                    {
                        IsDiscHeader = true,
                        DiscHeaderTitle = FormatDiscHeaderTitle(group.Key)
                    });
                }

                foreach (var track in sortedGroupTracks)
                {
                    track.IsDiscHeader = false;
                    orderedPlayable.Add(track);
                    displayList.Add(track);
                }
            }

            return (orderedPlayable, displayList);
        }
    }
}
