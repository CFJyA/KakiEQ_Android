using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Data;

#if ANDROID
using Android.Content;
using Android.Media;
using Android.OS;
#endif

namespace KakiEQ_Android.Services.Audio
{
    public class MultiOutputDeviceService : IDisposable
    {
        private readonly ObservableCollection<AudioOutputDevice> _devices = new();
        public ReadOnlyObservableCollection<AudioOutputDevice> Devices { get; }

        private readonly object _lock = new();
        private AudioOutputDevice? _primaryDevice;
        private AudioOutputDevice[] _activeSecondaryDevices = Array.Empty<AudioOutputDevice>();

        private float _masterVolume = 1.0f;
        private float _normalizationMultiplier = 1.0f;
        private bool _isPlaying = false;
        private int _currentSampleRate = 48000;
        private int _currentChannels = 2;

#if ANDROID
        private AudioManager? _audioManager;
        private KakiAudioDeviceCallback? _deviceCallback;
        private AudioTrack? _primaryTrack;
        private readonly Dictionary<int, AudioDeviceInfo> _androidDeviceInfoMap = new();
        private readonly ConcurrentDictionary<string, SecondarySinkWorker> _secondarySinks = new(StringComparer.OrdinalIgnoreCase);
#endif

        public event EventHandler? DevicesUpdated;

        public MobileEqualizer? Equalizer { get; set; }
        public DatabaseService? DatabaseService { get; set; }

        public bool HasDriverInstalled => true;

        public string DriverStatusSummary
        {
            get
            {
                int activeCount;
                lock (_lock) activeCount = _devices.Count(d => d.IsEnabled);
                if (activeCount <= 1)
                {
                    return "Motor HAL nativo de Android activo (32-bit Float DSP + SetPreferredDevice).";
                }
                return $"{activeCount} rutas seleccionadas: cada salida aplica su propio EQ DSP y compensación de latencia (sujeto a enrutamiento simultáneo del HAL Android del dispositivo).";
            }
        }

        public MultiOutputDeviceService(MobileEqualizer? equalizer = null, DatabaseService? databaseService = null)
        {
            Equalizer = equalizer;
            DatabaseService = databaseService;
            Devices = new ReadOnlyObservableCollection<AudioOutputDevice>(_devices);

#if ANDROID
            try
            {
                var ctx = Android.App.Application.Context;
                _audioManager = ctx.GetSystemService(Context.AudioService) as AudioManager;
                if (_audioManager != null)
                {
                    _deviceCallback = new KakiAudioDeviceCallback(this);
                    _audioManager.RegisterAudioDeviceCallback(_deviceCallback, new Handler(Looper.MainLooper!));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiOutput] AudioManager init warning: {ex.Message}");
            }
#endif

            RefreshDevices();
        }

        public float MasterVolume
        {
            get => _masterVolume;
            set
            {
                _masterVolume = Math.Clamp(value, 0f, 1f);
                UpdateAllDeviceVolumes();
            }
        }

        public float NormalizationMultiplier
        {
            get => _normalizationMultiplier;
            set => SetNormalizationMultiplier(value);
        }

        public void SetNormalizationMultiplier(float multiplier)
        {
            _normalizationMultiplier = Math.Clamp(multiplier, 0.2f, 2.8f);
        }

        public float GetPrimaryDeviceEffectiveVolume()
        {
            lock (_lock)
            {
                var primary = _primaryDevice ?? _devices.FirstOrDefault(d => d.IsPrimary) ?? _devices.FirstOrDefault(d => d.IsEnabled);
                if (primary == null)
                {
                    return Math.Clamp(_masterVolume * _normalizationMultiplier, 0f, 2.5f);
                }
                if (primary.IsMuted || !primary.IsEnabled) return 0f;
                return Math.Clamp(primary.Volume * _masterVolume * _normalizationMultiplier, 0f, 2.5f);
            }
        }

        public AudioOutputDevice? GetPrimaryDevice()
        {
            lock (_lock)
            {
                return _primaryDevice ?? _devices.FirstOrDefault(d => d.IsPrimary) ?? _devices.FirstOrDefault(d => d.IsEnabled);
            }
        }

