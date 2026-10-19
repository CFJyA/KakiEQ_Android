using System;
using System.IO;
using KakiEQ_Android.Models;

namespace KakiEQ_Android.Helpers
{
    public static class AudioTechnicalInfoHelper
    {
        public static void EnsureTrackTechnicalInfo(Track? track)
        {
            if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
                return;

            if (!string.IsNullOrEmpty(track.AudioFormat) &&
                track.Bitrate > 0 &&
                track.BitsPerSample > 0 &&
                track.BaseDecibels.HasValue)
            {
                return;
            }

            try
            {
                string ext = Path.GetExtension(track.FilePath).TrimStart('.').ToUpperInvariant();
                track.AudioFormat = string.IsNullOrEmpty(ext) ? "AUDIO" : ext;

                using var tfile = TagLib.File.Create(track.FilePath);

                int bitrate = tfile.Properties.AudioBitrate;
                int bits = tfile.Properties.BitsPerSample;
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

                if (bits <= 0)
                {
                    bits = 16;
                }

                double? baseDb = null;
                if (!double.IsNaN(tfile.Tag.ReplayGainTrackGain))
                {
                    baseDb = tfile.Tag.ReplayGainTrackGain;
                }
                else if (!double.IsNaN(tfile.Tag.ReplayGainAlbumGain))
                {
                    baseDb = tfile.Tag.ReplayGainAlbumGain;
                }
                else if (!double.IsNaN(tfile.Tag.ReplayGainTrackPeak) && tfile.Tag.ReplayGainTrackPeak > 0)
                {
                    baseDb = 20.0 * Math.Log10(tfile.Tag.ReplayGainTrackPeak);
                }
                else
                {
                    baseDb = 0.0;
                }

                track.Bitrate = bitrate;
                track.BitsPerSample = bits;
                track.BaseDecibels = baseDb;
            }
            catch
            {
                if (string.IsNullOrEmpty(track.AudioFormat))
                {
                    string ext = Path.GetExtension(track.FilePath).TrimStart('.').ToUpperInvariant();
                    track.AudioFormat = string.IsNullOrEmpty(ext) ? "AUDIO" : ext;
                }
                if (track.BitsPerSample <= 0) track.BitsPerSample = 16;
                if (track.Bitrate <= 0) track.Bitrate = 320;
                if (!track.BaseDecibels.HasValue) track.BaseDecibels = 0.0;
            }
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
    }
}
