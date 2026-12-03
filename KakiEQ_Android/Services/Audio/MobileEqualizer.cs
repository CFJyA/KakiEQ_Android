using System;
using System.Collections.Concurrent;
using KakiEQ_Android.Models;

namespace KakiEQ_Android.Services.Audio
{
    public class MobileEqualizer : EqualizerBase
    {
        private static readonly float[] DefaultBands =
        {
            32f, 64f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f
        };

        private readonly float[] _masterGains = new float[10];
        private bool _isEnabled = true;
        private float _masterPreampGain = 0f;

        private readonly ConcurrentDictionary<string, AudioOutputDevice> _registeredDevices = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<BiquadEqBank, byte> _primaryBanks = new();
        private readonly ConcurrentDictionary<string, BiquadEqBank> _deviceBanks = new(StringComparer.OrdinalIgnoreCase);

        public override float[] Bands => DefaultBands;
        public override float MinGain => -15f;
        public override float MaxGain => 15f;

        public Action? OnGainsChanged { get; set; }

        public float MasterPreampGain
        {
            get => _masterPreampGain;
            set
            {
                _masterPreampGain = Math.Clamp(value, -15f, 15f);
                ApplyAllMasterBands();
                UpdateMasterLinkedDevices();
                OnGainsChanged?.Invoke();
            }
        }

        public override bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                _isEnabled = value;
                ApplyAllMasterBands();
                UpdateMasterLinkedDevices();
                OnGainsChanged?.Invoke();
            }
        }

        public void AttachPrimaryBank(BiquadEqBank bank)
        {
            if (bank == null) return;
            _primaryBanks[bank] = 0;
            PushEffectiveToBank(bank, GetPrimaryDevice());
        }

        public void DetachPrimaryBank(BiquadEqBank bank)
        {
            if (bank == null) return;
            _primaryBanks.TryRemove(bank, out _);
        }

        public void AttachDeviceBank(AudioOutputDevice device, BiquadEqBank bank)
        {
            if (device == null || bank == null || string.IsNullOrEmpty(device.Id)) return;
            RegisterDevice(device);
            _deviceBanks[device.Id] = bank;
            PushEffectiveToBank(bank, device);
        }

        public void DetachDeviceBank(string deviceId)
        {
            if (!string.IsNullOrEmpty(deviceId))
            {
                _deviceBanks.TryRemove(deviceId, out _);
            }
        }

        public void RegisterDevice(AudioOutputDevice device)
        {
            if (device != null && !string.IsNullOrEmpty(device.Id))
            {
                _registeredDevices[device.Id] = device;
            }
        }

        public void UnregisterDevice(AudioOutputDevice device)
        {
            if (device != null && !string.IsNullOrEmpty(device.Id))
            {
                _registeredDevices.TryRemove(device.Id, out _);
                _deviceBanks.TryRemove(device.Id, out _);
            }
        }

        private AudioOutputDevice? GetPrimaryDevice()
        {
            foreach (var dev in _registeredDevices.Values)
            {
                if (dev.IsPrimary) return dev;
            }
            return null;
        }

        private static bool UsesMasterProfile(AudioOutputDevice? device)
        {
            if (device == null) return true;
            return device.EqProfileName == "Master (Global)" || device.EqProfileName == "🌐 Master";
        }

        private void PushEffectiveToBank(BiquadEqBank bank, AudioOutputDevice? device)
        {
            if (device == null || UsesMasterProfile(device))
            {
                bool devEnabled = device?.EqIsEnabled ?? true;
                bank.UpdateParameters(_isEnabled && devEnabled, _masterPreampGain, _masterGains);
            }
            else
            {
                var gains = device.EqGains ?? Array.Empty<float>();
                bank.UpdateParameters(device.EqIsEnabled, device.EqPreampGain, gains);
            }
        }

        public override void SetBandGain(int bandIndex, float gain)
        {
            if (bandIndex < 0 || bandIndex >= _masterGains.Length) return;

            _masterGains[bandIndex] = Math.Clamp(gain, MinGain, MaxGain);
            ApplyAllMasterBands();
            UpdateMasterLinkedDevices();
            OnGainsChanged?.Invoke();
        }

        public override float GetBandGain(int bandIndex)
        {
            if (bandIndex < 0 || bandIndex >= _masterGains.Length) return 0f;
            return _masterGains[bandIndex];
        }

        public override void Reset()
        {
            for (int i = 0; i < _masterGains.Length; i++)
            {
                _masterGains[i] = 0f;
            }
            _masterPreampGain = 0f;
            ApplyAllMasterBands();
            UpdateMasterLinkedDevices();
            OnGainsChanged?.Invoke();
        }

        public void SetDeviceBandGain(AudioOutputDevice device, int bandIndex, float gain)
        {
            if (device == null || bandIndex < 0 || bandIndex >= Bands.Length) return;

            if (device.EqGains == null || device.EqGains.Length < 10)
            {
                device.EqGains = new float[10];
            }

            device.EqGains[bandIndex] = Math.Clamp(gain, MinGain, MaxGain);
            ApplyAllDeviceBands(device);
            OnGainsChanged?.Invoke();
        }

        public void ApplyAllDeviceBands(AudioOutputDevice device)
        {
            if (device == null) return;

            if (_deviceBanks.TryGetValue(device.Id, out var devBank))
            {
                PushEffectiveToBank(devBank, device);
            }

            if (device.IsPrimary)
            {
                foreach (var bank in _primaryBanks.Keys)
                {
                    PushEffectiveToBank(bank, device);
                }
            }
        }

        private void ApplyAllMasterBands()
        {
            var primary = GetPrimaryDevice();
            if (UsesMasterProfile(primary))
            {
                foreach (var bank in _primaryBanks.Keys)
                {
                    PushEffectiveToBank(bank, primary);
                }
            }
        }

        private void UpdateMasterLinkedDevices()
        {
            foreach (var dev in _registeredDevices.Values)
            {
                if (UsesMasterProfile(dev))
                {
                    ApplyAllDeviceBands(dev);
                }
            }
        }
    }
}
