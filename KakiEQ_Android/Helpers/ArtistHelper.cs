using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KakiEQ_Android.Models;

namespace KakiEQ_Android.Helpers
{
    public static class ArtistHelper
    {
        private static readonly Regex SplitRegex = new(@"\s*;\s*", RegexOptions.Compiled);

        public static List<string> SplitArtists(string? artistString)
        {
            if (string.IsNullOrWhiteSpace(artistString))
            {
                return new List<string> { "Unknown Artist" };
            }

            var parts = SplitRegex.Split(artistString)
                                  .Select(a => a.Trim())
                                  .Where(a => !string.IsNullOrEmpty(a))
                                  .Distinct(StringComparer.OrdinalIgnoreCase)
                                  .ToList();

            return parts.Count > 0 ? parts : new List<string> { artistString.Trim() };
        }

        public static bool TrackHasArtist(Track track, string targetArtist)
        {
            if (track == null || string.IsNullOrWhiteSpace(targetArtist))
                return false;

            var target = targetArtist.Trim();

            if (!string.IsNullOrWhiteSpace(track.Artist))
            {
                var artists = SplitArtists(track.Artist);
                if (artists.Any(a => a.Equals(target, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            if (!string.IsNullOrWhiteSpace(track.AlbumArtist))
            {
                var albumArtists = SplitArtists(track.AlbumArtist);
                if (albumArtists.Any(a => a.Equals(target, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            return false;
        }

        public static string NormalizeArtistString(string? artistString)
        {
            var list = SplitArtists(artistString);
            return string.Join("; ", list);
        }

        public static string GetArtistsFromTag(TagLib.Tag? tag)
        {
            if (tag == null) return "Unknown Artist";

            if (tag.Performers != null && tag.Performers.Length > 0)
            {
                var validPerformers = tag.Performers
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .SelectMany(SplitArtists)
                    .Where(p => !string.IsNullOrWhiteSpace(p) && !p.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (validPerformers.Count > 0)
                    return string.Join("; ", validPerformers);
            }

            if (!string.IsNullOrWhiteSpace(tag.JoinedPerformers))
                return NormalizeArtistString(tag.JoinedPerformers);

            if (tag.AlbumArtists != null && tag.AlbumArtists.Length > 0)
            {
                var validAlbumArtists = tag.AlbumArtists
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .SelectMany(SplitArtists)
                    .Where(a => !string.IsNullOrWhiteSpace(a) && !a.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (validAlbumArtists.Count > 0)
                    return string.Join("; ", validAlbumArtists);
            }

            if (!string.IsNullOrWhiteSpace(tag.JoinedAlbumArtists))
                return NormalizeArtistString(tag.JoinedAlbumArtists);

            if (!string.IsNullOrWhiteSpace(tag.FirstPerformer))
                return tag.FirstPerformer.Trim();

            if (!string.IsNullOrWhiteSpace(tag.FirstAlbumArtist))
                return tag.FirstAlbumArtist.Trim();

            return "Unknown Artist";
        }

        public static string GetAlbumArtistsFromTag(TagLib.Tag? tag)
        {
            if (tag == null) return string.Empty;

            if (tag.AlbumArtists != null && tag.AlbumArtists.Length > 0)
            {
                var validAlbumArtists = tag.AlbumArtists
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .SelectMany(SplitArtists)
                    .Where(a => !string.IsNullOrWhiteSpace(a) && !a.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (validAlbumArtists.Count > 0)
                    return string.Join("; ", validAlbumArtists);
            }

            if (!string.IsNullOrWhiteSpace(tag.JoinedAlbumArtists))
                return NormalizeArtistString(tag.JoinedAlbumArtists);

            if (!string.IsNullOrWhiteSpace(tag.FirstAlbumArtist))
                return tag.FirstAlbumArtist.Trim();

            return string.Empty;
        }

        public static string GetAlbumArtistsFromFile(TagLib.File? tfile)
        {
            if (tfile == null) return string.Empty;

            string albumArtist = GetAlbumArtistsFromTag(tfile.Tag);
            if (!string.IsNullOrWhiteSpace(albumArtist))
                return albumArtist;

            if (tfile.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
            {
                string? aa = xiph.GetFirstField("ALBUMARTIST") ?? xiph.GetFirstField("ALBUM ARTIST");
                if (!string.IsNullOrWhiteSpace(aa))
                    return NormalizeArtistString(aa);
            }

            return string.Empty;
        }
    }
}
