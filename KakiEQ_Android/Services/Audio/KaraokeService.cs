using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KakiEQ_Android.Models;
using Microsoft.Maui.Storage;
#if ANDROID || WINDOWS
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
#endif

namespace KakiEQ_Android.Services.Audio
{
    /// <summary>
    /// Motor Karaoke híbrido nativo para Android:
    /// - Separación IA on-device real usando UVR_MDXNET_1_9703.onnx + Microsoft.ML.OnnxRuntime + STFT/ISTFT 6144-pt C#.
    /// - Almacena la pista instrumental lista (.kinst WAV) en caché persistente.
    /// - Provee además supresión vocal DSP Mid/Side instantánea mientras se genera o cuando se desee modo inmediato.
    /// </summary>
    public static class KaraokeService
    {
#if ANDROID || WINDOWS
        private const string ModelDownloadUrl = "https://github.com/TRvlvr/model_repo/releases/download/all_public_uvr_models/UVR_MDXNET_1_9703.onnx";
        private const int TargetSampleRate = 44100;
        private const int Nfft = 6144; // 3 * 2048
        private const int HopLength = 1024;
        private const int DimF = 2048;
        private const int DimT = 256;
        private const int Trim = Nfft / 2; // 3072
        private const int ChunkSize = HopLength * (DimT - 1); // 261120
        private const int GenSize = ChunkSize - 2 * Trim;     // 254976
        private const int RfftBins = Nfft / 2 + 1;            // 3073
#endif

        private static string GetBaseDir()
        {
            string dir = FileSystem.AppDataDirectory;
            if (string.IsNullOrEmpty(dir))
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakiEQ");
            }
            return dir;
        }

        private static readonly string CacheDirectory = Path.Combine(GetBaseDir(), "KaraokeCache");
        private static readonly string ModelsDirectory = Path.Combine(GetBaseDir(), "Models");

        private static readonly ConcurrentDictionary<string, bool> CachedKeys = new();
        private static readonly SemaphoreSlim JobSerializationLock = new(1, 1);
#if ANDROID || WINDOWS
        private static readonly object SessionLock = new();
        private static InferenceSession? _onnxSession;
#endif

        private static readonly ConcurrentQueue<Track> HighPriorityQueue = new();
        private static readonly object PreloadLock = new();
        private static bool _isPreloaderRunning = false;

#if ANDROID || WINDOWS
        // Precomputed exact 6144-point periodic Hann & 3x2048 mixed-radix FFT tables
        private static readonly float[] HannWindow6144 = BuildPeriodicHann(Nfft);
        private static readonly int[] BitRev2048 = BuildBitRev(2048);
        private static readonly float[] Cos2048 = BuildTwiddleCos(2048);
        private static readonly float[] Sin2048 = BuildTwiddleSin(2048);
        private static readonly float[] Stage1Cos = BuildMixedRadixCos(2048, 1);
        private static readonly float[] Stage1Sin = BuildMixedRadixSin(2048, 1);
        private static readonly float[] Stage2Cos = BuildMixedRadixCos(2048, 2);
        private static readonly float[] Stage2Sin = BuildMixedRadixSin(2048, 2);
#endif

#if ANDROID || WINDOWS
        public static event EventHandler<Track>? TrackKaraokeReady;
#else
        public static event EventHandler<Track>? TrackKaraokeReady { add { } remove { } }
#endif

        static KaraokeService()
        {
            Initialize();
        }

