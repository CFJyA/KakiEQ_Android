using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

#if ANDROID
using Android.Media;
#endif

namespace KakiEQ_Android.Services.Audio
{
    public interface IPcmReader : IDisposable
    {
        int SampleRate { get; }
        int Channels { get; }
        double TotalDurationSeconds { get; }
        bool Seek(double seconds);
        int ReadInterleavedFloats(float[] destination, int maxFrames);
    }

    public static class AudioPcmDecoder
    {
        public static IPcmReader? OpenReader(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return null;

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".wav" || ext == ".kinst")
            {
                var wav = WavPcmReader.TryOpen(filePath);
                if (wav != null) return wav;
            }

#if ANDROID
            return AndroidMediaCodecPcmReader.TryOpen(filePath);
#else
            return null;
#endif
        }

        /// <summary>
        /// Decodes multi-section decimated mono float buffers for offline DSP (BPM, Camelot Key, LUFS)
        /// without reading entire tracks into memory.
        /// </summary>
        public static List<float[]> DecodeMultiSectionMono(
            string filePath,
            bool fullFileIfShort,
            double[] anchorFractions,
            double windowSeconds,
            out int origSampleRate,
            out int origChannels,
            out double effectiveSampleRate,
            out double totalSeconds,
            CancellationToken ct = default)
        {
            origSampleRate = 44100;
            origChannels = 2;
            effectiveSampleRate = 22050.0;
            totalSeconds = 0.0;

            var sections = new List<float[]>(4);
            using var reader = OpenReader(filePath);
            if (reader == null || reader.SampleRate <= 0 || reader.Channels <= 0)
                return sections;

            origSampleRate = reader.SampleRate;
            origChannels = Math.Max(1, reader.Channels);
            totalSeconds = reader.TotalDurationSeconds;

            int decim = origSampleRate >= 80000 ? 4 : (origSampleRate >= 36000 ? 2 : 1);
            effectiveSampleRate = (double)origSampleRate / decim;

            if (totalSeconds <= 0.1 || (fullFileIfShort && totalSeconds <= 64.0))
            {
                double len = totalSeconds > 0 ? Math.Max(8.0, totalSeconds) : 45.0;
                sections.Add(ReadMonoDecimatedWindow(reader, 0.0, len, origSampleRate, origChannels, decim, ct));
            }
            else
            {
                foreach (double a in anchorFractions)
                {
                    if (ct.IsCancellationRequested) break;
                    double start = Math.Max(0.0, totalSeconds * a - windowSeconds * 0.5);
                    double len = Math.Min(windowSeconds, Math.Max(0.0, totalSeconds - start - 0.4));
                    if (len >= 5.0)
                    {
                        var sec = ReadMonoDecimatedWindow(reader, start, len, origSampleRate, origChannels, decim, ct);
                        if (sec.Length > 0) sections.Add(sec);
                    }
                }

                if (sections.Count == 0 && !ct.IsCancellationRequested)
                {
                    sections.Add(ReadMonoDecimatedWindow(reader, 0.0, Math.Min(windowSeconds, Math.Max(6.0, totalSeconds)), origSampleRate, origChannels, decim, ct));
                }
            }

            return sections;
        }

