using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KakiEQ_Android.Helpers;

#if ANDROID
using Android.Content;
using Android.Media;
using Android.OS;
#endif

namespace KakiEQ_Android.Services.Audio
{
    public class MobileAudioEngine : IAudioEngine, IDisposable
    {
        private readonly record struct TrackAudioProfile(float LinearGain, float GainDb, double IntroStartSec, double OutroEndSec);

        private sealed class PlaybackDeck : IDisposable
        {
            public string FilePath = string.Empty;
            public IPcmReader? Reader;
            public int SampleRate = 48000;
            public int Channels = 2;
            public double TotalDurationSec;
            public double CurrentPositionSec;
            public readonly StemAndVocalDspState StemVocalDsp = new();
            public float[] ReadBuf = new float[4096];

            public void Dispose()
            {
                try { Reader?.Dispose(); } catch { }
                Reader = null;
            }
        }

        private readonly MobileEqualizer _equalizer;
        private readonly MultiOutputDeviceService _multiOutput;
        private readonly BiquadEqBank _primaryEqBank = new();

        private readonly object _deckLock = new();
        private PlaybackDeck? _activeDeck;
        private PlaybackDeck? _fadingOutDeck;

        private Thread? _renderThread;
        private volatile bool _engineDisposed = false;
        private volatile bool _isPlaying = false;
        private volatile bool _crossfadeTriggeredForCurrentTrack = false;
        private volatile float _currentCrossfadeProgress = 1.0f;
        private volatile float _fadingOutStartVol = 1.0f;
        private long _crossfadeStartTimestamp = 0;
        private int _crossfadeActiveMs = 3000;
        private long _loadRequestGeneration = 0;

        private float _volume = 0.8f;
        private bool _crossfadeEnabled = false;
        private int _crossfadeDurationSeconds = 3;
        private bool _volumeNormalizationEnabled = false;
        private bool _harmonicAutomixEnabled = false;
        private bool _stemMorphCrossfadeEnabled = false;
        private bool _wasapiExclusiveEnabled = false;
        private bool _isKaraokeMode = false;
        private bool _instantDspKaraokeEnabled = false;
        private float _karaokeVocalAttenuation = 0.88f;

        private float _currentNormalizationLinear = 1.0f;
        private float _currentNormalizationGainDb = 0f;
        private double _currentTrackBpm = 0;
        private double _nextTrackBpm = 0;
        private double _currentTrackMusicalEndSec = 0;
        private string _currentLoadedFilePath = string.Empty;

