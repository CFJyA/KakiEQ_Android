using System;
using System.IO;
using KakiEQ_Android.Models;

namespace KakiEQ_Android.Helpers
{
    public static class AudioTechnicalInfoHelper
    {
        public static (string AudioFormat, int Bitrate, int BitsPerSample, double BaseDecibels, double Bpm, string CamelotKey)
            ExtractTechnicalSnapshot(Track? track)
        {
            if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
            {
                return (track?.AudioFormat ?? string.Empty, track?.Bitrate ?? 0, track?.BitsPerSample ?? 16,
                    track?.BaseDecibels ?? 0.0, track?.Bpm ?? 0, track?.CamelotKey ?? string.Empty);
            }

            string fmt = track.AudioFormat;
            int bitrate = track.Bitrate;
            int bits = track.BitsPerSample;
            double baseDb = track.BaseDecibels ?? 0.0;
            double bpm = track.Bpm;
            string camelot = track.CamelotKey;

            bool hasTechSpecs = !string.IsNullOrEmpty(fmt) && bitrate > 0 && bits > 0 && track.BaseDecibels.HasValue;
            bool hasHarmonicSpecs = bpm > 0 && !string.IsNullOrEmpty(camelot);
            if (hasTechSpecs && hasHarmonicSpecs)
            {
                return (fmt, bitrate, bits, baseDb, bpm, camelot);
            }

            try
            {
                string ext = Path.GetExtension(track.FilePath).TrimStart('.').ToUpperInvariant();
                fmt = string.IsNullOrEmpty(ext) ? "AUDIO" : ext;

                using var tfile = TagLib.File.Create(track.FilePath);
                bitrate = tfile.Properties.AudioBitrate;
                bits = tfile.Properties.BitsPerSample;
                var duration = tfile.Properties.Duration;

                if (bitrate <= 0)
                {
                    double durSeconds = duration.TotalSeconds > 0 ? duration.TotalSeconds : track.Duration.TotalSeconds;
                    if (durSeconds > 0)
                    {
                        try
                        {
                            long fileLen = new FileInfo(track.FilePath).Length;
                            bitrate = (int)Math.Round((fileLen * 8.0) / (durSeconds * 1000.0));
                        }
                        catch { }
                    }
                }

                if (bits <= 0) bits = 16;

                if (!double.IsNaN(tfile.Tag.ReplayGainTrackGain))
                    baseDb = tfile.Tag.ReplayGainTrackGain;
                else if (!double.IsNaN(tfile.Tag.ReplayGainAlbumGain))
                    baseDb = tfile.Tag.ReplayGainAlbumGain;
                else if (!double.IsNaN(tfile.Tag.ReplayGainTrackPeak) && tfile.Tag.ReplayGainTrackPeak > 0)
                    baseDb = 20.0 * Math.Log10(tfile.Tag.ReplayGainTrackPeak);
                else
                    baseDb = 0.0;

                var (tagBpm, tagKey) = HarmonicAnalysisHelper.ExtractHarmonicMetadataFromTag(tfile);
                if (bpm <= 0 && tagBpm > 0) bpm = tagBpm;
                if (string.IsNullOrEmpty(camelot) && !string.IsNullOrEmpty(tagKey)) camelot = tagKey;
            }
            catch
            {
                if (string.IsNullOrEmpty(fmt))
                {
                    string ext = Path.GetExtension(track.FilePath).TrimStart('.').ToUpperInvariant();
                    fmt = string.IsNullOrEmpty(ext) ? "AUDIO" : ext;
                }
                if (bits <= 0) bits = 16;
                if (bitrate <= 0) bitrate = 320;
            }

            if (bpm <= 0 || string.IsNullOrEmpty(camelot))
            {
                var (dspBpm, dspKey) = HarmonicAnalysisHelper.EnsureTrackHarmonicSync(track);
                if (bpm <= 0 && dspBpm > 0) bpm = dspBpm;
                if (string.IsNullOrEmpty(camelot) && !string.IsNullOrEmpty(dspKey)) camelot = dspKey;
            }

            return (fmt, bitrate, bits, baseDb, bpm, camelot);
        }

        public static void EnsureTrackTechnicalInfo(Track? track)
        {
            if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
                return;

            var snap = ExtractTechnicalSnapshot(track);
            track.AudioFormat = snap.AudioFormat;
            track.Bitrate = snap.Bitrate;
            track.BitsPerSample = snap.BitsPerSample;
            track.BaseDecibels = snap.BaseDecibels;
            if (track.Bpm <= 0 && snap.Bpm > 0) track.Bpm = snap.Bpm;
            if (string.IsNullOrEmpty(track.CamelotKey) && !string.IsNullOrEmpty(snap.CamelotKey)) track.CamelotKey = snap.CamelotKey;
        }

        public static string FormatFormat(string? format)
        {
            return string.IsNullOrWhiteSpace(format) ? "AUDIO" : format.ToUpperInvariant();
        }

        public static string FormatBits(int bits)
        {
            int b = bits > 0 ? bits : 16;
            return $"{b}-bit";
        }

        public static string FormatBitrate(int bitrate)
        {
            return bitrate > 0 ? $"{bitrate} kbps" : "--- kbps";
        }

        public static string FormatDecibels(double? baseDb)
        {
            if (!baseDb.HasValue) return "0.0 dB";
            double val = baseDb.Value;
            return val > 0.05 ? $"+{val:0.0} dB" : $"{val:0.0} dB";
        }

        public static string FormatCamelotKey(string? camelotKey)
        {
            return CamelotColorConverter.NormalizeCamelotKey(camelotKey);
        }

        public static string FormatFullSpecification(Track? track)
        {
            if (track == null) return string.Empty;
            string fmt = FormatFormat(track.AudioFormat);
            string bits = FormatBits(track.BitsPerSample);
            string br = FormatBitrate(track.Bitrate);
            string db = FormatDecibels(track.BaseDecibels);
            string key = FormatCamelotKey(track.CamelotKey);
            return string.IsNullOrEmpty(key)
                ? $"{fmt} · {bits} · {br} · {db}"
                : $"{fmt} · {bits} · {br} · {db} · {key}";
        }
    }
}