        private static float[] ReadMonoDecimatedWindow(
            IPcmReader reader,
            double startSec,
            double durationSec,
            int origSr,
            int ch,
            int decim,
            CancellationToken ct)
        {
            if (startSec > 0.05)
            {
                reader.Seek(startSec);
            }

            int origTargetFrames = (int)Math.Round(durationSec * origSr);
            int outCap = Math.Max(1, (origTargetFrames + decim - 1) / decim);
            float[] outMono = new float[outCap];
            float[] ioBuf = new float[4096 * ch];
            int filledOrig = 0;
            int outIdx = 0;
            float acc = 0f;
            int accCount = 0;

            while (filledOrig < origTargetFrames && !ct.IsCancellationRequested)
            {
                int framesToRead = Math.Min(4096, origTargetFrames - filledOrig);
                int framesRead = reader.ReadInterleavedFloats(ioBuf, framesToRead);
                if (framesRead <= 0) break;

                for (int f = 0; f < framesRead; f++)
                {
                    float sum = 0f;
                    int baseIdx = f * ch;
                    for (int c = 0; c < ch; c++) sum += ioBuf[baseIdx + c];
                    acc += sum / ch;
                    accCount++;
                    filledOrig++;

                    if (accCount == decim)
                    {
                        if (outIdx < outMono.Length) outMono[outIdx++] = acc / decim;
                        acc = 0f;
                        accCount = 0;
                    }
                }
            }

            if (outIdx < outMono.Length)
                Array.Resize(ref outMono, outIdx);

            return outMono;
        }
    }

    internal sealed class WavPcmReader : IPcmReader
    {
        private readonly FileStream _fs;
        private readonly BinaryReader _br;
        private readonly int _audioFormat; // 1 = PCM int, 3 = IEEE float
        private readonly int _bitsPerSample;
        private readonly int _blockAlign;
        private readonly long _dataStart;
        private readonly long _dataSize;
        private byte[] _rawBuf = Array.Empty<byte>();

        public int SampleRate { get; }
        public int Channels { get; }
        public double TotalDurationSeconds { get; }

        private WavPcmReader(FileStream fs, int fmt, int sr, int ch, int bits, long dataStart, long dataSize)
        {
            _fs = fs;
            _br = new BinaryReader(fs, System.Text.Encoding.ASCII, leaveOpen: true);
            _audioFormat = fmt;
            SampleRate = sr;
            Channels = Math.Max(1, ch);
            _bitsPerSample = bits;
            _blockAlign = Math.Max(1, Channels * Math.Max(1, bits / 8));
            _dataStart = dataStart;
            _dataSize = dataSize;

            long totalFrames = _dataSize / _blockAlign;
            TotalDurationSeconds = SampleRate > 0 ? (double)totalFrames / SampleRate : 0.0;
            _fs.Position = _dataStart;
        }

        public static WavPcmReader? TryOpen(string path)
        {
            FileStream? fs = null;
            try
            {
                fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var br = new BinaryReader(fs, System.Text.Encoding.ASCII, leaveOpen: true);
                if (fs.Length < 44) { fs.Dispose(); return null; }

                string riff = new string(br.ReadChars(4));
                br.ReadInt32(); // fileSize
                string wave = new string(br.ReadChars(4));
                if (riff != "RIFF" || wave != "WAVE")
                {
                    fs.Dispose();
                    return null;
                }

                int audioFmt = 1, ch = 2, sr = 44100, bits = 16;
                long dataStart = 0, dataSize = 0;

                while (fs.Position + 8 <= fs.Length)
                {
                    string chunkId = new string(br.ReadChars(4));
                    int chunkSize = br.ReadInt32();
                    if (chunkSize < 0) break;

                    if (chunkId == "fmt ")
                    {
                        audioFmt = br.ReadInt16();
                        ch = br.ReadInt16();
                        sr = br.ReadInt32();
                        br.ReadInt32(); // byteRate
                        br.ReadInt16(); // blockAlign
                        bits = br.ReadInt16();
                        int remaining = chunkSize - 16;
                        if (audioFmt == unchecked((short)0xFFFE) && remaining >= 24)
                        {
                            br.ReadInt16(); // cbSize
                            br.ReadInt16(); // validBits
                            br.ReadInt32(); // channelMask
                            int subFmt = br.ReadInt16();
                            audioFmt = subFmt;
                            remaining -= 10;
                        }
                        if (remaining > 0) fs.Seek(remaining, SeekOrigin.Current);
                    }
                    else if (chunkId == "data")
                    {
                        dataStart = fs.Position;
                        dataSize = Math.Min(chunkSize, fs.Length - dataStart);
                        break;
                    }
                    else
                    {
                        fs.Seek(chunkSize + (chunkSize & 1), SeekOrigin.Current);
                    }
                }

                if (dataStart <= 0 || dataSize <= 0 || (audioFmt != 1 && audioFmt != 3))
                {
                    fs.Dispose();
                    return null;
                }

                return new WavPcmReader(fs, audioFmt, sr, ch, bits, dataStart, dataSize);
            }
            catch
            {
                fs?.Dispose();
                return null;
            }
        }

        public bool Seek(double seconds)
        {
            long frame = (long)Math.Max(0, Math.Round(seconds * SampleRate));
            long byteOffset = frame * _blockAlign;
            byteOffset = Math.Clamp(byteOffset, 0, _dataSize);
            byteOffset = (byteOffset / _blockAlign) * _blockAlign;
            _fs.Position = _dataStart + byteOffset;
            return true;
        }

        public int ReadInterleavedFloats(float[] destination, int maxFrames)
        {
            if (maxFrames <= 0) return 0;
            long remainingBytes = (_dataStart + _dataSize) - _fs.Position;
            if (remainingBytes < _blockAlign) return 0;

            int bytesWanted = Math.Min(maxFrames * _blockAlign, (int)Math.Min(int.MaxValue, remainingBytes));
            bytesWanted = (bytesWanted / _blockAlign) * _blockAlign;
            if (bytesWanted <= 0) return 0;

            if (_rawBuf.Length < bytesWanted) _rawBuf = new byte[bytesWanted];
            int bytesRead = 0;
            while (bytesRead < bytesWanted)
            {
                int r = _fs.Read(_rawBuf, bytesRead, bytesWanted - bytesRead);
                if (r <= 0) break;
                bytesRead += r;
            }

            int framesRead = bytesRead / _blockAlign;
            int samplesRead = framesRead * Channels;
            PcmBytesToFloats(_rawBuf, bytesRead, destination, samplesRead, _bitsPerSample, _audioFormat == 3);
            return framesRead;
        }

        internal static void PcmBytesToFloats(byte[] src, int byteLen, float[] dst, int maxSamples, int bitsPerSample, bool isFloat)
        {
            if (isFloat && bitsPerSample == 32)
            {
                Buffer.BlockCopy(src, 0, dst, 0, Math.Min(byteLen, maxSamples * 4));
                return;
            }

            if (bitsPerSample == 16)
            {
                int count = Math.Min(maxSamples, byteLen / 2);
                const float scale16 = 1f / 32768f;
                for (int i = 0, o = 0; i < count; i++, o += 2)
                {
                    short v = (short)(src[o] | (src[o + 1] << 8));
                    dst[i] = v * scale16;
                }
            }
            else if (bitsPerSample == 24)
            {
                int count = Math.Min(maxSamples, byteLen / 3);
                const float scale24 = 1f / 8388608f;
                for (int i = 0, o = 0; i < count; i++, o += 3)
                {
                    int v = src[o] | (src[o + 1] << 8) | ((sbyte)src[o + 2] << 16);
                    dst[i] = v * scale24;
                }
            }
            else if (bitsPerSample == 32)
            {
                int count = Math.Min(maxSamples, byteLen / 4);
                const float scale32 = 1f / 2147483648f;
                for (int i = 0, o = 0; i < count; i++, o += 4)
                {
                    int v = src[o] | (src[o + 1] << 8) | (src[o + 2] << 16) | ((sbyte)src[o + 3] << 24);
                    dst[i] = v * scale32;
                }
            }
            else if (bitsPerSample == 8)
            {
                int count = Math.Min(maxSamples, byteLen);
                const float scale8 = 1f / 128f;
                for (int i = 0; i < count; i++)
                {
                    dst[i] = (src[i] - 128) * scale8;
                }
            }
        }

        public void Dispose()
        {
            _br.Dispose();
            _fs.Dispose();
        }
    }