        private readonly ConcurrentDictionary<string, TrackAudioProfile> _audioProfileCache = new(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource? _profileScanCts;
        private volatile float _smoothedNormMultiplier = 1.0f;
        private volatile int _currentRenderSampleRate = 48000;
        private volatile int _currentRenderChannels = 2;

        // 1024-pt post-DSP PCM ring buffer for real-time 36-band spectrum visualization
        private readonly float[] _fftRing = new float[2048];
        private int _fftRingWritePos = 0;
        private readonly object _fftRingLock = new();
        private static readonly int[] FftBitRev1024 = BuildBitRev(1024);
        private static readonly float[] FftHann1024 = BuildHann(1024);
        private static readonly float[] FftCos1024 = BuildTrigCos(1024);
        private static readonly float[] FftSin1024 = BuildTrigSin(1024);

#if ANDROID
        private AudioTrack? _audioTrack;
        private bool _audioTrackUsesFloat = true;
        private int _audioTrackSampleRate = 0;
        private int _audioTrackChannels = 0;
        private bool _audioTrackLowLatency = false;
        private readonly object _trackRecreateLock = new();
        private AudioManager? _audioManager;
        private KakiAudioFocusListener? _focusListener;
        private AudioFocusRequestClass? _focusRequest;
        private PowerManager.WakeLock? _wakeLock;
        private bool _pausedByFocusLoss = false;
        private readonly AutoResetEvent _renderSignal = new(false);
#endif

        public bool IsPlaying => _isPlaying;

        public TimeSpan CurrentPosition
        {
            get
            {
                lock (_deckLock)
                {
                    return _activeDeck != null
                        ? TimeSpan.FromSeconds(Math.Clamp(_activeDeck.CurrentPositionSec, 0.0, Math.Max(0.0, _activeDeck.TotalDurationSec)))
                        : TimeSpan.Zero;
                }
            }
        }

        public TimeSpan TotalDuration
        {
            get
            {
                lock (_deckLock)
                {
                    return _activeDeck != null
                        ? TimeSpan.FromSeconds(Math.Max(0.0, _activeDeck.TotalDurationSec))
                        : TimeSpan.Zero;
                }
            }
        }

        public float Volume => _volume;
        public EqualizerBase Equalizer => _equalizer;
        public float CurrentNormalizationGainDb => _currentNormalizationGainDb;

        public bool CrossfadeEnabled
        {
            get => _crossfadeEnabled;
            set => _crossfadeEnabled = value;
        }

        public int CrossfadeDurationSeconds
        {
            get => _crossfadeDurationSeconds;
            set => _crossfadeDurationSeconds = Math.Clamp(value, 1, 10);
        }

        public bool VolumeNormalizationEnabled
        {
            get => _volumeNormalizationEnabled;
            set
            {
                if (_volumeNormalizationEnabled != value)
                {
                    _volumeNormalizationEnabled = value;
                    if (!value)
                    {
                        _currentNormalizationLinear = 1.0f;
                        _currentNormalizationGainDb = 0f;
                        _multiOutput.SetNormalizationMultiplier(1.0f);
                    }
                    else if (!string.IsNullOrEmpty(_currentLoadedFilePath))
                    {
                        ApplyOrMeasureAudioProfileAsync(_currentLoadedFilePath);
                    }
                }
            }
        }

        public bool HarmonicAutomixEnabled
        {
            get => _harmonicAutomixEnabled;
            set => _harmonicAutomixEnabled = value;
        }

        public bool StemMorphCrossfadeEnabled
        {
            get => _stemMorphCrossfadeEnabled;
            set => _stemMorphCrossfadeEnabled = value;
        }

        public bool WasapiExclusiveEnabled
        {
            get => _wasapiExclusiveEnabled;
            set
            {
                if (_wasapiExclusiveEnabled != value)
                {
                    _wasapiExclusiveEnabled = value;
#if ANDROID
                    lock (_trackRecreateLock)
                    {
                        _audioTrackSampleRate = 0; // Force AudioTrack recreation in LowLatency / Normal mode
                    }
#endif
                }
            }
        }

        public bool IsKaraokeMode
        {
            get => _isKaraokeMode;
            set
            {
                if (_isKaraokeMode != value)
                {
                    _isKaraokeMode = value;
                    KaraokeModeChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public bool InstantDspKaraokeEnabled
        {
            get => _instantDspKaraokeEnabled;
            set => _instantDspKaraokeEnabled = value;
        }

        public float KaraokeVocalAttenuation
        {
            get => _karaokeVocalAttenuation;
            set => _karaokeVocalAttenuation = Math.Clamp(value, 0f, 1f);
        }

        public event EventHandler? PlaybackPositionChanged;
        public event EventHandler? PlaybackStateChanged;
        public event EventHandler? KaraokeModeChanged;
        public event EventHandler? TrackEnded;
        public event EventHandler? TrackCrossfadeTriggered;

        public MobileAudioEngine(MobileEqualizer equalizer, MultiOutputDeviceService multiOutput)
        {
            _equalizer = equalizer ?? throw new ArgumentNullException(nameof(equalizer));
            _multiOutput = multiOutput ?? throw new ArgumentNullException(nameof(multiOutput));
            _equalizer.AttachPrimaryBank(_primaryEqBank);

#if ANDROID
            try
            {
                var ctx = Android.App.Application.Context;
                _audioManager = ctx.GetSystemService(Context.AudioService) as AudioManager;
                var pm = ctx.GetSystemService(Context.PowerService) as PowerManager;
                _wakeLock = pm?.NewWakeLock(WakeLockFlags.Partial, "KakiEQ::AudioPlayback");
                if (_wakeLock != null) _wakeLock.SetReferenceCounted(false);
            }
            catch { }
#endif

            StartRenderThread();
        }

        public void SetTrackBpmContext(double currentTrackBpm, double nextTrackBpm = 0)
        {
            _currentTrackBpm = currentTrackBpm;
            _nextTrackBpm = nextTrackBpm;
        }

        public void PrewarmTrackAudioProfile(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath) || _audioProfileCache.ContainsKey(filePath)) return;
            _ = Task.Run(() =>
            {
                try
                {
                    if (!_audioProfileCache.ContainsKey(filePath))
                    {
                        var prof = AnalyzeTrackAudioProfile(filePath, CancellationToken.None);
                        _audioProfileCache[filePath] = prof;
                    }
                }
                catch { }
            });
        }

        public Task LoadFileAsync(string filePath) => LoadFileAsync(filePath, isCrossfade: false);

        public async Task LoadFileAsync(string filePath, bool isCrossfade)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

            long reqGen = Interlocked.Increment(ref _loadRequestGeneration);
            HarmonicAnalysisHelper.SetBackgroundAnalysisPaused(true);

            try
            {
                // Decode/open PCM reader asynchronously off UI thread so clicks never stutter
                var newDeck = await Task.Run(() =>
                {
                    if (reqGen != Volatile.Read(ref _loadRequestGeneration)) return null;
                    var reader = AudioPcmDecoder.OpenReader(filePath);
                    if (reader == null) return null;

                    if (reqGen != Volatile.Read(ref _loadRequestGeneration))
                    {
                        reader.Dispose();
                        return null;
                    }

                    var deck = new PlaybackDeck
                    {
                        FilePath = filePath,
                        Reader = reader,
                        SampleRate = Math.Max(8000, reader.SampleRate),
                        Channels = Math.Clamp(reader.Channels, 1, 2),
                        TotalDurationSec = reader.TotalDurationSeconds,
                        CurrentPositionSec = 0
                    };
                    deck.StemVocalDsp.Configure(deck.SampleRate, deck.Channels);

                    // Pre-skip dead silence intro when Harmónico Automix or Normalization already cached intro offset
                    if (_audioProfileCache.TryGetValue(filePath, out var cachedProf) &&
                        cachedProf.IntroStartSec > 0.12 &&
                        cachedProf.IntroStartSec < deck.TotalDurationSec * 0.25)
                    {
                        reader.Seek(cachedProf.IntroStartSec);
                        deck.CurrentPositionSec = cachedProf.IntroStartSec;
                    }

                    return deck;
                });

                if (newDeck == null || reqGen != Volatile.Read(ref _loadRequestGeneration))
                {
                    newDeck?.Dispose();
                    return;
                }

                lock (_deckLock)
                {
                    if (isCrossfade && _activeDeck != null && (_crossfadeEnabled || _harmonicAutomixEnabled))
                    {
                        _fadingOutDeck?.Dispose();
                        _fadingOutDeck = _activeDeck;
                        _fadingOutStartVol = Math.Max(0.05f, _multiOutput.GetPrimaryDeviceEffectiveVolume());
                        _activeDeck = newDeck;
                        double crossSec = GetEffectiveCrossfadeDurationSeconds(newDeck.TotalDurationSec);
                        _crossfadeActiveMs = Math.Clamp((int)Math.Round(crossSec * 1000.0), 800, 12000);
                        _crossfadeStartTimestamp = Stopwatch.GetTimestamp();
                        _currentCrossfadeProgress = 0.0f;
                    }
                    else
                    {
                        _fadingOutDeck?.Dispose();
                        _fadingOutDeck = null;
                        _activeDeck?.Dispose();
                        _activeDeck = newDeck;
                        _currentCrossfadeProgress = 1.0f;
                    }

                    _crossfadeTriggeredForCurrentTrack = false;
                    _currentLoadedFilePath = filePath;
                    _currentTrackMusicalEndSec = newDeck.TotalDurationSec;
                    _currentRenderSampleRate = newDeck.SampleRate;
                    _currentRenderChannels = newDeck.Channels;
                }

                _primaryEqBank.Configure(newDeck.SampleRate, newDeck.Channels);
                _equalizer.AttachPrimaryBank(_primaryEqBank);
                _multiOutput.SetStreamFormat(newDeck.SampleRate, newDeck.Channels);

                ApplyOrMeasureAudioProfileAsync(filePath);
                PlaybackPositionChanged?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(320);
                    if (reqGen == Volatile.Read(ref _loadRequestGeneration))
                    {
                        HarmonicAnalysisHelper.SetBackgroundAnalysisPaused(false);
                    }
                });
            }
        }