        public void SetStreamFormat(int sampleRate, int channels)
        {
            _currentSampleRate = Math.Max(8000, sampleRate);
            _currentChannels = Math.Clamp(channels, 1, 2);
            lock (_lock)
            {
                foreach (var dev in _activeSecondaryDevices)
                {
                    dev.LocalDelayBuffer.Reset();
#if ANDROID
                    if (_secondarySinks.TryGetValue(dev.Id, out var sink))
                    {
                        sink.ConfigureFormat(_currentSampleRate, _currentChannels);
                    }
#endif
                }
            }
        }

        public void NotifyPlaybackState(bool isPlaying)
        {
            _isPlaying = isPlaying;
#if ANDROID
            foreach (var sink in _secondarySinks.Values)
            {
                sink.SetPlaying(isPlaying);
            }
#endif
        }

        public void FlushSecondaryBuffers()
        {
            lock (_lock)
            {
                foreach (var dev in _devices)
                {
                    dev.LocalDelayBuffer.Reset();
                }
            }
#if ANDROID
            foreach (var sink in _secondarySinks.Values)
            {
                sink.Flush();
            }
#endif
        }

        public Task RefreshDevicesAsync()
        {
            return Task.Run(async () =>
            {
                RefreshDevices();
                await LoadDeviceEqProfilesAsync();
            });
        }