        public static void Initialize()
        {
            try
            {
                Directory.CreateDirectory(CacheDirectory);
                Directory.CreateDirectory(ModelsDirectory);
                foreach (var file in Directory.GetFiles(CacheDirectory, "*.kinst"))
                {
                    string key = Path.GetFileNameWithoutExtension(file);
                    if (!string.IsNullOrEmpty(key))
                    {
                        CachedKeys[key] = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[KaraokeService] Init error: {ex.Message}");
            }
        }

        public static string GetTrackKey(Track track)
        {
            if (string.IsNullOrEmpty(track.FilePath)) return string.Empty;
            byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(track.FilePath.ToLowerInvariant()));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static string? GetInstrumentalPath(Track? track)
        {
            if (track == null || string.IsNullOrEmpty(track.FilePath)) return null;
            string key = GetTrackKey(track);
            if (string.IsNullOrEmpty(key)) return null;

            string expectedPath = Path.Combine(CacheDirectory, $"{key}.kinst");
            if (CachedKeys.ContainsKey(key) || File.Exists(expectedPath))
            {
                CachedKeys[key] = true;
                return expectedPath;
            }
            return null;
        }

        public static bool IsTrackReady(Track? track) => GetInstrumentalPath(track) != null;

        public static void ClearCache()
        {
            try
            {
                CachedKeys.Clear();
                if (Directory.Exists(CacheDirectory))
                {
                    foreach (var file in Directory.GetFiles(CacheDirectory, "*.kinst"))
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
            }
            catch { }
        }

        public static async Task<string?> SeparateTrackAsync(
            Track track,
            IProgress<int>? progress = null,
            Action<string>? statusCallback = null,
            CancellationToken cancellationToken = default)
        {
            if (track == null || string.IsNullOrEmpty(track.FilePath) || !File.Exists(track.FilePath))
                return null;

            string? existing = GetInstrumentalPath(track);
            if (existing != null)
            {
                progress?.Report(100);
                return existing;
            }

            string key = GetTrackKey(track);
            string targetKinstPath = Path.Combine(CacheDirectory, $"{key}.kinst");

            await JobSerializationLock.WaitAsync(cancellationToken);
            try
            {
                existing = GetInstrumentalPath(track);
                if (existing != null)
                {
                    progress?.Report(100);
                    return existing;
                }

#if ANDROID || WINDOWS
                string? modelPath = await EnsureOnnxModelDownloadedAsync(progress, statusCallback, cancellationToken);
                if (string.IsNullOrEmpty(modelPath) || !File.Exists(modelPath))
                {
                    return null;
                }

                statusCallback?.Invoke("Aislando voz e instrumental en el dispositivo (ONNX MDX-Net)...");

                string? resultPath = await Task.Run(
                    () => RunOnnxMdxSeparation(track.FilePath, targetKinstPath, modelPath, progress, cancellationToken),
                    cancellationToken);

                if (!string.IsNullOrEmpty(resultPath) && File.Exists(resultPath))
                {
                    CachedKeys[key] = true;
                    progress?.Report(100);
                    TrackKaraokeReady?.Invoke(null, track);
                    return resultPath;
                }
#else
                _ = statusCallback;
                _ = targetKinstPath;
#endif

                return null;
            }
            finally
            {
                JobSerializationLock.Release();
            }
        }

        public static void PrioritizeTrack(Track? track)
        {
            if (track == null || string.IsNullOrEmpty(track.FilePath) || IsTrackReady(track)) return;
            lock (PreloadLock)
            {
                HighPriorityQueue.Enqueue(track);
                if (!_isPreloaderRunning)
                {
                    _isPreloaderRunning = true;
                    _ = Task.Run(ProcessPreloadQueueAsync);
                }
            }
        }

        public static void EnqueueTracksForPreload(IEnumerable<Track>? tracks) => _ = tracks;

        private static async Task ProcessPreloadQueueAsync()
        {
            while (true)
            {
                Track? next = null;
                lock (PreloadLock)
                {
                    if (!HighPriorityQueue.TryDequeue(out next))
                    {
                        _isPreloaderRunning = false;
                        return;
                    }
                }

                if (next != null && !IsTrackReady(next))
                {
                    try { await SeparateTrackAsync(next); } catch { }
                }

                await Task.Delay(300);
            }
        }

#if ANDROID || WINDOWS
        private static async Task<string?> EnsureOnnxModelDownloadedAsync(
            IProgress<int>? progress,
            Action<string>? statusCallback,
            CancellationToken ct)
        {
            Directory.CreateDirectory(ModelsDirectory);
            string modelPath = Path.Combine(ModelsDirectory, "UVR_MDXNET_1_9703.onnx");
            if (File.Exists(modelPath) && new FileInfo(modelPath).Length > 10_000_000)
            {
                return modelPath;
            }

            try
            {
                statusCallback?.Invoke("Descargando modelo IA UVR_MDXNET_1_9703 (28 MB, única vez)...");
                progress?.Report(2);

                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(4) };
                using var resp = await http.GetAsync(ModelDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();

                long totalBytes = resp.Content.Headers.ContentLength ?? 29_000_000L;
                string tmpPath = modelPath + ".tmp";

                await using (var netStream = await resp.Content.ReadAsStreamAsync(ct))
                await using (var fs = File.Create(tmpPath))
                {
                    byte[] buffer = new byte[65536];
                    long received = 0;
                    int read;
                    while ((read = await netStream.ReadAsync(buffer, ct)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                        received += read;
                        int pct = Math.Clamp((int)(2 + 12.0 * received / Math.Max(1, totalBytes)), 2, 14);
                        progress?.Report(pct);
                    }
                }

                File.Move(tmpPath, modelPath, overwrite: true);
                return modelPath;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[KaraokeService] ONNX model download error: {ex.Message}");
                statusCallback?.Invoke("Sin red para descargar modelo IA (se usará DSP vocal en vivo).");
                return null;
            }
        }

        private static InferenceSession GetOrCreateSession(string modelPath)
        {
            lock (SessionLock)
            {
                if (_onnxSession != null) return _onnxSession;

                var opts = new SessionOptions
                {
                    GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                    IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount, 2, 4),
                    InterOpNumThreads = 1
                };
                _onnxSession = new InferenceSession(modelPath, opts);
                return _onnxSession;
            }
        }

        private static string? RunOnnxMdxSeparation(
            string inputPath,
            string outputKinstPath,
            string modelPath,
            IProgress<int>? progress,
            CancellationToken ct)
        {
            try
            {
                progress?.Report(15);

                if (!DecodeStereo44100(inputPath, out float[] mixL, out float[] mixR, out float peak, ct))
                    return null;

                int totalLen = mixL.Length;
                if (totalLen <= 0 || ct.IsCancellationRequested) return null;

                var session = GetOrCreateSession(modelPath);
                progress?.Report(20);

                // Pad mixture exactly as UVR_MDXNET: [zeros(Trim), signal, zeros(tailPad)]
                int padRight = GenSize + Trim - (totalLen % GenSize);
                int paddedLen = Trim + totalLen + padRight;
                float[] padL = new float[paddedLen];
                float[] padR = new float[paddedLen];
                Array.Copy(mixL, 0, padL, Trim, totalLen);
                Array.Copy(mixR, 0, padR, Trim, totalLen);

                int nChunks = Math.Max(1, (paddedLen - Trim) / GenSize);
                float[] vocL = new float[nChunks * GenSize];
                float[] vocR = new float[nChunks * GenSize];

                var inputTensor = new DenseTensor<float>(new[] { 1, 4, DimF, DimT });
                var inputName = session.InputMetadata.Keys.First();

                // Reusable scratch buffers for STFT / ISTFT
                float[] stftInput = new float[ChunkSize + 2 * Trim];
                float[] fftRe = new float[Nfft];
                float[] fftIm = new float[Nfft];
                float[] outSpecReL = new float[RfftBins * DimT];
                float[] outSpecImL = new float[RfftBins * DimT];
                float[] outSpecReR = new float[RfftBins * DimT];
                float[] outSpecImR = new float[RfftBins * DimT];
                float[] istftOutL = new float[ChunkSize];
                float[] istftOutR = new float[ChunkSize];
                float[] winEnv = new float[ChunkSize];

                for (int chunkIdx = 0; chunkIdx < nChunks; chunkIdx++)
                {
                    if (ct.IsCancellationRequested) return null;

                    int chunkStart = chunkIdx * GenSize;
                    int avail = Math.Min(ChunkSize, paddedLen - chunkStart);

                    ComputeChannelStftIntoTensor(padL, chunkStart, avail, inputTensor, chRe: 0, chIm: 1, stftInput, fftRe, fftIm);
                    ComputeChannelStftIntoTensor(padR, chunkStart, avail, inputTensor, chRe: 2, chIm: 3, stftInput, fftRe, fftIm);

                    var inputs = new List<NamedOnnxValue>(1)
                    {
                        NamedOnnxValue.CreateFromTensor(inputName, inputTensor)
                    };

                    using var results = session.Run(inputs);
                    var outputTensor = results.First().AsTensor<float>();

                    Array.Clear(outSpecReL, 0, outSpecReL.Length);
                    Array.Clear(outSpecImL, 0, outSpecImL.Length);
                    Array.Clear(outSpecReR, 0, outSpecReR.Length);
                    Array.Clear(outSpecImR, 0, outSpecImR.Length);

                    for (int f = 0; f < DimF; f++)
                    {
                        int rowOffset = f * DimT;
                        for (int t = 0; t < DimT; t++)
                        {
                            outSpecReL[rowOffset + t] = outputTensor[0, 0, f, t];
                            outSpecImL[rowOffset + t] = outputTensor[0, 1, f, t];
                            outSpecReR[rowOffset + t] = outputTensor[0, 2, f, t];
                            outSpecImR[rowOffset + t] = outputTensor[0, 3, f, t];
                        }
                    }

                    ComputeChannelIstft(outSpecReL, outSpecImL, istftOutL, winEnv, computeEnv: true, stftInput, fftRe, fftIm);
                    ComputeChannelIstft(outSpecReR, outSpecImR, istftOutR, winEnv, computeEnv: false, stftInput, fftRe, fftIm);

                    int dstBase = chunkIdx * GenSize;
                    Array.Copy(istftOutL, Trim, vocL, dstBase, GenSize);
                    Array.Copy(istftOutR, Trim, vocR, dstBase, GenSize);

                    int pct = Math.Clamp(20 + (int)Math.Round(76.0 * (chunkIdx + 1) / nChunks), 20, 96);
                    progress?.Report(pct);
                }

                // Subtract estimated vocals cleanly and write WAV .kinst atomically
                string tmpWav = outputKinstPath + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(outputKinstPath)!);

                using (var fs = File.Create(tmpWav))
                using (var bw = new BinaryWriter(fs))
                {
                    int dataBytes = totalLen * 2 * sizeof(short);
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + dataBytes);
                    bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16);
                    bw.Write((short)1); // PCM
                    bw.Write((short)2); // Stereo
                    bw.Write(TargetSampleRate);
                    bw.Write(TargetSampleRate * 4);
                    bw.Write((short)4);
                    bw.Write((short)16);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(dataBytes);

                    byte[] pcmBytes = new byte[Math.Min(65536, dataBytes)];
                    int bytePos = 0;

                    for (int i = 0; i < totalLen; i++)
                    {
                        float instL = (mixL[i] - vocL[i] * 1.035f) * peak;
                        float instR = (mixR[i] - vocR[i] * 1.035f) * peak;

                        short sL = (short)Math.Clamp(instL * 32767f, -32768f, 32767f);
                        short sR = (short)Math.Clamp(instR * 32767f, -32768f, 32767f);

                        if (bytePos + 4 > pcmBytes.Length)
                        {
                            bw.Write(pcmBytes, 0, bytePos);
                            bytePos = 0;
                        }

                        pcmBytes[bytePos++] = (byte)(sL & 0xFF);
                        pcmBytes[bytePos++] = (byte)((sL >> 8) & 0xFF);
                        pcmBytes[bytePos++] = (byte)(sR & 0xFF);
                        pcmBytes[bytePos++] = (byte)((sR >> 8) & 0xFF);
                    }

                    if (bytePos > 0) bw.Write(pcmBytes, 0, bytePos);
                }

                File.Move(tmpWav, outputKinstPath, overwrite: true);
                progress?.Report(100);
                return outputKinstPath;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[KaraokeService] ONNX MDX separation error: {ex.Message}");
                return null;
            }
        }

