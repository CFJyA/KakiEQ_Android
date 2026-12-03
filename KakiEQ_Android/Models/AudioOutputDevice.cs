using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace KakiEQ_Android.Models
{
    public enum AudioOutputTransport
    {
        Speaker,
        Earpiece,
        WiredHeadset,
        Bluetooth,
        UsbAudio,
        HdmiOrLine,
        Unknown
    }

    public class AudioOutputDevice : INotifyPropertyChanged
    {
        public int DeviceIndex { get; set; }
        public int AndroidDeviceId { get; set; }
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Driver { get; set; } = "Android Audio HAL";
        public string DeviceTypeDescription { get; set; } = "Dispositivo de audio";
        public AudioOutputTransport Transport { get; set; } = AudioOutputTransport.Speaker;
        public int MaxSampleRate { get; set; } = 48000;
        public string SampleRatesSummary { get; set; } = "48 kHz";
        public bool IsDefault { get; set; }
        public bool IsPrimary { get; set; }

        private bool _isEnabled;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusBadgeText));
                    OnPropertyChanged(nameof(StatusBadgeColor));
                }
            }
        }

        private float _volume = 1.0f;
        public float Volume
        {
            get => _volume;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                if (Math.Abs(_volume - clamped) > 0.005f)
                {
                    _volume = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(VolumePercentFormatted));
                    OnPropertyChanged(nameof(VolumePercentInt));
                }
            }
        }

        public int VolumePercentInt
        {
            get => (int)Math.Round(_volume * 100);
            set => Volume = value / 100f;
        }

        public string VolumePercentFormatted => $"{(int)Math.Round(_volume * 100)}%";

        private bool _isMuted;
        public bool IsMuted
        {
            get => _isMuted;
            set
            {
                if (_isMuted != value)
                {
                    _isMuted = value;
                    OnPropertyChanged();
                }
            }
        }

        private int _latencyCompensationMs = 0;
        public int LatencyCompensationMs
        {
            get => _latencyCompensationMs;
            set
            {
                int clamped = Math.Clamp(value, 0, 300);
                if (_latencyCompensationMs != clamped)
                {
                    _latencyCompensationMs = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LatencyFormatted));
                }
            }
        }

        public string LatencyFormatted => _latencyCompensationMs == 0 ? "Sin retardo" : $"+{_latencyCompensationMs} ms";

        public string StatusBadgeText => IsEnabled ? "En reproducción" : "Inactivo";
        public string StatusBadgeColor => IsEnabled ? "#4CAF50" : "#888888";

        private string _eqProfileName = "Master (Global)";
        public string EqProfileName
        {
            get => _eqProfileName;
            set
            {
                if (_eqProfileName != value)
                {
                    _eqProfileName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(EqBadgeText));
                }
            }
        }

        public string EqBadgeText => $"EQ: {EqProfileName}";

        private bool _eqIsEnabled = true;
        public bool EqIsEnabled
        {
            get => _eqIsEnabled;
            set
            {
                if (_eqIsEnabled != value)
                {
                    _eqIsEnabled = value;
                    OnPropertyChanged();
                }
            }
        }

        private float _eqPreampGain = 0f;
        public float EqPreampGain
        {
            get => _eqPreampGain;
            set
            {
                if (Math.Abs(_eqPreampGain - value) > 0.05f)
                {
                    _eqPreampGain = value;
                    OnPropertyChanged();
                }
            }
        }

        public float[] EqGains { get; set; } = new float[10];
        public bool EqIsCustom { get; set; } = false;

        internal readonly AudioDelayRingBuffer LocalDelayBuffer = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    internal sealed class AudioDelayRingBuffer
    {
        private float[] _ring = Array.Empty<float>();
        private int _writePos = 0;
        private int _delaySamples = 0;
        private readonly object _sync = new();

        public void Configure(int sampleRate, int channels, int delayMs)
        {
            lock (_sync)
            {
                if (delayMs <= 0 || sampleRate <= 0 || channels <= 0)
                {
                    _delaySamples = 0;
                    _writePos = 0;
                    return;
                }

                int totalSamples = (int)((long)sampleRate * channels * delayMs / 1000L);
                totalSamples = (totalSamples / channels) * channels;

                if (totalSamples <= 0)
                {
                    _delaySamples = 0;
                    _writePos = 0;
                    return;
                }

                if (_ring.Length < totalSamples)
                {
                    _ring = new float[totalSamples];
                }
                else if (totalSamples != _delaySamples)
                {
                    Array.Clear(_ring, 0, totalSamples);
                }

                _delaySamples = totalSamples;
                if (_writePos >= _delaySamples)
                {
                    _writePos = 0;
                }
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                if (_delaySamples > 0 && _ring.Length >= _delaySamples)
                {
                    Array.Clear(_ring, 0, _delaySamples);
                }
                _writePos = 0;
            }
        }

        public void ProcessBlock(float[] input, float[] output, int count)
        {
            if (count <= 0) return;

            lock (_sync)
            {
                if (_delaySamples <= 0)
                {
                    Array.Copy(input, 0, output, 0, count);
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    float delayed = _ring[_writePos];
                    _ring[_writePos] = input[i];
                    output[i] = delayed;
                    _writePos++;
                    if (_writePos >= _delaySamples) _writePos = 0;
                }
            }
        }
    }
}