        public async Task LoadDeviceEqProfilesAsync()
        {
            if (DatabaseService == null) return;
            try
            {
                var profiles = await DatabaseService.GetAllDeviceEqProfilesAsync();
                var map = profiles.ToDictionary(p => p.DeviceId, StringComparer.OrdinalIgnoreCase);

                lock (_lock)
                {
                    foreach (var dev in _devices)
                    {
                        if (map.TryGetValue(dev.Id, out var prof))
                        {
                            dev.EqProfileName = prof.ProfileName;
                            dev.EqIsEnabled = prof.IsEnabled;
                            dev.EqPreampGain = prof.PreampGain;
                            if (prof.Gains != null && prof.Gains.Length >= 10)
                            {
                                Array.Copy(prof.Gains, dev.EqGains, 10);
                            }
                            Equalizer?.ApplyAllDeviceBands(dev);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiOutput] Error loading device EQ profiles: {ex.Message}");
            }
        }

        public void RefreshDevices()
        {
            var newList = new List<AudioOutputDevice>();
            string? previousPrimaryId = null;

            lock (_lock)
            {
                var previousById = _devices.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
                previousPrimaryId = _primaryDevice?.Id;

#if ANDROID
                _androidDeviceInfoMap.Clear();
                AudioDeviceInfo[]? androidOutputs = null;
                try
                {
                    androidOutputs = _audioManager?.GetDevices(GetDevicesTargets.Outputs);
                }
                catch { }

                if (androidOutputs != null && androidOutputs.Length > 0)
                {
                    int idx = 0;
                    var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var info in androidOutputs)
                    {
                        if (info == null || !info.IsSink) continue;

                        var transport = ClassifyTransport((int)info.Type);
                        // Filtrar tipos de telefonía interna no musicales si hay altavoz/auriculares
                        if ((int)info.Type == 18 /* Telephony */) continue;

                        string rawName = info.ProductName?.ToString()?.Trim() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(rawName) || rawName.Equals(Build.Model, StringComparison.OrdinalIgnoreCase))
                        {
                            rawName = GetFriendlyTransportTitle(transport);
                        }
                        else if (transport == AudioOutputTransport.Speaker && !rawName.Contains("Altavoz", StringComparison.OrdinalIgnoreCase))
                        {
                            rawName = $"{rawName} (Altavoz)";
                        }

                        string stableId = BuildStableDeviceId(info, transport, rawName);
                        if (!seenIds.Add(stableId))
                        {
                            stableId = $"{stableId}_{info.Id}";
                            seenIds.Add(stableId);
                        }

                        _androidDeviceInfoMap[info.Id] = info;

                        int[] rates = info.GetSampleRates() ?? Array.Empty<int>();
                        int maxRate = rates.Length > 0 ? rates.Max() : 48000;
                        string rateSummary = rates.Length > 0
                            ? string.Join(" / ", rates.Distinct().OrderBy(r => r).TakeLast(3).Select(r => $"{r / 1000.0:0.#} kHz"))
                            : "48 kHz (Estándar Android)";

                        previousById.TryGetValue(stableId, out var existing);
                        var cachedProfile = existing == null ? DatabaseService?.GetCachedDeviceEqProfile(stableId) : null;

                        var dev = new AudioOutputDevice
                        {
                            DeviceIndex = idx++,
                            AndroidDeviceId = info.Id,
                            Id = stableId,
                            Name = rawName,
                            Driver = "Android Audio HAL",
                            DeviceTypeDescription = GetFriendlyTransportDescription(transport, maxRate),
                            Transport = transport,
                            MaxSampleRate = maxRate,
                            SampleRatesSummary = rateSummary,
                            IsDefault = transport == AudioOutputTransport.Speaker,
                            IsPrimary = existing?.IsPrimary ?? false,
                            IsEnabled = existing?.IsEnabled ?? false,
                            Volume = existing?.Volume ?? 1.0f,
                            IsMuted = existing?.IsMuted ?? false,
                            LatencyCompensationMs = existing?.LatencyCompensationMs ?? 0,
                            EqProfileName = existing?.EqProfileName ?? cachedProfile?.ProfileName ?? "Master (Global)",
                            EqIsEnabled = existing?.EqIsEnabled ?? cachedProfile?.IsEnabled ?? true,
                            EqPreampGain = existing?.EqPreampGain ?? cachedProfile?.PreampGain ?? 0f,
                            EqGains = existing?.EqGains != null
                                ? (float[])existing.EqGains.Clone()
                                : (cachedProfile?.Gains != null ? (float[])cachedProfile.Gains.Clone() : new float[10]),
                            EqIsCustom = existing?.EqIsCustom ?? (cachedProfile != null && cachedProfile.ProfileName != "Master (Global)")
                        };

                        newList.Add(dev);
                    }
                }
#endif
                if (newList.Count == 0)
                {
                    previousById.TryGetValue("ANDROID_DEFAULT_SPEAKER", out var prevSpeaker);
                    newList.Add(new AudioOutputDevice
                    {
                        DeviceIndex = 0,
                        AndroidDeviceId = 0,
                        Id = "ANDROID_DEFAULT_SPEAKER",
                        Name = "Altavoz del dispositivo",
                        Driver = "Android Audio HAL",
                        DeviceTypeDescription = "Salida predeterminada del sistema",
                        Transport = AudioOutputTransport.Speaker,
                        IsDefault = true,
                        IsPrimary = true,
                        IsEnabled = prevSpeaker?.IsEnabled ?? true,
                        Volume = prevSpeaker?.Volume ?? 1.0f,
                        IsMuted = prevSpeaker?.IsMuted ?? false
                    });
                }

                // Determinar dispositivo primario priorizando USB DAC -> Audífonos cable -> Bluetooth -> HDMI -> Altavoz
                AudioOutputDevice? chosenPrimary = null;
                if (!string.IsNullOrEmpty(previousPrimaryId))
                {
                    var prevPri = newList.FirstOrDefault(d => d.Id.Equals(previousPrimaryId, StringComparison.OrdinalIgnoreCase) && d.IsEnabled);
                    // Si se acaba de conectar USB/Wired/BT y antes era Altavoz, auto-cambiar ruta primaria como espera cualquier usuario móvil
                    var hotPlugPreferred = PickBestExternalOutput(newList);
                    if (prevPri != null && (prevPri.Transport != AudioOutputTransport.Speaker || hotPlugPreferred == null))
                    {
                        chosenPrimary = prevPri;
                    }
                    else
                    {
                        chosenPrimary = hotPlugPreferred ?? prevPri ?? PickPreferredOutput(newList);
                    }
                }
                else
                {
                    chosenPrimary = PickPreferredOutput(newList);
                }

                foreach (var d in newList)
                {
                    d.IsPrimary = ReferenceEquals(d, chosenPrimary);
                    if (d.IsPrimary) d.IsEnabled = true;
                    Equalizer?.RegisterDevice(d);
                }

                _devices.Clear();
                foreach (var d in newList)
                {
                    _devices.Add(d);
                }

                _primaryDevice = chosenPrimary;
                RebuildActiveSecondaryListLocked();
            }

            ApplyPreferredDeviceToPrimaryTrack();
            Equalizer?.ApplyAllDeviceBands(GetPrimaryDevice()!);
            DevicesUpdated?.Invoke(this, EventArgs.Empty);
        }