        private static bool DecodeStereo44100(string filePath, out float[] outL, out float[] outR, out float maxPeak, CancellationToken ct)
        {
            outL = Array.Empty<float>();
            outR = Array.Empty<float>();
            maxPeak = 1.0f;

            using var reader = AudioPcmDecoder.OpenReader(filePath);
            if (reader == null) return false;

            int srcRate = Math.Max(8000, reader.SampleRate);
            int ch = Math.Clamp(reader.Channels, 1, 2);
            int estSrcFrames = Math.Max(44100, (int)(reader.TotalDurationSeconds * srcRate) + 4096);

            var rawL = new List<float>(estSrcFrames);
            var rawR = new List<float>(estSrcFrames);
            float[] chunk = new float[8192 * ch];

            while (!ct.IsCancellationRequested)
            {
                int frames = reader.ReadInterleavedFloats(chunk, 8192);
                if (frames <= 0) break;

                if (ch == 1)
                {
                    for (int i = 0; i < frames; i++)
                    {
                        float s = chunk[i];
                        rawL.Add(s);
                        rawR.Add(s);
                    }
                }
                else
                {
                    for (int i = 0; i < frames; i++)
                    {
                        rawL.Add(chunk[i * 2]);
                        rawR.Add(chunk[i * 2 + 1]);
                    }
                }
            }

            if (ct.IsCancellationRequested || rawL.Count == 0) return false;

            if (srcRate == TargetSampleRate)
            {
                outL = rawL.ToArray();
                outR = rawR.ToArray();
            }
            else
            {
                double ratio = (double)srcRate / TargetSampleRate;
                int dstLen = Math.Max(1, (int)Math.Round(rawL.Count / ratio));
                outL = new float[dstLen];
                outR = new float[dstLen];
                int lastIdx = rawL.Count - 1;

                for (int i = 0; i < dstLen; i++)
                {
                    double srcPos = i * ratio;
                    int idx = (int)srcPos;
                    float frac = (float)(srcPos - idx);
                    int next = idx < lastIdx ? idx + 1 : lastIdx;
                    outL[i] = rawL[idx] + (rawL[next] - rawL[idx]) * frac;
                    outR[i] = rawR[idx] + (rawR[next] - rawR[idx]) * frac;
                }
            }

            float peak = 0f;
            for (int i = 0; i < outL.Length; i++)
            {
                float aL = MathF.Abs(outL[i]);
                float aR = MathF.Abs(outR[i]);
                if (aL > peak) peak = aL;
                if (aR > peak) peak = aR;
            }

            if (peak > 1e-6f)
            {
                float invPeak = 1.0f / peak;
                for (int i = 0; i < outL.Length; i++)
                {
                    outL[i] *= invPeak;
                    outR[i] *= invPeak;
                }
                maxPeak = peak;
            }

            return true;
        }