        public async Task<bool> SwitchStreamPreservingPositionAsync(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return false;

            double currentSec = CurrentPosition.TotalSeconds;
            bool wasPlaying = _isPlaying;

            var swappedDeck = await Task.Run(() =>
            {
                var reader = AudioPcmDecoder.OpenReader(filePath);
                if (reader == null) return null;

                var deck = new PlaybackDeck
                {
                    FilePath = filePath,
                    Reader = reader,
                    SampleRate = Math.Max(8000, reader.SampleRate),
                    Channels = Math.Clamp(reader.Channels, 1, 2),
                    TotalDurationSec = reader.TotalDurationSeconds
                };
                deck.StemVocalDsp.Configure(deck.SampleRate, deck.Channels);

                if (currentSec > 0.05 && currentSec < deck.TotalDurationSec)
                {
                    reader.Seek(currentSec);
                    deck.CurrentPositionSec = currentSec;
                }
                return deck;
            });

            if (swappedDeck == null) return false;

            lock (_deckLock)
            {
                _fadingOutDeck?.Dispose();
                _fadingOutDeck = _activeDeck;
                _fadingOutStartVol = Math.Max(0.05f, _multiOutput.GetPrimaryDeviceEffectiveVolume());
                _activeDeck = swappedDeck;
                // Ultrashort 35ms crossfade prevents any audible click when switching .kinst karaoke track live
                _crossfadeActiveMs = 35;
                _crossfadeStartTimestamp = Stopwatch.GetTimestamp();
                _currentCrossfadeProgress = 0f;
                _currentLoadedFilePath = filePath;
                _currentRenderSampleRate = swappedDeck.SampleRate;
                _currentRenderChannels = swappedDeck.Channels;
            }

            _primaryEqBank.Configure(swappedDeck.SampleRate, swappedDeck.Channels);
            _equalizer.AttachPrimaryBank(_primaryEqBank);
            _multiOutput.SetStreamFormat(swappedDeck.SampleRate, swappedDeck.Channels);

            if (wasPlaying)
            {
                _isPlaying = true;
#if ANDROID
                _renderSignal.Set();
#endif
            }
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public async Task<bool> SwitchStreamFromMemoryAsync(byte[] audioData)
        {
            if (audioData == null || audioData.Length == 0) return false;
            try
            {
                string tmpFile = Path.Combine(FileSystem.CacheDirectory, $"kaki_mem_{Guid.NewGuid():N}.wav");
                await File.WriteAllBytesAsync(tmpFile, audioData);
                return await SwitchStreamPreservingPositionAsync(tmpFile);
            }
            catch
            {
                return false;
            }
        }

        public Task PlayAsync()
        {
            bool started = false;
            lock (_deckLock)
            {
                if (_activeDeck != null && _activeDeck.Reader != null)
                {
#if ANDROID
                    RequestAndroidAudioFocus();
                    try { _wakeLock?.Acquire(); } catch { }
                    try { _audioTrack?.Play(); } catch { }
#endif
                    _isPlaying = true;
                    _multiOutput.NotifyPlaybackState(true);
                    started = true;
                }
            }
#if ANDROID
            if (started) _renderSignal.Set();
#endif
            if (started) PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task PauseAsync()
        {
            _isPlaying = false;
            _multiOutput.NotifyPlaybackState(false);
#if ANDROID
            _pausedByFocusLoss = false;
            try { _audioTrack?.Pause(); } catch { }
            try { if (_wakeLock?.IsHeld == true) _wakeLock.Release(); } catch { }
#endif
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            _isPlaying = false;
            _multiOutput.NotifyPlaybackState(false);
            _multiOutput.FlushSecondaryBuffers();
            lock (_deckLock)
            {
                _fadingOutDeck?.Dispose();
                _fadingOutDeck = null;
                if (_activeDeck?.Reader != null)
                {
                    _activeDeck.Reader.Seek(0);
                    _activeDeck.CurrentPositionSec = 0;
                    _activeDeck.StemVocalDsp.Reset();
                }
                _crossfadeTriggeredForCurrentTrack = false;
            }
            _primaryEqBank.ResetStates();
#if ANDROID
            _pausedByFocusLoss = false;
            try { _audioTrack?.Pause(); _audioTrack?.Flush(); } catch { }
            AbandonAndroidAudioFocus();
            try { if (_wakeLock?.IsHeld == true) _wakeLock.Release(); } catch { }
#endif
            PlaybackPositionChanged?.Invoke(this, EventArgs.Empty);
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public void SetPosition(TimeSpan position)
        {
            lock (_deckLock)
            {
                if (_activeDeck?.Reader == null) return;

                if (_fadingOutDeck != null)
                {
                    _fadingOutDeck.Dispose();
                    _fadingOutDeck = null;
                    _currentCrossfadeProgress = 1.0f;
                }

                double targetSec = Math.Clamp(position.TotalSeconds, 0.0, Math.Max(0.0, _activeDeck.TotalDurationSec - 0.05));
                _activeDeck.Reader.Seek(targetSec);
                _activeDeck.CurrentPositionSec = targetSec;
                _activeDeck.StemVocalDsp.Reset();
                _crossfadeTriggeredForCurrentTrack = (_activeDeck.TotalDurationSec - targetSec) < 0.8;
            }

            _multiOutput.FlushSecondaryBuffers();
#if ANDROID
            try { _audioTrack?.Flush(); } catch { }
#endif
            PlaybackPositionChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetVolume(float volume)
        {
            _volume = Math.Clamp(volume, 0f, 1f);
            _multiOutput.MasterVolume = _volume;
        }

        public void CheckCrossfadeProgress()
        {
            if (!_isPlaying) return;
            PlaybackDeck? deck;
            lock (_deckLock) deck = _activeDeck;
            if (deck == null || _crossfadeTriggeredForCurrentTrack) return;

            if (_crossfadeEnabled || _harmonicAutomixEnabled)
            {
                double totalSec = deck.TotalDurationSec;
                double effectiveEndSec = (_currentTrackMusicalEndSec > 5.0 && _currentTrackMusicalEndSec < totalSec)
                    ? _currentTrackMusicalEndSec
                    : totalSec;
                double crossSec = GetEffectiveCrossfadeDurationSeconds(effectiveEndSec);

                if (crossSec >= 1.0 && effectiveEndSec > crossSec + 1.0)
                {
                    double triggerSec = Math.Max(0.5, effectiveEndSec - crossSec - 0.15);
                    if (deck.CurrentPositionSec >= triggerSec && totalSec - deck.CurrentPositionSec > 0.4)
                    {
                        _crossfadeTriggeredForCurrentTrack = true;
                        TrackCrossfadeTriggered?.Invoke(this, EventArgs.Empty);
                    }
                }
            }
        }

        private double GetEffectiveCrossfadeDurationSeconds(double trackDurationSec)
        {
            double baseSec = _crossfadeEnabled ? Math.Clamp(_crossfadeDurationSeconds, 1, 10) : 0.0;
            if (_harmonicAutomixEnabled)
            {
                if (_currentTrackBpm > 40 && _currentTrackBpm < 240)
                {
                    double beatSec = 60.0 / _currentTrackBpm;
                    double idealPhraseSec = Math.Clamp(16.0 * beatSec, 4.5, 10.0);
                    baseSec = baseSec > 0 ? Math.Max(baseSec, idealPhraseSec) : idealPhraseSec;
                }
                else
                {
                    baseSec = baseSec > 0 ? Math.Max(baseSec, 6.0) : 6.0;
                }
            }

            if (trackDurationSec > 2.0)
            {
                baseSec = Math.Min(baseSec, Math.Max(1.0, trackDurationSec * 0.25));
            }
            return baseSec;
        }

        public bool GetSpectrumBands(float[] bandsOut)
        {
            if (bandsOut == null || bandsOut.Length == 0) return false;
            if (!_isPlaying)
            {
                Array.Clear(bandsOut, 0, bandsOut.Length);
                return false;
            }

            float[] magnitudes = ComputeFftMagnitudes();
            double sampleRate = Math.Max(8000.0, _currentRenderSampleRate);
            const int fftSize = 1024;
            const int numBins = 512;
            double binHz = sampleRate / fftSize;

            int nBands = bandsOut.Length;
            const double minFreq = 28.0;
            const double maxFreq = 16500.0;
            double ratio = Math.Pow(maxFreq / minFreq, 1.0 / nBands);

            for (int i = 0; i < nBands; i++)
            {
                double fLo = minFreq * Math.Pow(ratio, i);
                double fHi = fLo * ratio;
                int bLo = Math.Clamp((int)Math.Floor(fLo / binHz), 1, numBins - 1);
                int bHi = Math.Clamp((int)Math.Floor(fHi / binHz), bLo, numBins - 1);

                float peak = 0f;
                for (int b = bLo; b <= bHi; b++)
                {
                    float m = magnitudes[b];
                    if (m > peak) peak = m;
                }

                float tilt = 0.65f + 1.8f * MathF.Pow((i + 1f) / nBands, 0.55f);
                double db = 20.0 * Math.Log10(Math.Max(1e-6, peak * tilt));
                bandsOut[i] = (float)Math.Clamp((db + 62.0) / 56.0, 0.0, 1.0);
            }

            return true;
        }

        private float[] ComputeFftMagnitudes()
        {
            const int n = 1024;
            float[] real = new float[n];
            float[] imag = new float[n];

            lock (_fftRingLock)
            {
                int writeIdx = _fftRingWritePos;
                for (int i = 0; i < n; i++)
                {
                    int srcIdx = (writeIdx - n + i + _fftRing.Length) & (_fftRing.Length - 1);
                    real[i] = _fftRing[srcIdx] * FftHann1024[i];
                }
            }

            for (int i = 0; i < n; i++)
            {
                int j = FftBitRev1024[i];
                if (i < j) (real[i], real[j]) = (real[j], real[i]);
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
                        float wRe = FftCos1024[tbl];
                        float wIm = FftSin1024[tbl];
                        tbl += step;

                        int even = i + k;
                        int odd = even + half;
                        float tRe = wRe * real[odd] - wIm * imag[odd];
                        float tIm = wRe * imag[odd] + wIm * real[odd];
                        real[odd] = real[even] - tRe;
                        imag[odd] = imag[even] - tIm;
                        real[even] += tRe;
                        imag[even] += tIm;
                    }
                }
            }

            float[] mags = new float[512];
            for (int k = 0; k < 512; k++)
            {
                mags[k] = MathF.Sqrt(real[k] * real[k] + imag[k] * imag[k]) / 512f;
            }
            return mags;
        }

        private void StartRenderThread()
        {
            _renderThread = new Thread(AudioRenderLoop)
            {
                IsBackground = true,
                Priority = System.Threading.ThreadPriority.AboveNormal,
                Name = "KakiEQ_Android_PCM_DSP"
            };
            _renderThread.Start();
        }

        private void AudioRenderLoop()
        {
            const int chunkFrames = 1024;
            float[] mainBuf = new float[chunkFrames * 2];
            float[] fadeBuf = new float[chunkFrames * 2];
            float[] drySecondaryBuf = new float[chunkFrames * 2];
            short[] pcm16Fallback = new short[chunkFrames * 2];

            while (!_engineDisposed)
            {
#if ANDROID
                if (!_isPlaying)
                {
                    _renderSignal.WaitOne(60);
                    continue;
                }
#else
                if (!_isPlaying)
                {
                    Thread.Sleep(50);
                    continue;
                }
#endif

                int sr = 48000;
                int ch = 2;
                int framesRead = 0;
                bool activeEnded = false;
                bool didCrossfadeMix = false;

                lock (_deckLock)
                {
                    var deck = _activeDeck;
                    if (deck?.Reader == null || !_isPlaying)
                    {
                        continue;
                    }

                    sr = deck.SampleRate;
                    ch = deck.Channels;
                    int needed = chunkFrames * ch;
                    if (mainBuf.Length < needed) mainBuf = new float[needed];
                    if (fadeBuf.Length < needed) fadeBuf = new float[needed];
                    if (drySecondaryBuf.Length < needed) drySecondaryBuf = new float[needed];
                    if (pcm16Fallback.Length < needed) pcm16Fallback = new short[needed];

                    framesRead = deck.Reader.ReadInterleavedFloats(mainBuf, chunkFrames);
                    if (framesRead <= 0)
                    {
                        activeEnded = true;
                    }
                    else
                    {
                        deck.CurrentPositionSec = Math.Min(deck.TotalDurationSec, deck.CurrentPositionSec + (double)framesRead / sr);

                        // Handle Dual-Deck Crossfade / Stem-Morph Mixing
                        if (_fadingOutDeck?.Reader != null)
                        {
                            double elapsedMs = (Stopwatch.GetTimestamp() - _crossfadeStartTimestamp) * 1000.0 / Stopwatch.Frequency;
                            float progress = (float)Math.Clamp(elapsedMs / Math.Max(20.0, _crossfadeActiveMs), 0.0, 1.0);
                            _currentCrossfadeProgress = progress;

                            int fadeFrames = _fadingOutDeck.Reader.ReadInterleavedFloats(fadeBuf, framesRead);
                            if (fadeFrames <= 0 || progress >= 1.0f)
                            {
                                _fadingOutDeck.Dispose();
                                _fadingOutDeck = null;
                                _currentCrossfadeProgress = 1.0f;
                            }
                            else
                            {
                                int fadeSamples = fadeFrames * _fadingOutDeck.Channels;
                                int mixSamples = framesRead * ch;
                                float inGain = MathF.Sin(progress * (MathF.PI * 0.5f));
                                float outGain = MathF.Cos(progress * (MathF.PI * 0.5f));

                                if (_stemMorphCrossfadeEnabled && _crossfadeActiveMs > 200)
                                {
                                    deck.StemVocalDsp.ApplyStemMorph(
                                        mainBuf,
                                        mixSamples,
                                        (0.86f + 0.14f * progress) * (1.0f + 0.24f * MathF.Sin(progress * MathF.PI)),
                                        0.44f + 0.56f * MathF.Pow(progress, 0.85f),
                                        0.94f + 0.06f * progress + 0.08f * MathF.Sin(progress * MathF.PI),
                                        0.95f + 0.05f * progress + 0.06f * MathF.Sin(progress * MathF.PI));

                                    _fadingOutDeck.StemVocalDsp.ApplyStemMorph(
                                        fadeBuf,
                                        fadeSamples,
                                        1.0f - 0.65f * progress,
                                        1.0f + 0.16f * MathF.Sin(MathF.Min(progress / 0.78f, 1f) * MathF.PI) - 0.10f * progress,
                                        1.0f - 0.25f * progress,
                                        1.0f - 0.20f * progress);
                                }

                                // Resample/channel match simple if fading deck differs slightly
                                int minMix = Math.Min(mixSamples, fadeSamples);
                                for (int s = 0; s < minMix; s++)
                                {
                                    mainBuf[s] = mainBuf[s] * inGain + fadeBuf[s] * outGain;
                                }
                                didCrossfadeMix = true;
                            }
                        }

                        // Real-time DSP vocal suppression fallback when requested without AI .kinst track
                        if (_instantDspKaraokeEnabled && _isKaraokeMode)
                        {
                            deck.StemVocalDsp.ApplyInstantVocalSuppression(mainBuf, framesRead * ch, _karaokeVocalAttenuation);
                        }
                    }
                }

                if (activeEnded)
                {
                    _isPlaying = false;
                    _multiOutput.NotifyPlaybackState(false);
                    PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
                    TrackEnded?.Invoke(this, EventArgs.Empty);
                    continue;
                }

                // Check auto-crossfade trigger & smooth normalization slew
                CheckCrossfadeProgress();

                float targetNorm = _volumeNormalizationEnabled ? _currentNormalizationLinear : 1.0f;
                _smoothedNormMultiplier += (targetNorm - _smoothedNormMultiplier) * 0.14f;
                if (MathF.Abs(targetNorm - _smoothedNormMultiplier) < 0.002f)
                {
                    _smoothedNormMultiplier = targetNorm;
                }

                int totalSamples = framesRead * ch;
                if (_multiOutput.HasActiveSecondaryOutputs())
                {
                    Array.Copy(mainBuf, drySecondaryBuf, totalSamples);
                    _multiOutput.ProcessSecondaryOutputsBlock(drySecondaryBuf, framesRead, ch, sr);
                }

                // Primary 10-band 32-bit float EQ + Preamp
                _primaryEqBank.ProcessInterleavedInPlace(mainBuf, framesRead, ch);

                // Apply master * primary device volume * LUFS normalization + anti-clipping limiter
                float priVol = _multiOutput.GetPrimaryDeviceEffectiveVolume();
                if (!didCrossfadeMix && MathF.Abs(_smoothedNormMultiplier - targetNorm) > 0.002f)
                {
                    float baseNoNorm = _multiOutput.GetPrimaryDevice()?.Volume ?? 1.0f;
                    priVol = (_multiOutput.GetPrimaryDevice()?.IsMuted == true) ? 0f : baseNoNorm * _volume * _smoothedNormMultiplier;
                }

                for (int i = 0; i < totalSamples; i++)
                {
                    mainBuf[i] = BiquadEqBank.SoftLimit(mainBuf[i] * priVol);
                }

                // Feed 1024-pt post-DSP FFT spectrum ring buffer
                lock (_fftRingLock)
                {
                    int step = ch;
                    int mask = _fftRing.Length - 1;
                    for (int i = 0; i + (ch - 1) < totalSamples; i += step)
                    {
                        float mono = ch >= 2 ? 0.5f * (mainBuf[i] + mainBuf[i + 1]) : mainBuf[i];
                        _fftRing[_fftRingWritePos] = mono;
                        _fftRingWritePos = (_fftRingWritePos + 1) & mask;
                    }
                }

#if ANDROID
                var track = EnsureAndroidAudioTrack(sr, ch, _wasapiExclusiveEnabled);
                if (track != null)
                {
                    if (track.PlayState != PlayState.Playing)
                    {
                        track.Play();
                    }

                    if (_audioTrackUsesFloat)
                    {
                        track.Write(mainBuf, 0, totalSamples, WriteMode.Blocking);
                    }
                    else
                    {
                        for (int i = 0; i < totalSamples; i++)
                        {
                            pcm16Fallback[i] = (short)Math.Clamp(mainBuf[i] * 32767f, -32768f, 32767f);
                        }
                        track.Write(pcm16Fallback, 0, totalSamples);
                    }
                }
#else
                Thread.Sleep(20);
#endif
            }
        }

#if ANDROID
        private AudioTrack? EnsureAndroidAudioTrack(int sampleRate, int channels, bool lowLatency)
        {
            lock (_trackRecreateLock)
            {
                if (_audioTrack != null &&
                    _audioTrackSampleRate == sampleRate &&
                    _audioTrackChannels == channels &&
                    _audioTrackLowLatency == lowLatency)
                {
                    return _audioTrack;
                }

                DisposeAndroidAudioTrackLocked();

                ChannelOut mask = channels == 1 ? ChannelOut.Mono : ChannelOut.Stereo;
                Encoding enc = Encoding.PcmFloat;
                int minBuf = AudioTrack.GetMinBufferSize(sampleRate, mask, enc);
                if (minBuf <= 0)
                {
                    enc = Encoding.Pcm16bit;
                    minBuf = AudioTrack.GetMinBufferSize(sampleRate, mask, enc);
                    _audioTrackUsesFloat = false;
                }
                else
                {
                    _audioTrackUsesFloat = true;
                }

                int bytesPerSample = _audioTrackUsesFloat ? sizeof(float) : sizeof(short);
                int targetMs = lowLatency ? 42 : 95;
                int targetBytes = Math.Max(minBuf * 2, sampleRate * channels * bytesPerSample * targetMs / 1000);

                try
                {
                    var attrs = new AudioAttributes.Builder()!
                        .SetUsage(AudioUsageKind.Media)!
                        .SetContentType(AudioContentType.Music)!
                        .Build()!;

                    var fmt = new AudioFormat.Builder()!
                        .SetSampleRate(sampleRate)!
                        .SetChannelMask(mask)!
                        .SetEncoding(enc)!
                        .Build()!;

                    var builder = new AudioTrack.Builder()
                        .SetAudioAttributes(attrs)
                        .SetAudioFormat(fmt)
                        .SetBufferSizeInBytes(targetBytes)
                        .SetTransferMode(AudioTrackMode.Stream);

                    if (OperatingSystem.IsAndroidVersionAtLeast(26))
                    {
                        builder.SetPerformanceMode(lowLatency
                            ? AudioTrackPerformanceMode.LowLatency
                            : AudioTrackPerformanceMode.None);
                    }

                    _audioTrack = builder.Build()!;
                    _audioTrackSampleRate = sampleRate;
                    _audioTrackChannels = channels;
                    _audioTrackLowLatency = lowLatency;
                    _multiOutput.AttachPrimaryAudioTrack(_audioTrack);
                    return _audioTrack;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MobileAudioEngine] AudioTrack create failed ({enc}): {ex.Message}");
                    if (_audioTrackUsesFloat)
                    {
                        // Retry with universal PCM 16-bit
                        try
                        {
                            _audioTrackUsesFloat = false;
                            int fallbackMin = AudioTrack.GetMinBufferSize(sampleRate, mask, Encoding.Pcm16bit);
                            var attrs = new AudioAttributes.Builder()!
                                .SetUsage(AudioUsageKind.Media)!
                                .SetContentType(AudioContentType.Music)!
                                .Build()!;
                            var fmt = new AudioFormat.Builder()!
                                .SetSampleRate(sampleRate)!
                                .SetChannelMask(mask)!
                                .SetEncoding(Encoding.Pcm16bit)!
                                .Build()!;
                            _audioTrack = new AudioTrack.Builder()
                                .SetAudioAttributes(attrs)
                                .SetAudioFormat(fmt)
                                .SetBufferSizeInBytes(Math.Max(fallbackMin * 2, 8192))
                                .SetTransferMode(AudioTrackMode.Stream)
                                .Build()!;
                            _audioTrackSampleRate = sampleRate;
                            _audioTrackChannels = channels;
                            _audioTrackLowLatency = lowLatency;
                            _multiOutput.AttachPrimaryAudioTrack(_audioTrack);
                            return _audioTrack;
                        }
                        catch { }
                    }
                    return null;
                }
            }
        }

        private void DisposeAndroidAudioTrackLocked()
        {
            if (_audioTrack != null)
            {
                _multiOutput.AttachPrimaryAudioTrack(null);
                try { _audioTrack.Pause(); _audioTrack.Flush(); _audioTrack.Stop(); } catch { }
                try { _audioTrack.Release(); _audioTrack.Dispose(); } catch { }
                _audioTrack = null;
            }
        }

        private void RequestAndroidAudioFocus()
        {
            if (_audioManager == null) return;
            try
            {
                _focusListener ??= new KakiAudioFocusListener(this);
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    var attrs = new AudioAttributes.Builder()!
                        .SetUsage(AudioUsageKind.Media)!
                        .SetContentType(AudioContentType.Music)!
                        .Build()!;
                    _focusRequest ??= new AudioFocusRequestClass.Builder(AudioFocus.Gain)
                        .SetAudioAttributes(attrs)
                        .SetAcceptsDelayedFocusGain(true)
                        .SetOnAudioFocusChangeListener(_focusListener)
                        .Build();
                    if (_focusRequest != null) _audioManager.RequestAudioFocus(_focusRequest);
                }
                else
                {
#pragma warning disable CS0618
                    _audioManager.RequestAudioFocus(_focusListener, global::Android.Media.Stream.Music, AudioFocus.Gain);
#pragma warning restore CS0618
                }
            }
            catch { }
        }