        private static AudioOutputDevice? PickBestExternalOutput(List<AudioOutputDevice> list)
        {
            return list.FirstOrDefault(d => d.Transport == AudioOutputTransport.UsbAudio)
                ?? list.FirstOrDefault(d => d.Transport == AudioOutputTransport.WiredHeadset)
                ?? list.FirstOrDefault(d => d.Transport == AudioOutputTransport.Bluetooth)
                ?? list.FirstOrDefault(d => d.Transport == AudioOutputTransport.HdmiOrLine);
        }

        private static AudioOutputDevice PickPreferredOutput(List<AudioOutputDevice> list)
        {
            return PickBestExternalOutput(list)
                ?? list.FirstOrDefault(d => d.Transport == AudioOutputTransport.Speaker)
                ?? list[0];
        }

#if ANDROID
        internal void AttachPrimaryAudioTrack(AudioTrack? track)
        {
            lock (_lock)
            {
                _primaryTrack = track;
            }
            ApplyPreferredDeviceToPrimaryTrack();
        }

        private void ApplyPreferredDeviceToPrimaryTrack()
        {
            try
            {
                AudioTrack? track;
                AudioOutputDevice? primary;
                AudioDeviceInfo? info = null;
                lock (_lock)
                {
                    track = _primaryTrack;
                    primary = _primaryDevice;
                    if (primary != null)
                    {
                        _androidDeviceInfoMap.TryGetValue(primary.AndroidDeviceId, out info);
                    }
                }

                if (track != null && info != null)
                {
                    track.SetPreferredDevice(info);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiOutput] SetPreferredDevice warning: {ex.Message}");
            }
        }
#else
        private void ApplyPreferredDeviceToPrimaryTrack() { }
#endif

        public void SetDeviceEnabled(AudioOutputDevice device, bool enabled)
        {
            if (device == null) return;
            lock (_lock)
            {
                device.IsEnabled = enabled;
                if (enabled && _primaryDevice == null)
                {
                    device.IsPrimary = true;
                    _primaryDevice = device;
                }
                else if (!enabled && device.IsPrimary)
                {
                    device.IsPrimary = false;
                    var nextPrimary = _devices.FirstOrDefault(d => d.IsEnabled && !ReferenceEquals(d, device))
                                      ?? PickPreferredOutput(_devices.ToList());
                    if (nextPrimary != null)
                    {
                        nextPrimary.IsEnabled = true;
                        nextPrimary.IsPrimary = true;
                        _primaryDevice = nextPrimary;
                    }
                }
                RebuildActiveSecondaryListLocked();
            }

            ApplyPreferredDeviceToPrimaryTrack();
            Equalizer?.ApplyAllDeviceBands(GetPrimaryDevice()!);
            DevicesUpdated?.Invoke(this, EventArgs.Empty);
        }

        public void SetPrimaryDevice(AudioOutputDevice device)
        {
            if (device == null) return;
            lock (_lock)
            {
                foreach (var d in _devices)
                {
                    d.IsPrimary = ReferenceEquals(d, device);
                }
                device.IsEnabled = true;
                _primaryDevice = device;
                RebuildActiveSecondaryListLocked();
            }

            ApplyPreferredDeviceToPrimaryTrack();
            if (GetPrimaryDevice() is AudioOutputDevice pri)
            {
                Equalizer?.ApplyAllDeviceBands(pri);
            }
            DevicesUpdated?.Invoke(this, EventArgs.Empty);
        }

        public void SetDeviceVolume(AudioOutputDevice device, float volume)
        {
            if (device == null) return;
            device.Volume = Math.Clamp(volume, 0f, 1f);
        }

        public void SetDeviceMuted(AudioOutputDevice device, bool muted)
        {
            if (device == null) return;
            device.IsMuted = muted;
        }

        public void SetDeviceLatency(AudioOutputDevice device, int latencyMs)
        {
            if (device == null) return;
            device.LatencyCompensationMs = Math.Clamp(latencyMs, 0, 300);
        }

        public void UpdateAllDeviceVolumes()
        {
            // Volumes are sampled live by MobileAudioEngine and SecondarySinkWorkers
        }

        public bool HasActiveSecondaryOutputs()
        {
            return Volatile.Read(ref _activeSecondaryDevices).Length > 0;
        }