        private static void ComputeChannelStftIntoTensor(
            float[] padSignal,
            int chunkStart,
            int avail,
            DenseTensor<float> tensor,
            int chRe,
            int chIm,
            float[] centeredBuf,
            float[] fftRe,
            float[] fftIm)
        {
            // Fill ChunkSize signal into middle [Trim .. Trim + ChunkSize]
            Array.Clear(centeredBuf, 0, centeredBuf.Length);
            int copyLen = Math.Min(ChunkSize, avail);
            Array.Copy(padSignal, chunkStart, centeredBuf, Trim, copyLen);

            // Reflection center padding matching torch.stft(..., center=True)
            for (int i = 0; i < Trim; i++)
            {
                int refL = Math.Min(ChunkSize - 1, Trim - i);
                centeredBuf[i] = centeredBuf[Trim + refL];

                int refR = Math.Max(0, ChunkSize - 2 - i);
                centeredBuf[Trim + ChunkSize + i] = centeredBuf[Trim + refR];
            }

            for (int t = 0; t < DimT; t++)
            {
                int frameStart = t * HopLength;
                for (int n = 0; n < Nfft; n++)
                {
                    fftRe[n] = centeredBuf[frameStart + n] * HannWindow6144[n];
                    fftIm[n] = 0f;
                }

                Fft6144InPlace(fftRe, fftIm);

                // Zero first 3 bins matching UVR_MDXNET preprocessing (spek[:, :, :3, :] = 0)
                for (int f = 0; f < 3; f++)
                {
                    tensor[0, chRe, f, t] = 0f;
                    tensor[0, chIm, f, t] = 0f;
                }
                for (int f = 3; f < DimF; f++)
                {
                    tensor[0, chRe, f, t] = fftRe[f];
                    tensor[0, chIm, f, t] = fftIm[f];
                }
            }
        }

