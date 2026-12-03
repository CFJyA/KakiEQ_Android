using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Audio;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class DspTargetItem : INotifyPropertyChanged
    {
        public string Id { get; set; } = "master";
        public string DisplayName { get; set; } = "Todas las Salidas (Master)";
        public bool IsMaster => Id == "master";
        public AudioOutputDevice? Device { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class EqualizerViewModel : ViewModelBase
    {
        private readonly MobileAudioEngine _audioEngine;
        private readonly MobileEqualizer _equalizer;
        private readonly MultiOutputDeviceService _multiOutput;
        private readonly SettingsService _settingsService;
        private readonly DatabaseService _dbService;

        public ObservableCollection<EqualizerBand> Bands { get; } = new();
        public ObservableCollection<EqualizerPreset> Presets { get; } = new();
        public ObservableCollection<DspTargetItem> DspTargets { get; } = new();

        private bool _isBatchUpdating = false;

        private bool _masterIsEnabled = true;
        private double _masterPreampGain = 0.0;
        private readonly float[] _masterGains = new float[10];
        private string _masterPresetName = "Plano";

        private DspTargetItem? _selectedTarget;
        public DspTargetItem? SelectedTarget
        {
            get => _selectedTarget;
            set
            {
                if (_selectedTarget != value)
                {
                    _selectedTarget = value;
                    OnPropertyChanged();
                    OnTargetChanged(value);
                }
            }
        }

        private bool _isEnabled = true;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged();
                    if (_isBatchUpdating) return;

                    if (SelectedTarget == null || SelectedTarget.IsMaster)
                    {
                        _masterIsEnabled = value;
                        _equalizer.IsEnabled = value;
                        SaveSettings();
                    }
                    else if (SelectedTarget.Device is { } dev)
                    {
                        dev.EqIsEnabled = value;
                        _equalizer.ApplyAllDeviceBands(dev);
                        SaveDeviceProfile(dev);
                    }
                }
            }
        }

        private double _preampGain = 0.0;
        public double PreampGain
        {
            get => _preampGain;
            set
            {
                double clamped = Math.Clamp(value, -15.0, 15.0);
                if (Math.Abs(_preampGain - clamped) > 0.05)
                {
                    _preampGain = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(PreampGainFormatted));
                    if (_isBatchUpdating) return;

                    if (SelectedTarget == null || SelectedTarget.IsMaster)
                    {
                        _masterPreampGain = clamped;
                        _equalizer.MasterPreampGain = (float)clamped;
                        SaveSettings();
                    }
                    else if (SelectedTarget.Device is { } dev)
                    {
                        dev.EqPreampGain = (float)clamped;
                        _equalizer.ApplyAllDeviceBands(dev);
                        SaveDeviceProfile(dev);
                    }
                }
            }
        }

        public string PreampGainFormatted => PreampGain > 0 ? $"+{PreampGain:0.0} dB" : $"{PreampGain:0.0} dB";

        private EqualizerPreset? _selectedPreset;
        public EqualizerPreset? SelectedPreset
        {
            get => _selectedPreset;
            set
            {
                if (_selectedPreset != value)
                {
                    _selectedPreset = value;
                    OnPropertyChanged();
                    if (value != null && !_isBatchUpdating)
                    {
                        ApplyPreset(value);
                    }
                }
            }
        }

        public event EventHandler? BandsChanged;
        public ICommand ResetCommand { get; }

        public EqualizerViewModel(
            MobileAudioEngine audioEngine,
            MobileEqualizer equalizer,
            MultiOutputDeviceService multiOutput,
            SettingsService settingsService,
            DatabaseService dbService)
        {
            _audioEngine = audioEngine;
            _equalizer = equalizer;
            _multiOutput = multiOutput;
            _settingsService = settingsService;
            _dbService = dbService;

            var bands = _equalizer.Bands;
            string[] labels = { "32Hz", "64Hz", "125Hz", "250Hz", "500Hz", "1kHz", "2kHz", "4kHz", "8kHz", "16kHz" };

            var savedSettings = _settingsService.LoadSettings();
            _masterIsEnabled = savedSettings.EqualizerEnabled;
            _masterPreampGain = savedSettings.PreampGain;
            _masterPresetName = savedSettings.ActivePresetName ?? "Plano";

            _isEnabled = _masterIsEnabled;
            _preampGain = _masterPreampGain;
            _equalizer.IsEnabled = _isEnabled;
            _equalizer.MasterPreampGain = (float)_preampGain;

            for (int i = 0; i < bands.Length; i++)
            {
                float savedGain = (savedSettings.EqualizerGains != null && savedSettings.EqualizerGains.Length > i)
                    ? savedSettings.EqualizerGains[i]
                    : 0f;

                _masterGains[i] = savedGain;
                _equalizer.SetBandGain(i, savedGain);

                var band = new EqualizerBand
                {
                    Index = i,
                    Frequency = bands[i],
                    Label = i < labels.Length ? labels[i] : $"{bands[i]}Hz",
                    Gain = savedGain
                };

                band.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(EqualizerBand.Gain) && s is EqualizerBand b)
                    {
                        if (_isBatchUpdating) return;

                        if (SelectedTarget == null || SelectedTarget.IsMaster)
                        {
                            _masterGains[b.Index] = (float)b.Gain;
                            _equalizer.SetBandGain(b.Index, (float)b.Gain);
                            SaveSettings();
                        }
                        else if (SelectedTarget.Device is { } dev)
                        {
                            if (dev.EqGains == null || dev.EqGains.Length < 10) dev.EqGains = new float[10];
                            dev.EqGains[b.Index] = (float)b.Gain;
                            dev.EqProfileName = "Personalizado";
                            dev.EqIsCustom = true;
                            _equalizer.SetDeviceBandGain(dev, b.Index, (float)b.Gain);
                            SaveDeviceProfile(dev);
                        }

                        BandsChanged?.Invoke(this, EventArgs.Empty);
                    }
                };

                Bands.Add(band);
            }

            InitPresets(savedSettings);
            ResetCommand = new RelayCommand(Reset);

            RefreshDspTargets();
            _multiOutput.DevicesUpdated += (s, e) => RunOnUIThread(RefreshDspTargets);
        }

        public void RefreshDspTargets()
        {
            string prevId = SelectedTarget?.Id ?? "master";
            DspTargets.Clear();

            DspTargets.Add(new DspTargetItem
            {
                Id = "master",
                DisplayName = "Todas las Salidas (Master)"
            });

            foreach (var dev in _multiOutput.Devices)
            {
                DspTargets.Add(new DspTargetItem
                {
                    Id = dev.Id,
                    DisplayName = dev.Name,
                    Device = dev
                });
            }

            var match = DspTargets.FirstOrDefault(t => t.Id.Equals(prevId, StringComparison.OrdinalIgnoreCase)) ?? DspTargets[0];
            _selectedTarget = match;
            OnPropertyChanged(nameof(SelectedTarget));
            OnTargetChanged(match);
        }

        public void SelectTargetById(string id)
        {
            var match = DspTargets.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (match != null) SelectedTarget = match;
        }

        private void OnTargetChanged(DspTargetItem? newTarget)
        {
            _isBatchUpdating = true;
            try
            {
                if (newTarget == null || newTarget.IsMaster)
                {
                    _isEnabled = _masterIsEnabled;
                    _preampGain = _masterPreampGain;
                    for (int i = 0; i < Bands.Count; i++) Bands[i].Gain = _masterGains[i];
                    _selectedPreset = Presets.FirstOrDefault(p => p.Name.Equals(_masterPresetName, StringComparison.OrdinalIgnoreCase));
                }
                else if (newTarget.Device is { } dev)
                {
                    _isEnabled = dev.EqIsEnabled;
                    _preampGain = dev.EqPreampGain;
                    for (int i = 0; i < Bands.Count && i < dev.EqGains.Length; i++)
                    {
                        Bands[i].Gain = dev.EqGains[i];
                    }
                    _selectedPreset = Presets.FirstOrDefault(p => p.Name.Equals(dev.EqProfileName, StringComparison.OrdinalIgnoreCase));
                }

                OnPropertyChanged(nameof(IsEnabled));
                OnPropertyChanged(nameof(PreampGain));
                OnPropertyChanged(nameof(PreampGainFormatted));
                OnPropertyChanged(nameof(SelectedPreset));
                BandsChanged?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                _isBatchUpdating = false;
            }
        }

        private void InitPresets(AppSettings savedSettings)
        {
            Presets.Clear();
            Presets.Add(new EqualizerPreset { Name = "Plano", Gains = new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, IsCustom = false });
            Presets.Add(new EqualizerPreset { Name = "Bass Boost", Gains = new float[] { 7f, 6f, 4f, 2f, 0, 0, 0, 0, 0, 0 }, IsCustom = false });
            Presets.Add(new EqualizerPreset { Name = "Rock", Gains = new float[] { 4.5f, 3.0f, -1.5f, -2.5f, -0.5f, 2.5f, 4.0f, 5.5f, 6.0f, 6.0f }, IsCustom = false });
            Presets.Add(new EqualizerPreset { Name = "Pop", Gains = new float[] { -1.5f, -1.0f, 2.0f, 3.5f, 4.5f, 3.0f, 1.0f, -1.0f, -1.5f, -1.5f }, IsCustom = false });
            Presets.Add(new EqualizerPreset { Name = "Jazz", Gains = new float[] { 3.5f, 2.5f, 1.0f, 1.5f, -1.5f, -1.5f, 0, 1.5f, 3.0f, 3.5f }, IsCustom = false });
            Presets.Add(new EqualizerPreset { Name = "Voz / Podcast", Gains = new float[] { -2.0f, -3.5f, -2.0f, 1.5f, 4.0f, 4.5f, 3.5f, 1.5f, 0, -1.0f }, IsCustom = false });
            Presets.Add(new EqualizerPreset { Name = "Electrónica", Gains = new float[] { 5.0f, 4.5f, 2.0f, 0, -2.0f, 1.5f, 3.0f, 4.0f, 5.0f, 5.5f }, IsCustom = false });

            if (savedSettings.CustomPresets != null)
            {
                foreach (var custom in savedSettings.CustomPresets)
                {
                    custom.IsCustom = true;
                    Presets.Add(custom);
                }
            }

            var active = Presets.FirstOrDefault(p => p.Name.Equals(savedSettings.ActivePresetName, StringComparison.OrdinalIgnoreCase));
            if (active != null)
            {
                _selectedPreset = active;
                OnPropertyChanged(nameof(SelectedPreset));
            }
        }

        public Task SaveCurrentProfileAsync(string name)
        {
            SaveCurrentAsPreset(name);
            return Task.CompletedTask;
        }

        public void SaveCurrentAsPreset(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            string trimmedName = name.Trim();

            var currentGains = Bands.Select(b => (float)b.Gain).ToArray();
            var existing = Presets.FirstOrDefault(p => p.Name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase));

            if (existing != null && existing.IsCustom)
            {
                existing.Gains = currentGains;
                SelectedPreset = existing;
            }
            else
            {
                var newPreset = new EqualizerPreset
                {
                    Name = trimmedName,
                    Gains = currentGains,
                    IsCustom = true
                };
                Presets.Add(newPreset);
                SelectedPreset = newPreset;
            }

            if (SelectedTarget != null && !SelectedTarget.IsMaster && SelectedTarget.Device is { } dev)
            {
                dev.EqProfileName = trimmedName;
                dev.EqIsCustom = true;
                SaveDeviceProfile(dev);
            }
            else
            {
                _masterPresetName = trimmedName;
                SaveSettings();
            }

            MainViewModel.Instance?.ShowToast($"Perfil de audio \"{trimmedName}\" guardado");
        }

        public Task DeletePresetAsync(EqualizerPreset preset)
        {
            DeletePreset(preset);
            return Task.CompletedTask;
        }

        public void DeletePreset(EqualizerPreset preset)
        {
            if (preset == null || !preset.IsCustom) return;
            Presets.Remove(preset);
            SaveSettings();
            if (SelectedPreset == preset)
            {
                SelectedPreset = Presets.FirstOrDefault();
            }
            MainViewModel.Instance?.ShowToast($"Perfil \"{preset.Name}\" eliminado");
        }

        public void ApplyPreset(EqualizerPreset preset)
        {
            _isBatchUpdating = true;
            try
            {
                for (int i = 0; i < Bands.Count && i < preset.Gains.Length; i++)
                {
                    Bands[i].Gain = preset.Gains[i];
                }
            }
            finally
            {
                _isBatchUpdating = false;
            }

            if (SelectedTarget == null || SelectedTarget.IsMaster)
            {
                _masterPresetName = preset.Name;
                for (int i = 0; i < Bands.Count; i++)
                {
                    _masterGains[i] = (float)Bands[i].Gain;
                    _equalizer.SetBandGain(i, _masterGains[i]);
                }
                SaveSettings();
            }
            else if (SelectedTarget.Device is { } dev)
            {
                dev.EqProfileName = preset.Name;
                dev.EqIsCustom = preset.IsCustom;
                if (dev.EqGains == null || dev.EqGains.Length < 10) dev.EqGains = new float[10];
                for (int i = 0; i < Bands.Count; i++) dev.EqGains[i] = (float)Bands[i].Gain;
                _equalizer.ApplyAllDeviceBands(dev);
                SaveDeviceProfile(dev);
            }

            BandsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Reset()
        {
            _isBatchUpdating = true;
            try
            {
                foreach (var band in Bands) band.Gain = 0;
                _preampGain = 0;
                OnPropertyChanged(nameof(PreampGain));
                OnPropertyChanged(nameof(PreampGainFormatted));
            }
            finally
            {
                _isBatchUpdating = false;
            }

            if (SelectedTarget == null || SelectedTarget.IsMaster)
            {
                _masterPreampGain = 0;
                Array.Clear(_masterGains, 0, _masterGains.Length);
                _equalizer.MasterPreampGain = 0f;
                _equalizer.Reset();
                _masterPresetName = "Plano";
                _selectedPreset = Presets.FirstOrDefault(p => p.Name == "Plano");
                OnPropertyChanged(nameof(SelectedPreset));
                SaveSettings();
            }
            else if (SelectedTarget.Device is { } dev)
            {
                dev.EqPreampGain = 0f;
                Array.Clear(dev.EqGains, 0, dev.EqGains.Length);
                dev.EqProfileName = "Plano";
                dev.EqIsCustom = false;
                _equalizer.ApplyAllDeviceBands(dev);
                _selectedPreset = Presets.FirstOrDefault(p => p.Name == "Plano");
                OnPropertyChanged(nameof(SelectedPreset));
                SaveDeviceProfile(dev);
            }

            BandsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void EnhanceBass()
        {
            if (Bands.Count >= 3)
            {
                Bands[0].Gain = (float)Math.Clamp(Bands[0].Gain + 6.0, -15, 15);
                Bands[1].Gain = (float)Math.Clamp(Bands[1].Gain + 5.0, -15, 15);
                Bands[2].Gain = (float)Math.Clamp(Bands[2].Gain + 3.0, -15, 15);
            }
        }

        public void EnhanceVocal()
        {
            if (Bands.Count >= 8)
            {
                Bands[5].Gain = (float)Math.Clamp(Bands[5].Gain + 4.0, -15, 15);
                Bands[6].Gain = (float)Math.Clamp(Bands[6].Gain + 4.5, -15, 15);
                Bands[7].Gain = (float)Math.Clamp(Bands[7].Gain + 3.0, -15, 15);
            }
        }

        public void EnhanceTreble()
        {
            if (Bands.Count >= 10)
            {
                Bands[8].Gain = (float)Math.Clamp(Bands[8].Gain + 5.0, -15, 15);
                Bands[9].Gain = (float)Math.Clamp(Bands[9].Gain + 5.5, -15, 15);
            }
        }

        private void SaveSettings()
        {
            var settings = _settingsService.LoadSettings();
            settings.EqualizerEnabled = _masterIsEnabled;
            settings.PreampGain = (float)_masterPreampGain;
            settings.EqualizerGains = (float[])_masterGains.Clone();
            settings.ActivePresetName = _masterPresetName;
            settings.CustomPresets = Presets.Where(p => p.IsCustom).ToList();
            _settingsService.SaveSettings(settings);
        }

        private void SaveDeviceProfile(AudioOutputDevice dev)
        {
            var profile = new DeviceEqProfile
            {
                DeviceId = dev.Id,
                DeviceName = dev.Name,
                ProfileName = dev.EqProfileName,
                IsEnabled = dev.EqIsEnabled,
                PreampGain = dev.EqPreampGain,
                Gains = (float[])dev.EqGains.Clone(),
                LastModified = DateTime.UtcNow
            };
            _ = _dbService.SaveDeviceEqProfileAsync(profile);
        }
    }
}