        /// <summary>
        /// Alimenta salidas secundarias activas con audio seco pre-EQ-primario para aplicar su propio EQ y latencia.
        /// </summary>
        public void ProcessSecondaryOutputsBlock(float[] dryStereoInterleaved, int frames, int channels, int sampleRate)
        {
            var secondaries = Volatile.Read(ref _activeSecondaryDevices);
            if (secondaries.Length == 0 || frames <= 0) return;

#if ANDROID
            int sampleCount = frames * channels;
            for (int i = 0; i < secondaries.Length; i++)
            {
                var dev = secondaries[i];
                if (_secondarySinks.TryGetValue(dev.Id, out var sink))
                {
                    sink.EnqueueBlock(dryStereoInterleaved, sampleCount, frames, channels, sampleRate, _masterVolume * _normalizationMultiplier);
                }
            }
#endif
        }

        private void RebuildActiveSecondaryListLocked()
        {
            var secondaries = _devices.Where(d => d.IsEnabled && !d.IsPrimary).ToArray();
            _activeSecondaryDevices = secondaries;

#if ANDROID
            var activeIds = new HashSet<string>(secondaries.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);

            foreach (var key in _secondarySinks.Keys.ToList())
            {
                if (!activeIds.Contains(key))
                {
                    if (_secondarySinks.TryRemove(key, out var oldSink))
                    {
                        Equalizer?.DetachDeviceBank(key);
                        oldSink.Dispose();
                    }
                }
            }

            foreach (var dev in secondaries)
            {
                if (!_secondarySinks.ContainsKey(dev.Id))
                {
                    _androidDeviceInfoMap.TryGetValue(dev.AndroidDeviceId, out var info);
                    var sink = new SecondarySinkWorker(dev, info, _currentSampleRate, _currentChannels);
                    Equalizer?.AttachDeviceBank(dev, sink.EqBank);
                    sink.SetPlaying(_isPlaying);
                    _secondarySinks[dev.Id] = sink;
                }
            }
#endif
        }

        public void PlayTestTone(AudioOutputDevice device)
        {
            if (device == null) return;
#if ANDROID
            _ = Task.Run(async () =>
            {
                try
                {
                    AudioDeviceInfo? targetInfo = null;
                    lock (_lock)
                    {
                        _androidDeviceInfoMap.TryGetValue(device.AndroidDeviceId, out targetInfo);
                    }

                    const int sr = 48000;
                    const double durationSec = 0.65;
                    int totalFrames = (int)(sr * durationSec);
                    float[] pcm = new float[totalFrames * 2];

                    for (int f = 0; f < totalFrames; f++)
                    {
                        double t = (double)f / sr;
                        double env = Math.Sin(Math.PI * (f / (double)totalFrames));
                        // 528 Hz + 660 Hz cálido acorde de prueba
                        float sample = (float)(env * 0.22 * (Math.Sin(2 * Math.PI * 528.0 * t) + 0.45 * Math.Sin(2 * Math.PI * 660.0 * t)));
                        pcm[f * 2] = sample;
                        pcm[f * 2 + 1] = sample;
                    }

                    var attrs = new AudioAttributes.Builder()!
                        .SetUsage(AudioUsageKind.Media)!
                        .SetContentType(AudioContentType.Music)!
                        .Build()!;
                    var fmt = new AudioFormat.Builder()!
                        .SetSampleRate(sr)!
                        .SetChannelMask(ChannelOut.Stereo)!
                        .SetEncoding(Encoding.PcmFloat)!
                        .Build()!;
                    int minBuf = AudioTrack.GetMinBufferSize(sr, ChannelOut.Stereo, Encoding.PcmFloat);
                    using var testTrack = new AudioTrack.Builder()
                        .SetAudioAttributes(attrs)
                        .SetAudioFormat(fmt)
                        .SetBufferSizeInBytes(Math.Max(minBuf, totalFrames * 2 * sizeof(float)))
                        .SetTransferMode(AudioTrackMode.Static)
                        .Build()!;

                    if (targetInfo != null)
                    {
                        testTrack.SetPreferredDevice(targetInfo);
                    }

                    testTrack.Write(pcm, 0, pcm.Length, WriteMode.Blocking);
                    testTrack.Play();
                    await Task.Delay(720);
                    testTrack.Stop();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MultiOutput] PlayTestTone error: {ex.Message}");
                }
            });
#endif
        }