        private static void ComputeChannelIstft(
            float[] specRe,
            float[] specIm,
            float[] outChunk,
            float[] winEnvScratch,
            bool computeEnv,
            float[] overlapBuf,
            float[] fftRe,
            float[] fftIm)
        {
            Array.Clear(overlapBuf, 0, overlapBuf.Length);
            if (computeEnv) Array.Clear(winEnvScratch, 0, winEnvScratch.Length);

            for (int t = 0; t < DimT; t++)
            {
                Array.Clear(fftRe, 0, Nfft);
                Array.Clear(fftIm, 0, Nfft);

                for (int f = 0; f < DimF; f++)
                {
                    float re = specRe[f * DimT + t];
                    float im = specIm[f * DimT + t];
                    fftRe[f] = re;
                    fftIm[f] = -im;
                    if (f > 0)
                    {
                        fftRe[Nfft - f] = re;
                        fftIm[Nfft - f] = im;
                    }
                }

                Fft6144InPlace(fftRe, fftIm);

                const float invN = 1.0f / Nfft;
                int baseOffset = t * HopLength;
                for (int n = 0; n < Nfft; n++)
                {
                    int outIdx = baseOffset - Trim + n;
                    if (outIdx >= 0 && outIdx < ChunkSize)
                    {
                        float w = HannWindow6144[n];
                        overlapBuf[outIdx] += fftRe[n] * invN * w;
                        if (computeEnv)
                        {
                            winEnvScratch[outIdx] += w * w;
                        }
                    }
                }
            }

            for (int i = 0; i < ChunkSize; i++)
            {
                outChunk[i] = winEnvScratch[i] > 1e-8f ? overlapBuf[i] / winEnvScratch[i] : 0f;
            }
        }