        private void AbandonAndroidAudioFocus()
        {
            if (_audioManager == null) return;
            try
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    if (_focusRequest != null) _audioManager.AbandonAudioFocusRequest(_focusRequest);
                }
                else if (_focusListener != null)
                {
#pragma warning disable CS0618
                    _audioManager.AbandonAudioFocus(_focusListener);
#pragma warning restore CS0618
                }
            }
            catch { }
        }

        private sealed class KakiAudioFocusListener : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
        {
            private readonly MobileAudioEngine _engine;
            public KakiAudioFocusListener(MobileAudioEngine engine) => _engine = engine;

            public void OnAudioFocusChange(AudioFocus focusChange)
            {
                switch (focusChange)
                {
                    case AudioFocus.Loss:
                        _engine._pausedByFocusLoss = false;
                        _ = _engine.PauseAsync();
                        break;
                    case AudioFocus.LossTransient:
                        if (_engine._isPlaying)
                        {
                            _engine._pausedByFocusLoss = true;
                            _ = _engine.PauseAsync();
                        }
                        break;
                    case AudioFocus.LossTransientCanDuck:
                        _engine._multiOutput.MasterVolume = _engine._volume * 0.35f;
                        break;
                    case AudioFocus.Gain:
                        _engine._multiOutput.MasterVolume = _engine._volume;
                        if (_engine._pausedByFocusLoss)
                        {
                            _engine._pausedByFocusLoss = false;
                            _ = _engine.PlayAsync();
                        }
                        break;
                }
            }
        }
