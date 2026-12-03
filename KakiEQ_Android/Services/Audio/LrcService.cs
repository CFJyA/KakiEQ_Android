using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using KakiEQ_Android.Models;
using Microsoft.Maui.Storage;

namespace KakiEQ_Android.Services.Audio
{
    public class LrcService
    {
        private static readonly Regex LrcTimeRegex = new(@"\[(\d{1,2}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

        public static string GetLyricsFolder()
        {
            string baseDir = FileSystem.AppDataDirectory;
            if (string.IsNullOrEmpty(baseDir))
            {
                baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakiEQ");
            }
            string folder = Path.Combine(baseDir, "Lyrics");
            Directory.CreateDirectory(folder);
            return folder;
        }

        public static string GetTrackLrcCachePath(Track track)
        {
            string artistPart = (track.Artist ?? string.Empty).Trim().ToLowerInvariant();
            string titlePart = (track.Title ?? string.Empty).Trim().ToLowerInvariant();
            string key = $"{artistPart}_{titlePart}";
            byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(key));
            string hashStr = Convert.ToHexString(hash).ToLowerInvariant();
            return Path.Combine(GetLyricsFolder(), $"{hashStr}.lrc");
        }

        /// <summary>
        /// Parses an LRC text into an ordered list of LrcLine items.
        /// </summary>
        public static List<LrcLine> Parse(string? lrcContent)
        {
            var result = new List<LrcLine>();
            if (string.IsNullOrWhiteSpace(lrcContent))
                return result;

            using var reader = new StringReader(lrcContent);
            string? line;

            while ((line = reader.ReadLine()) != null)
            {
                var matches = LrcTimeRegex.Matches(line);
                if (matches.Count == 0) continue;

                string text = LrcTimeRegex.Replace(line, string.Empty).Trim();

                foreach (Match m in matches)
                {
                    if (int.TryParse(m.Groups[1].Value, out int min) &&
                        int.TryParse(m.Groups[2].Value, out int sec))
                    {
                        int ms = 0;
                        if (m.Groups[3].Success)
                        {
                            string fractionStr = m.Groups[3].Value;
                            if (fractionStr.Length == 1) ms = int.Parse(fractionStr) * 100;
                            else if (fractionStr.Length == 2) ms = int.Parse(fractionStr) * 10;
                            else if (fractionStr.Length >= 3) ms = int.Parse(fractionStr.Substring(0, 3));
                        }

                        var ts = new TimeSpan(0, 0, min, sec, ms);
                        result.Add(new LrcLine
                        {
                            Timestamp = ts,
                            Text = text
                        });
                    }
                }
            }

            return result.OrderBy(l => l.Timestamp).ToList();
        }

        /// <summary>
        /// Formats an ordered list of LrcLines to a standard LRC text.
        /// </summary>
        public static string Format(IEnumerable<LrcLine> lines, string? title = null, string? artist = null, string? album = null)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(title)) sb.AppendLine($"[ti:{title}]");
            if (!string.IsNullOrEmpty(artist)) sb.AppendLine($"[ar:{artist}]");
            if (!string.IsNullOrEmpty(album)) sb.AppendLine($"[al:{album}]");
            sb.AppendLine("[by:Kaki EQ]");

