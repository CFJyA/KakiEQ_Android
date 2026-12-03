using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Audio;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class MultiOutputViewModel : ViewModelBase
    {
        private readonly MultiOutputDeviceService _multiOutputService;
        private readonly DatabaseService _dbService;

        public ReadOnlyObservableCollection<AudioOutputDevice> Devices => _multiOutputService.Devices;

        public int ActiveDevicesCount => Devices.Count(d => d.IsEnabled);
        public int TotalDevicesCount => Devices.Count;
        public string ActiveDevicesSummary => $"{ActiveDevicesCount} de {TotalDevicesCount} salidas activas";
        public bool HasDevices => Devices.Count > 0;
        public bool HasMultipleActiveDevices => ActiveDevicesCount > 1;
        public string DriverStatusSummary => _multiOutputService.DriverStatusSummary;
        public string DriverBadgeText => HasMultipleActiveDevices ? "Multi-Ruta Activa (HAL)" : "Salida Nativa 32-bit Float";
        public string DriverBadgeColor => HasMultipleActiveDevices ? "#03DAC6" : "#BB86FC";

        public float MasterVolume
        {
            get => _multiOutputService.MasterVolume;
            set
            {
                if (Math.Abs(_multiOutputService.MasterVolume - value) > 0.005f)
                {
                    _multiOutputService.MasterVolume = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(MasterVolumePercent));
                    OnPropertyChanged(nameof(MasterVolumePercentFormatted));
                }
            }
        }

        public int MasterVolumePercent
        {
            get => (int)Math.Round(MasterVolume * 100);
            set => MasterVolume = value / 100f;
        }

        public string MasterVolumePercentFormatted => $"{MasterVolumePercent}%";

        public ICommand ToggleDeviceCommand { get; }
        public ICommand SetPrimaryCommand { get; }
        public ICommand RefreshDevicesCommand { get; }
        public ICommand MuteDeviceCommand { get; }
        public ICommand TestDeviceCommand { get; }

        public MultiOutputViewModel(MultiOutputDeviceService multiOutputService, DatabaseService dbService)
        {
            _multiOutputService = multiOutputService ?? throw new ArgumentNullException(nameof(multiOutputService));
            _dbService = dbService ?? throw new ArgumentNullException(nameof(dbService));

            _multiOutputService.DevicesUpdated += (s, e) => RunOnUIThread(NotifyCountsChanged);

            ToggleDeviceCommand = new RelayCommand<AudioOutputDevice>(device =>
            {
                if (device == null) return;
                _multiOutputService.SetDeviceEnabled(device, !device.IsEnabled);
                NotifyCountsChanged();
            });

            SetPrimaryCommand = new RelayCommand<AudioOutputDevice>(device =>
            {
                if (device == null) return;
                _multiOutputService.SetPrimaryDevice(device);
                NotifyCountsChanged();
                MainViewModel.Instance?.ShowToast($"Ruta principal fijada en \"{device.Name}\"");
            });

            MuteDeviceCommand = new RelayCommand<AudioOutputDevice>(device =>
            {
                if (device == null) return;
                _multiOutputService.SetDeviceMuted(device, !device.IsMuted);
                OnPropertyChanged(nameof(Devices));
            });

            RefreshDevicesCommand = new RelayCommand(async () =>
            {
                await _multiOutputService.RefreshDevicesAsync();
                NotifyCountsChanged();
            });

            TestDeviceCommand = new RelayCommand<AudioOutputDevice>(device =>
            {
                if (device == null) return;
                _multiOutputService.PlayTestTone(device);
                MainViewModel.Instance?.ShowToast($"Reproduciendo tono 528 Hz en \"{device.Name}\"");
            });
        }

        public void UpdateDeviceVolume(AudioOutputDevice device, float volume) =>
            _multiOutputService.SetDeviceVolume(device, volume);

        public void UpdateDeviceLatency(AudioOutputDevice device, int latencyMs) =>
            _multiOutputService.SetDeviceLatency(device, latencyMs);

        public void SetDeviceEnabled(AudioOutputDevice device, bool enabled)
        {
            if (device == null) return;
            _multiOutputService.SetDeviceEnabled(device, enabled);
            NotifyCountsChanged();
        }

        public void SetDeviceMuted(AudioOutputDevice device, bool muted)
        {
            if (device == null) return;
            _multiOutputService.SetDeviceMuted(device, muted);
            NotifyCountsChanged();
        }

        public void ApplyPresetToDevice(AudioOutputDevice device, EqualizerPreset preset)
        {
            if (device == null || preset == null) return;

            device.EqProfileName = preset.Name;
            device.EqIsCustom = preset.IsCustom;
            if (device.EqGains == null || device.EqGains.Length < 10) device.EqGains = new float[10];
            Array.Copy(preset.Gains, device.EqGains, Math.Min(preset.Gains.Length, 10));

            _multiOutputService.Equalizer?.ApplyAllDeviceBands(device);

            var profile = new DeviceEqProfile
            {
                DeviceId = device.Id,
                DeviceName = device.Name,
                ProfileName = device.EqProfileName,
                IsEnabled = device.EqIsEnabled,
                PreampGain = device.EqPreampGain,
                Gains = (float[])device.EqGains.Clone(),
                LastModified = DateTime.UtcNow
            };

            _ = _dbService.SaveDeviceEqProfileAsync(profile);
            MainViewModel.Instance?.EqualizerVm.RefreshDspTargets();
            MainViewModel.Instance?.ShowToast($"Perfil \"{preset.Name}\" aplicado a {device.Name}");
        }

        public void SetDeviceMasterEq(AudioOutputDevice device)
        {
            if (device == null) return;
            device.EqProfileName = "Master (Global)";
            device.EqIsCustom = false;
            _multiOutputService.Equalizer?.ApplyAllDeviceBands(device);

            var profile = new DeviceEqProfile
            {
                DeviceId = device.Id,
                DeviceName = device.Name,
                ProfileName = "Master (Global)",
                IsEnabled = device.EqIsEnabled,
                PreampGain = device.EqPreampGain,
                Gains = (float[])device.EqGains.Clone(),
                LastModified = DateTime.UtcNow
            };

            _ = _dbService.SaveDeviceEqProfileAsync(profile);
            MainViewModel.Instance?.EqualizerVm.RefreshDspTargets();
            MainViewModel.Instance?.ShowToast($"Dispositivo \"{device.Name}\" sincronizado con EQ Master");
        }

        private void NotifyCountsChanged()
        {
            OnPropertyChanged(nameof(Devices));
            OnPropertyChanged(nameof(ActiveDevicesCount));
            OnPropertyChanged(nameof(TotalDevicesCount));
            OnPropertyChanged(nameof(ActiveDevicesSummary));
            OnPropertyChanged(nameof(HasDevices));
            OnPropertyChanged(nameof(HasMultipleActiveDevices));
            OnPropertyChanged(nameof(DriverStatusSummary));
            OnPropertyChanged(nameof(DriverBadgeText));
            OnPropertyChanged(nameof(DriverBadgeColor));
        }
    }
}