        private static AudioOutputTransport ClassifyTransport(int androidDeviceTypeInt)
        {
            return androidDeviceTypeInt switch
            {
                2 => AudioOutputTransport.Speaker,
                1 => AudioOutputTransport.Earpiece,
                3 or 4 => AudioOutputTransport.WiredHeadset,
                7 or 8 or 23 or 26 or 27 => AudioOutputTransport.Bluetooth,
                11 or 12 or 22 => AudioOutputTransport.UsbAudio,
                5 or 6 or 9 or 10 or 29 => AudioOutputTransport.HdmiOrLine,
                _ => AudioOutputTransport.Speaker
            };
        }

        private static string GetFriendlyTransportTitle(AudioOutputTransport t) => t switch
        {
            AudioOutputTransport.Bluetooth => "Audio Bluetooth",
            AudioOutputTransport.UsbAudio => "DAC / Audio USB",
            AudioOutputTransport.WiredHeadset => "Audífonos Cableados / Aux",
            AudioOutputTransport.HdmiOrLine => "Salida HDMI / Línea",
            AudioOutputTransport.Earpiece => "Auricular de Llamada",
            _ => "Altavoz Integrado"
        };

        private static string GetFriendlyTransportDescription(AudioOutputTransport t, int maxRate) => t switch
        {
            AudioOutputTransport.Bluetooth => $"Bluetooth A2DP / BLE ({maxRate / 1000.0:0.#} kHz)",
            AudioOutputTransport.UsbAudio => $"DAC / Interfaz USB Directa ({maxRate / 1000.0:0.#} kHz)",
            AudioOutputTransport.WiredHeadset => $"Jack 3.5 mm / Adaptador Cableado ({maxRate / 1000.0:0.#} kHz)",
            AudioOutputTransport.HdmiOrLine => $"Salida Digital HDMI / Línea ({maxRate / 1000.0:0.#} kHz)",
            AudioOutputTransport.Earpiece => "Auricular frontal del teléfono",
            _ => "Altavoz integrado del dispositivo"
        };

#if ANDROID
        private static string BuildStableDeviceId(AudioDeviceInfo info, AudioOutputTransport transport, string name)
        {
            string addr = string.Empty;
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                try { addr = info.Address ?? string.Empty; } catch { }
            }
            string raw = !string.IsNullOrWhiteSpace(addr)
                ? $"AND_{transport}_{name}_{addr}"
                : $"AND_{transport}_{name}";
            return raw.Replace(" ", "_").ToUpperInvariant();
        }

        private sealed class KakiAudioDeviceCallback : AudioDeviceCallback
        {
            private readonly MultiOutputDeviceService _owner;
            public KakiAudioDeviceCallback(MultiOutputDeviceService owner) => _owner = owner;
            public override void OnAudioDevicesAdded(AudioDeviceInfo[]? addedDevices) => _ = _owner.RefreshDevicesAsync();
            public override void OnAudioDevicesRemoved(AudioDeviceInfo[]? removedDevices) => _ = _owner.RefreshDevicesAsync();
        }

        private sealed class SecondarySinkWorker : IDisposable
        {
            private readonly AudioOutputDevice _device;
            private readonly AudioDeviceInfo? _deviceInfo;
            public BiquadEqBank EqBank { get; } = new();

            private AudioTrack? _track;
            private int _sampleRate;
            private int _channels;
            private volatile bool _isPlaying;
            private volatile bool _disposed;
            private float[] _workBuf = new float[4096];
            private readonly ConcurrentQueue<(float[] Data, int Count, float GainScale)> _queue = new();
            private readonly AutoResetEvent _signal = new(false);
            private readonly Thread _thread;

            public SecondarySinkWorker(AudioOutputDevice device, AudioDeviceInfo? info, int sampleRate, int channels)
            {
                _device = device;
                _deviceInfo = info;
                _sampleRate = Math.Max(8000, sampleRate);
                _channels = Math.Clamp(channels, 1, 2);
                EqBank.Configure(_sampleRate, _channels);

                _thread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = $"KakiSecondary_{device.Name}"
                };
                _thread.Start();
            }

            public void ConfigureFormat(int sampleRate, int channels)
            {
                if (_sampleRate != sampleRate || _channels != channels)
                {
                    _sampleRate = Math.Max(8000, sampleRate);
                    _channels = Math.Clamp(channels, 1, 2);
                    EqBank.Configure(_sampleRate, _channels);
                    Flush();
                    DisposeTrack();
                }
            }

            public void SetPlaying(bool playing)
            {
                _isPlaying = playing;
                _signal.Set();
            }

            public void Flush()
            {
                while (_queue.TryDequeue(out _)) { }
                _device.LocalDelayBuffer.Reset();
                try { _track?.Pause(); _track?.Flush(); } catch { }
            }

            public void EnqueueBlock(float[] dryInterleaved, int sampleCount, int frames, int channels, int sampleRate, float masterNormScale)
            {
                if (_disposed || !_isPlaying || sampleCount <= 0) return;
                if (sampleRate != _sampleRate || channels != _channels)
                {
                    ConfigureFormat(sampleRate, channels);
                }

                // Cap latency queue to ~350ms so unresponsive BT sinks never accumulate memory
                if (_queue.Count > 16)
                {
                    _queue.TryDequeue(out _);
                }

                var copy = new float[sampleCount];
                Array.Copy(dryInterleaved, 0, copy, 0, sampleCount);
                _queue.Enqueue((copy, sampleCount, masterNormScale));
                _signal.Set();
            }

            private void WorkerLoop()
            {
                while (!_disposed)
                {
                    _signal.WaitOne(80);
                    if (_disposed) break;

                    while (_isPlaying && _queue.TryDequeue(out var item))
                    {
                        try
                        {
                            EnsureTrack();
                            if (_track == null) continue;

                            if (_track.PlayState != PlayState.Playing)
                            {
                                _track.Play();
                            }

                            int frames = item.Count / _channels;
                            if (_workBuf.Length < item.Count) _workBuf = new float[item.Count];

                            // Delay compensation per output device
                            _device.LocalDelayBuffer.Configure(_sampleRate, _channels, _device.LatencyCompensationMs);
                            _device.LocalDelayBuffer.ProcessBlock(item.Data, _workBuf, item.Count);

                            // Independent per-device 10-band EQ + Preamp
                            EqBank.ProcessInterleavedInPlace(_workBuf, frames, _channels);

                            float devVol = _device.IsMuted ? 0f : _device.Volume * item.GainScale;
                            for (int i = 0; i < item.Count; i++)
                            {
                                _workBuf[i] = BiquadEqBank.SoftLimit(_workBuf[i] * devVol);
                            }

                            _track.Write(_workBuf, 0, item.Count, WriteMode.Blocking);
                        }
                        catch { }
                    }
                }

                DisposeTrack();
            }

            private void EnsureTrack()
            {
                if (_track != null) return;
                var mask = _channels == 1 ? ChannelOut.Mono : ChannelOut.Stereo;
                int minBuf = AudioTrack.GetMinBufferSize(_sampleRate, mask, Encoding.PcmFloat);
                int bufBytes = Math.Max(minBuf * 2, _sampleRate * _channels * sizeof(float) / 10);

                var attrs = new AudioAttributes.Builder()!
                    .SetUsage(AudioUsageKind.Media)!
                    .SetContentType(AudioContentType.Music)!
                    .Build()!;
                var fmt = new AudioFormat.Builder()!
                    .SetSampleRate(_sampleRate)!
                    .SetChannelMask(mask)!
                    .SetEncoding(Encoding.PcmFloat)!
                    .Build()!;

                _track = new AudioTrack.Builder()
                    .SetAudioAttributes(attrs)
                    .SetAudioFormat(fmt)
                    .SetBufferSizeInBytes(bufBytes)
                    .SetTransferMode(AudioTrackMode.Stream)
                    .Build()!;

                if (_deviceInfo != null)
                {
                    _track.SetPreferredDevice(_deviceInfo);
                }
            }

            private void DisposeTrack()
            {
                try { _track?.Stop(); _track?.Release(); } catch { }
                _track = null;
            }

            public void Dispose()
            {
                _disposed = true;
                _signal.Set();
                try { _thread.Join(300); } catch { }
                DisposeTrack();
                _signal.Dispose();
            }
        }
#endif

        public void Dispose()
        {
#if ANDROID
            try
            {
                if (_audioManager != null && _deviceCallback != null)
                {
                    _audioManager.UnregisterAudioDeviceCallback(_deviceCallback);
                }
            }
            catch { }

            foreach (var sink in _secondarySinks.Values)
            {
                sink.Dispose();
            }
            _secondarySinks.Clear();
#endif
        }
    }
}