            foreach (var line in lines.OrderBy(l => l.Timestamp))
            {
                sb.AppendLine($"{line.TimestampFormatted} {line.Text}");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Loads the synchronized LRC text for a track, checking:
        /// 1) Beside the audio file (.lrc)
        /// 2) Embedded in file tags (tfile.Tag.Lyrics)
        /// 3) Local Kaki EQ Lyrics cache
        /// </summary>
        public static async Task<string?> LoadRawLrcForTrackAsync(Track track)
        {
            if (track == null) return null;

            return await Task.Run(() =>
            {
                // 1. External .lrc file in same folder
                try
                {
                    if (!string.IsNullOrEmpty(track.FilePath) && File.Exists(track.FilePath))
                    {
                        string extLrc = Path.ChangeExtension(track.FilePath, ".lrc");
                        if (File.Exists(extLrc))
                        {
                            string extText = File.ReadAllText(extLrc);
                            if (!string.IsNullOrWhiteSpace(extText))
                                return extText;
                        }
                    }
                }
                catch { }

                // 2. Embedded in audio file tags
                try
                {
                    if (!string.IsNullOrEmpty(track.FilePath) && File.Exists(track.FilePath))
                    {
                        using var tfile = TagLib.File.Create(track.FilePath);
                        if (!string.IsNullOrWhiteSpace(tfile.Tag.Lyrics))
                        {
                            return tfile.Tag.Lyrics;
                        }
                    }
                }
                catch { }

                // 3. Local cache
                try
                {
                    string cachePath = GetTrackLrcCachePath(track);
                    if (File.Exists(cachePath))
                    {
                        string cachedText = File.ReadAllText(cachePath);
                        if (!string.IsNullOrWhiteSpace(cachedText))
                            return cachedText;
                    }
                }
                catch { }

                return null;
            });
        }

        /// <summary>
        /// Saves the LRC text to storage targets (cache, external .lrc, and optional embedded tag).
        /// Strips stray ID3 tags on FLAC so Android/VLC/TagLib readers see clean Vorbis LYRICS.
        /// </summary>
        public static async Task<bool> SaveLrcForTrackAsync(Track track, string lrcContent, bool embedIntoFile = true)
        {
            if (track == null || string.IsNullOrWhiteSpace(lrcContent)) return false;

            return await Task.Run(() =>
            {
                bool savedSomewhere = false;

                try
                {
                    string cachePath = GetTrackLrcCachePath(track);
                    File.WriteAllText(cachePath, lrcContent, Encoding.UTF8);
                    savedSomewhere = true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error caching LRC: {ex.Message}");
                }

                try
                {
                    if (!string.IsNullOrEmpty(track.FilePath) && File.Exists(track.FilePath))
                    {
                        string extLrc = Path.ChangeExtension(track.FilePath, ".lrc");
                        File.WriteAllText(extLrc, lrcContent, Encoding.UTF8);
                        savedSomewhere = true;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Could not write .lrc beside audio file: {ex.Message}");
                }

                if (embedIntoFile)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(track.FilePath) && File.Exists(track.FilePath))
                        {
                            using var tfile = TagLib.File.Create(track.FilePath);
                            bool isFlac = track.FilePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) || tfile is TagLib.Flac.File;
                            if (isFlac)
                            {
                                tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                            }
                            tfile.Tag.Lyrics = lrcContent;
                            if (isFlac)
                            {
                                tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                            }
                            tfile.Save();
                            savedSomewhere = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Could not embed lyrics tag: {ex.Message}");
                    }
                }

                return savedSomewhere;
            });
        }

        /// <summary>
        /// Deletes external .lrc, cached .lrc, and embedded lyrics tags when lyrics are intentionally cleared.
        /// </summary>
        public static Task DeleteLrcForTrackAsync(Track track, bool clearEmbeddedTag = true)
        {
            if (track == null) return Task.CompletedTask;
            return Task.Run(() =>
            {
                try
                {
                    string cachePath = GetTrackLrcCachePath(track);
                    if (File.Exists(cachePath)) File.Delete(cachePath);
                }
                catch { }

                try
                {
                    if (!string.IsNullOrEmpty(track.FilePath))
                    {
                        string extLrc = Path.ChangeExtension(track.FilePath, ".lrc");
                        if (File.Exists(extLrc)) File.Delete(extLrc);
                    }
                }
                catch { }

                if (clearEmbeddedTag)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(track.FilePath) && File.Exists(track.FilePath))
                        {
                            using var tfile = TagLib.File.Create(track.FilePath);
                            bool hasEmbedded = !string.IsNullOrWhiteSpace(tfile.Tag.Lyrics);
                            if (tfile.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
                            {
                                if (!string.IsNullOrEmpty(xiph.GetFirstField("LYRICS")) || !string.IsNullOrEmpty(xiph.GetFirstField("UNSYNCEDLYRICS")))
                                {
                                    xiph.RemoveField("LYRICS");
                                    xiph.RemoveField("UNSYNCEDLYRICS");
                                    hasEmbedded = true;
                                }
                            }
                            if (tfile.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3v2)
                            {
                                var lyricFrames = id3v2.GetFrames("USLT").Concat(id3v2.GetFrames("SYLT")).ToList();
                                if (lyricFrames.Count > 0)
                                {
                                    foreach (var f in lyricFrames) id3v2.RemoveFrame(f);
                                    hasEmbedded = true;
                                }
                            }
                            if (hasEmbedded)
                            {
                                tfile.Tag.Lyrics = null;
                                tfile.Save();
                            }
                        }
                    }
                    catch { }
                }
            });
        }

        /// <summary>
        /// Finds the active line index given the current playback position.
        /// </summary>
        public static int FindActiveIndex(List<LrcLine> lines, TimeSpan position)
        {
            if (lines == null || lines.Count == 0) return -1;
            if (position < lines[0].Timestamp) return -1;

            int active = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                if (position >= lines[i].Timestamp)
                {
                    active = i;
                }
                else
                {
                    break;
                }
            }
            return active;
        }
    }
}