        private static void Fft6144InPlace(float[] re, float[] im)
        {
            const int M = 2048;
            // Deinterleave mod-3 sequences into 3 segments of 2048 stored temporarily via stack/reusable? No allocs:
            // Allocate thread-local or small 2048 buffers once per call (only ~48 KB or ThreadStatic)
            var (re0, im0, re1, im1, re2, im2) = ScratchBuffers.Value!;

            for (int m = 0; m < M; m++)
            {
                int n = m * 3;
                re0[m] = re[n]; im0[m] = im[n];
                re1[m] = re[n + 1]; im1[m] = im[n + 1];
                re2[m] = re[n + 2]; im2[m] = im[n + 2];
            }

            Fft2048InPlace(re0, im0);
            Fft2048InPlace(re1, im1);
            Fft2048InPlace(re2, im2);

            const float w3Re = -0.5f;
            const float w3Im = -0.8660254037844386f; // -sqrt(3)/2

            for (int k0 = 0; k0 < M; k0++)
            {
                float t0Re = re0[k0];
                float t0Im = im0[k0];

                float c1 = Stage1Cos[k0], s1 = Stage1Sin[k0];
                float t1Re = re1[k0] * c1 - im1[k0] * s1;
                float t1Im = re1[k0] * s1 + im1[k0] * c1;

                float c2 = Stage2Cos[k0], s2 = Stage2Sin[k0];
                float t2Re = re2[k0] * c2 - im2[k0] * s2;
                float t2Im = re2[k0] * s2 + im2[k0] * c2;

                // X[k0] = t0 + t1 + t2
                re[k0] = t0Re + t1Re + t2Re;
                im[k0] = t0Im + t1Im + t2Im;

                // X[k0 + M] = t0 + w3*t1 + conj(w3)*t2
                float w3t1Re = w3Re * t1Re - w3Im * t1Im;
                float w3t1Im = w3Re * t1Im + w3Im * t1Re;
                float w3ct2Re = w3Re * t2Re + w3Im * t2Im;
                float w3ct2Im = w3Re * t2Im - w3Im * t2Re;
                re[k0 + M] = t0Re + w3t1Re + w3ct2Re;
                im[k0 + M] = t0Im + w3t1Im + w3ct2Im;

                // X[k0 + 2M] = t0 + conj(w3)*t1 + w3*t2
                float w3ct1Re = w3Re * t1Re + w3Im * t1Im;
                float w3ct1Im = w3Re * t1Im - w3Im * t1Re;
                float w3t2Re = w3Re * t2Re - w3Im * t2Im;
                float w3t2Im = w3Re * t2Im + w3Im * t2Re;
                re[k0 + 2 * M] = t0Re + w3ct1Re + w3t2Re;
                im[k0 + 2 * M] = t0Im + w3ct1Im + w3t2Im;
            }
        }