#endif

        private void ApplyOrMeasureAudioProfileAsync(string filePath)
        {
            try
            {
                _profileScanCts?.Cancel();
                _profileScanCts?.Dispose();
            }
            catch { }

            if (_audioProfileCache.TryGetValue(filePath, out var cached))
            {
                _currentTrackMusicalEndSec = cached.OutroEndSec > 0 ? cached.OutroEndSec : TotalDuration.TotalSeconds;
                if (_volumeNormalizationEnabled)
                {
                    _currentNormalizationLinear = cached.LinearGain;
                    _currentNormalizationGainDb = cached.GainDb;
                    _multiOutput.SetNormalizationMultiplier(_currentNormalizationLinear);
                }
                else
                {
                    _currentNormalizationLinear = 1.0f;
                    _currentNormalizationGainDb = 0f;
                    _multiOutput.SetNormalizationMultiplier(1.0f);
                }
                return;
            }

            if (_volumeNormalizationEnabled)
            {
                _currentNormalizationLinear = 1.0f;
                _currentNormalizationGainDb = 0f;
                _multiOutput.SetNormalizationMultiplier(1.0f);
            }

            _profileScanCts = new CancellationTokenSource();
            var ct = _profileScanCts.Token;

            _ = Task.Run(() =>
            {
                var prof = AnalyzeTrackAudioProfile(filePath, ct);
                if (ct.IsCancellationRequested) return;

                _audioProfileCache[filePath] = prof;
                if (!string.Equals(_currentLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase)) return;

                _currentTrackMusicalEndSec = prof.OutroEndSec > 0 ? prof.OutroEndSec : TotalDuration.TotalSeconds;
                if (_volumeNormalizationEnabled)
                {
                    _currentNormalizationLinear = prof.LinearGain;
                    _currentNormalizationGainDb = prof.GainDb;
                    _multiOutput.SetNormalizationMultiplier(_currentNormalizationLinear);
                }
            }, ct);
        }

        private TrackAudioProfile AnalyzeTrackAudioProfile(string filePath, CancellationToken ct)
        {
            float linearGain = 1.0f;
            float gainDb = 0f;
            double introStartSec = 0.0;
            double outroEndSec = 0.0;

            try
            {
                double rgGain = double.NaN;
                try
                {
                    using var tfile = TagLib.File.Create(filePath);
                    if (!double.IsNaN(tfile.Tag.ReplayGainTrackGain))
                        rgGain = tfile.Tag.ReplayGainTrackGain;
                    else if (!double.IsNaN(tfile.Tag.ReplayGainAlbumGain))
                        rgGain = tfile.Tag.ReplayGainAlbumGain;
                }
                catch { }

                using var dec = AudioPcmDecoder.OpenReader(filePath);
                if (dec == null) return new TrackAudioProfile(1.0f, 0f, 0, 0);

                int sr = Math.Max(8000, dec.SampleRate);
                int ch = Math.Clamp(dec.Channels, 1, 2);
                double totalSec = dec.TotalDurationSeconds;
                outroEndSec = totalSec;

                if (totalSec <= 0.5 || ct.IsCancellationRequested)
                {
                    return new TrackAudioProfile(1.0f, 0f, 0, totalSec);
                }

                float maxPeak = 0.001f;
                int blockFrames50ms = Math.Max(256, sr / 20);
                float[] buf50 = new float[blockFrames50ms * ch];

                // 1. Silence intro trim detection (first 12s)
                if (totalSec > 12.0)
                {
                    double maxScan = Math.Min(12.0, totalSec * 0.25);
                    double curSec = 0.0;
                    while (curSec < maxScan && !ct.IsCancellationRequested)
                    {
                        int frames = dec.ReadInterleavedFloats(buf50, blockFrames50ms);
                        if (frames <= 0) break;
                        int samples = frames * ch;
                        double sumSq = 0;
                        for (int i = 0; i < samples; i++)
                        {
                            float s = buf50[i];
                            float abs = MathF.Abs(s);
                            if (abs > maxPeak) maxPeak = abs;
                            sumSq += s * s;
                        }
                        if (Math.Sqrt(sumSq / samples) >= 0.0012) // > -58 dBFS
                        {
                            introStartSec = Math.Max(0.0, curSec - 0.06);
                            break;
                        }
                        curSec += (double)frames / sr;
                    }
                }

                // 2. Silence outro trim detection (last 14s)
                if (totalSec > 18.0 && !ct.IsCancellationRequested)
                {
                    double scanTailStart = Math.Max(0.0, totalSec - 14.0);
                    if (dec.Seek(scanTailStart))
                    {
                        double curSec = scanTailStart;
                        double lastActiveSec = totalSec;
                        bool sawSignal = false;
                        int maxTailBlocks = 280;
                        while (maxTailBlocks-- > 0 && !ct.IsCancellationRequested)
                        {
                            int frames = dec.ReadInterleavedFloats(buf50, blockFrames50ms);
                            if (frames <= 0) break;
                            int samples = frames * ch;
                            double sumSq = 0;
                            for (int i = 0; i < samples; i++)
                            {
                                float s = buf50[i];
                                float abs = MathF.Abs(s);
                                if (abs > maxPeak) maxPeak = abs;
                                sumSq += s * s;
                            }
                            curSec += (double)frames / sr;
                            if (Math.Sqrt(sumSq / samples) >= 0.0009)
                            {
                                lastActiveSec = curSec;
                                sawSignal = true;
                            }
                        }

                        if (sawSignal && !ct.IsCancellationRequested)
                        {
                            outroEndSec = Math.Min(totalSec, Math.Max(totalSec - 2.5, lastActiveSec + 0.20));
                        }
                    }
                }

                // 3. Perceptual K-weighted loudness (-14 LUFS target)
                bool hasValidRg = !double.IsNaN(rgGain) && Math.Abs(rgGain) > 0.01;
                if ((!hasValidRg || maxPeak <= 0.001f) && !ct.IsCancellationRequested)
                {
                    double[] anchors = totalSec > 8.0 ? new[] { 0.22, 0.50, 0.74 } : new[] { 0.0 };
                    double winSec = totalSec > 8.0 ? 1.8 : Math.Max(0.5, totalSec);
                    int subBlockFrames = Math.Max(256, sr / 10);
                    float[] subBuf = new float[subBlockFrames * ch];
                    float[] prevCh = new float[ch];

                    double gatedSum = 0.0;
                    int gatedCount = 0;
                    double allSum = 0.0;
                    int allCount = 0;

                    foreach (double a in anchors)
                    {
                        if (ct.IsCancellationRequested) break;
                        double startSec = totalSec > 8.0 ? Math.Clamp(totalSec * a - winSec * 0.5, 0.0, Math.Max(0.0, totalSec - 0.5)) : 0.0;
                        dec.Seek(startSec);
                        Array.Clear(prevCh, 0, prevCh.Length);

                        int remFrames = (int)(winSec * sr);
                        while (remFrames > 0 && !ct.IsCancellationRequested)
                        {
                            int want = Math.Min(subBlockFrames, remFrames);
                            int frames = dec.ReadInterleavedFloats(subBuf, want);
                            if (frames <= 0) break;
                            remFrames -= frames;
                            int samples = frames * ch;

                            double blockWeightedSq = 0.0;
                            for (int f = 0; f < frames; f++)
                            {
                                int baseIdx = f * ch;
                                for (int c = 0; c < ch; c++)
                                {
                                    float s = subBuf[baseIdx + c];
                                    float abs = MathF.Abs(s);
                                    if (abs > maxPeak) maxPeak = abs;

                                    float hp = s - 0.85f * prevCh[c];
                                    prevCh[c] = s;
                                    float weighted = 0.70f * s + 0.30f * hp;
                                    blockWeightedSq += weighted * weighted;
                                }
                            }

                            double meanSq = blockWeightedSq / samples;
                            allSum += meanSq;
                            allCount++;
                            if (Math.Sqrt(meanSq) >= 0.0056)
                            {
                                gatedSum += meanSq;
                                gatedCount++;
                            }
                        }
                    }

                    if (!hasValidRg)
                    {
                        double effMeanSq = gatedCount > 0 ? gatedSum / gatedCount : (allCount > 0 ? allSum / allCount : 0.0);
                        if (effMeanSq > 1e-8)
                        {
                            double measuredLufs = -0.691 + 10.0 * Math.Log10(effMeanSq);
                            rgGain = Math.Clamp(-14.0 - measuredLufs, -12.0, 9.0);
                        }
                        else
                        {
                            rgGain = 0.0;
                        }
                    }
                }

                double targetDb = Math.Clamp(double.IsNaN(rgGain) ? 0.0 : rgGain, -12.0, 9.0);
                double lin = Math.Pow(10.0, targetDb / 20.0);
                if (maxPeak > 0.02f && maxPeak * lin > 0.96)
                {
                    lin = 0.96 / maxPeak;
                    targetDb = 20.0 * Math.Log10(Math.Max(0.1, lin));
                }

                linearGain = (float)Math.Clamp(lin, 0.25, 2.8);
                gainDb = (float)Math.Round(targetDb, 1);
            }
            catch { }

            return new TrackAudioProfile(linearGain, gainDb, introStartSec, outroEndSec);
        }

        private static int[] BuildBitRev(int n)
        {
            int[] rev = new int[n];
            int bits = (int)Math.Log2(n);
            for (int i = 0; i < n; i++)
            {
                int r = 0, x = i;
                for (int b = 0; b < bits; b++) { r = (r << 1) | (x & 1); x >>= 1; }
                rev[i] = r;
            }
            return rev;
        }

        private static float[] BuildHann(int n)
        {
            float[] w = new float[n];
            for (int i = 0; i < n; i++) w[i] = 0.5f * (1f - MathF.Cos((2f * MathF.PI * i) / (n - 1)));
            return w;
        }

        private static float[] BuildTrigCos(int n)
        {
            float[] c = new float[n / 2];
            for (int k = 0; k < c.Length; k++) c[k] = MathF.Cos(-2f * MathF.PI * k / n);
            return c;
        }

        private static float[] BuildTrigSin(int n)
        {
            float[] s = new float[n / 2];
            for (int k = 0; k < s.Length; k++) s[k] = MathF.Sin(-2f * MathF.PI * k / n);
            return s;
        }

        public void Dispose()
        {
            _engineDisposed = true;
            _isPlaying = false;
            try { _profileScanCts?.Cancel(); _profileScanCts?.Dispose(); } catch { }
#if ANDROID
            _renderSignal.Set();
#endif
            try { _renderThread?.Join(500); } catch { }
            lock (_deckLock)
            {
                _activeDeck?.Dispose();
                _activeDeck = null;
                _fadingOutDeck?.Dispose();
                _fadingOutDeck = null;
            }
#if ANDROID
            lock (_trackRecreateLock)
            {
                DisposeAndroidAudioTrackLocked();
            }
            AbandonAndroidAudioFocus();
            try { if (_wakeLock?.IsHeld == true) _wakeLock.Release(); _wakeLock?.Dispose(); } catch { }
            _renderSignal.Dispose();
#endif
            _equalizer.DetachPrimaryBank(_primaryEqBank);
        }
    }
}