#if ANDROID
    internal sealed class AndroidMediaCodecPcmReader : IPcmReader
    {
        private readonly MediaExtractor _extractor;
        private MediaCodec _codec;
        private readonly MediaCodec.BufferInfo _bufInfo = new();
        private bool _inputEos;
        private bool _outputEos;
        private int _pcmEncodingBits = 16;
        private bool _pcmIsFloat = false;
        private byte[] _rawScratch = new byte[32768];
        private float[] _decodedScratch = new float[16384];
        private float[] _leftover = new float[32768];
        private int _leftoverStart = 0;
        private int _leftoverCount = 0;

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public double TotalDurationSeconds { get; private set; }

        private AndroidMediaCodecPcmReader(MediaExtractor extractor, MediaCodec codec, int sr, int ch, double durSec, int pcmBits, bool isFloat)
        {
            _extractor = extractor;
            _codec = codec;
            SampleRate = sr;
            Channels = Math.Max(1, ch);
            TotalDurationSeconds = durSec;
            _pcmEncodingBits = pcmBits;
            _pcmIsFloat = isFloat;
        }

        public static AndroidMediaCodecPcmReader? TryOpen(string path)
        {
            MediaExtractor? extractor = null;
            MediaCodec? codec = null;
            try
            {
                extractor = new MediaExtractor();
                extractor.SetDataSource(path);

                int audioIdx = -1;
                MediaFormat? format = null;
                for (int i = 0; i < extractor.TrackCount; i++)
                {
                    var f = extractor.GetTrackFormat(i);
                    string? mime = f.GetString(MediaFormat.KeyMime);
                    if (!string.IsNullOrEmpty(mime) && mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
                    {
                        audioIdx = i;
                        format = f;
                        break;
                    }
                }

                if (audioIdx < 0 || format == null)
                {
                    extractor.Release();
                    return null;
                }

                extractor.SelectTrack(audioIdx);
                string trackMime = format.GetString(MediaFormat.KeyMime)!;
                int sr = format.ContainsKey(MediaFormat.KeySampleRate) ? format.GetInteger(MediaFormat.KeySampleRate) : 44100;
                int ch = format.ContainsKey(MediaFormat.KeyChannelCount) ? format.GetInteger(MediaFormat.KeyChannelCount) : 2;
                long durUs = format.ContainsKey(MediaFormat.KeyDuration) ? format.GetLong(MediaFormat.KeyDuration) : 0L;

                int bits = 16;
                bool isFloat = false;
                if (OperatingSystem.IsAndroidVersionAtLeast(24) && format.ContainsKey(MediaFormat.KeyPcmEncoding))
                {
                    int enc = format.GetInteger(MediaFormat.KeyPcmEncoding);
                    UpdateEncodingFields(enc, ref bits, ref isFloat);
                }

                codec = MediaCodec.CreateDecoderByType(trackMime);
                codec.Configure(format, null, null, 0);
                codec.Start();

                return new AndroidMediaCodecPcmReader(extractor, codec, sr, ch, durUs / 1_000_000.0, bits, isFloat);
            }
            catch
            {
                try { codec?.Stop(); } catch { }
                try { codec?.Release(); } catch { }
                try { extractor?.Release(); } catch { }
                return null;
            }
        }

        private static void UpdateEncodingFields(int pcmEncoding, ref int bits, ref bool isFloat)
        {
            switch (pcmEncoding)
            {
                case (int)Android.Media.Encoding.PcmFloat:
                    bits = 32;
                    isFloat = true;
                    break;
                case 21: // ENCODING_PCM_24BIT_PACKED (API 31+)
                    bits = 24;
                    isFloat = false;
                    break;
                case 22: // ENCODING_PCM_32BIT (API 31+)
                    bits = 32;
                    isFloat = false;
                    break;
                case (int)Android.Media.Encoding.Pcm8bit:
                    bits = 8;
                    isFloat = false;
                    break;
                default:
                    bits = 16;
                    isFloat = false;
                    break;
            }
        }

        public bool Seek(double seconds)
        {
            try
            {
                _codec.Flush();
                long us = (long)Math.Max(0, seconds * 1_000_000.0);
                _extractor.SeekTo(us, MediaExtractorSeekTo.ClosestSync);
                _inputEos = false;
                _outputEos = false;
                _leftoverStart = 0;
                _leftoverCount = 0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public int ReadInterleavedFloats(float[] destination, int maxFrames)
        {
            if (maxFrames <= 0) return 0;

            int ch = Math.Max(1, Channels);
            int maxSamplesWanted = maxFrames * ch;
            int outSamples = 0;

            if (_leftoverCount > 0)
            {
                int copy = Math.Min(_leftoverCount, maxSamplesWanted);
                Array.Copy(_leftover, _leftoverStart, destination, 0, copy);
                outSamples += copy;
                _leftoverStart += copy;
                _leftoverCount -= copy;
                if (_leftoverCount == 0) _leftoverStart = 0;
            }

            int emptyLoops = 0;
            while (outSamples < maxSamplesWanted && !_outputEos && emptyLoops < 80)
            {
                if (!_inputEos)
                {
                    int inIdx = _codec.DequeueInputBuffer(4000);
                    if (inIdx >= 0)
                    {
                        var inBuf = _codec.GetInputBuffer(inIdx);
                        if (inBuf != null)
                        {
                            inBuf.Clear();
                            int sampleSize = _extractor.ReadSampleData(inBuf, 0);
                            if (sampleSize < 0)
                            {
                                _codec.QueueInputBuffer(inIdx, 0, 0, 0, MediaCodecBufferFlags.EndOfStream);
                                _inputEos = true;
                            }
                            else
                            {
                                long pts = _extractor.SampleTime;
                                _codec.QueueInputBuffer(inIdx, 0, sampleSize, pts, 0);
                                _extractor.Advance();
                            }
                        }
                    }
                }

                int outIdx = _codec.DequeueOutputBuffer(_bufInfo, 6000);
                if (outIdx >= 0)
                {
                    emptyLoops = 0;
                    try
                    {
                        if (_bufInfo.Size > 0)
                        {
                            var outBuf = _codec.GetOutputBuffer(outIdx);
                            if (outBuf != null)
                            {
                                int size = _bufInfo.Size;
                                if (_rawScratch.Length < size) _rawScratch = new byte[size];
                                outBuf.Position(_bufInfo.Offset);
                                outBuf.Get(_rawScratch, 0, size);

                                int bytesPerSample = Math.Max(1, _pcmEncodingBits / 8);
                                int decodedSamples = size / bytesPerSample;
                                if (_decodedScratch.Length < decodedSamples)
                                    _decodedScratch = new float[decodedSamples];

                                WavPcmReader.PcmBytesToFloats(_rawScratch, size, _decodedScratch, decodedSamples, _pcmEncodingBits, _pcmIsFloat);

                                int chNow = Math.Max(1, Channels);
                                decodedSamples = (decodedSamples / chNow) * chNow;

                                int canCopy = Math.Min(decodedSamples, maxSamplesWanted - outSamples);
                                if (canCopy > 0)
                                {
                                    Array.Copy(_decodedScratch, 0, destination, outSamples, canCopy);
                                    outSamples += canCopy;
                                }

                                int rem = decodedSamples - canCopy;
                                if (rem > 0)
                                {
                                    EnsureLeftoverCapacity(_leftoverCount + rem);
                                    if (_leftoverStart > 0 && _leftoverCount > 0)
                                    {
                                        Array.Copy(_leftover, _leftoverStart, _leftover, 0, _leftoverCount);
                                        _leftoverStart = 0;
                                    }
                                    else if (_leftoverCount == 0)
                                    {
                                        _leftoverStart = 0;
                                    }
                                    Array.Copy(_decodedScratch, canCopy, _leftover, _leftoverStart + _leftoverCount, rem);
                                    _leftoverCount += rem;
                                }
                            }
                        }

                        if ((_bufInfo.Flags & MediaCodecBufferFlags.EndOfStream) != 0)
                        {
                            _outputEos = true;
                        }
                    }
                    finally
                    {
                        _codec.ReleaseOutputBuffer(outIdx, false);
                    }
                }
                else if (outIdx == (int)MediaCodecInfoState.OutputFormatChanged)
                {
                    var newFmt = _codec.OutputFormat;
                    if (newFmt != null)
                    {
                        if (newFmt.ContainsKey(MediaFormat.KeySampleRate))
                            SampleRate = newFmt.GetInteger(MediaFormat.KeySampleRate);
                        if (newFmt.ContainsKey(MediaFormat.KeyChannelCount))
                            Channels = Math.Max(1, newFmt.GetInteger(MediaFormat.KeyChannelCount));
                        if (OperatingSystem.IsAndroidVersionAtLeast(24) && newFmt.ContainsKey(MediaFormat.KeyPcmEncoding))
                        {
                            int enc = newFmt.GetInteger(MediaFormat.KeyPcmEncoding);
                            int bits = _pcmEncodingBits;
                            bool flt = _pcmIsFloat;
                            UpdateEncodingFields(enc, ref bits, ref flt);
                            _pcmEncodingBits = bits;
                            _pcmIsFloat = flt;
                        }
                        ch = Math.Max(1, Channels);
                        maxSamplesWanted = maxFrames * ch;
                    }
                }
                else
                {
                    emptyLoops++;
                }
            }

            return outSamples / Math.Max(1, Channels);
        }

        private void EnsureLeftoverCapacity(int needed)
        {
            if (_leftover.Length >= needed) return;
            var bigger = new float[Math.Max(needed, _leftover.Length * 2)];
            if (_leftoverCount > 0)
            {
                Array.Copy(_leftover, _leftoverStart, bigger, 0, _leftoverCount);
            }
            _leftover = bigger;
            _leftoverStart = 0;
        }

        public void Dispose()
        {
            try { _codec.Stop(); } catch { }
            try { _codec.Release(); } catch { }
            try { _extractor.Release(); } catch { }
        }
    }
#endif
}