        private static readonly ThreadLocal<(float[], float[], float[], float[], float[], float[])> ScratchBuffers =
            new(() => (new float[2048], new float[2048], new float[2048], new float[2048], new float[2048], new float[2048]));

        private static void Fft2048InPlace(float[] re, float[] im)
        {
            const int n = 2048;
            for (int i = 0; i < n; i++)
            {
                int j = BitRev2048[i];
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                int half = len >> 1;
                int step = n / len;
                for (int i = 0; i < n; i += len)
                {
                    int tbl = 0;
                    for (int k = 0; k < half; k++)
                    {
                        float wRe = Cos2048[tbl];
                        float wIm = Sin2048[tbl];
                        tbl += step;

                        int even = i + k;
                        int odd = even + half;
                        float tRe = wRe * re[odd] - wIm * im[odd];
                        float tIm = wRe * im[odd] + wIm * re[odd];
                        re[odd] = re[even] - tRe;
                        im[odd] = im[even] - tIm;
                        re[even] += tRe;
                        im[even] += tIm;
                    }
                }
            }
        }

        private static float[] BuildPeriodicHann(int n)
        {
            var w = new float[n];
            for (int i = 0; i < n; i++) w[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / n));
            return w;
        }

        private static int[] BuildBitRev(int n)
        {
            var rev = new int[n];
            int bits = (int)Math.Log2(n);
            for (int i = 0; i < n; i++)
            {
                int r = 0, x = i;
                for (int b = 0; b < bits; b++) { r = (r << 1) | (x & 1); x >>= 1; }
                rev[i] = r;
            }
            return rev;
        }

        private static float[] BuildTwiddleCos(int n)
        {
            var c = new float[n / 2];
            for (int k = 0; k < c.Length; k++) c[k] = MathF.Cos(-2f * MathF.PI * k / n);
            return c;
        }

        private static float[] BuildTwiddleSin(int n)
        {
            var s = new float[n / 2];
            for (int k = 0; k < s.Length; k++) s[k] = MathF.Sin(-2f * MathF.PI * k / n);
            return s;
        }

        private static float[] BuildMixedRadixCos(int subN, int r)
        {
            var c = new float[subN];
            for (int k = 0; k < subN; k++) c[k] = MathF.Cos(-2f * MathF.PI * r * k / (3f * subN));
            return c;
        }

        private static float[] BuildMixedRadixSin(int subN, int r)
        {
            var s = new float[subN];
            for (int k = 0; k < subN; k++) s[k] = MathF.Sin(-2f * MathF.PI * r * k / (3f * subN));
            return s;
        }
#endif
    }
}
