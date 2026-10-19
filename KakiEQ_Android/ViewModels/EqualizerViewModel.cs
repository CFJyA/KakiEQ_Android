using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Audio;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class EqualizerViewModel : ViewModelBase
    {
        private readonly IAudioEngine _audioEngine;
        private readonly SettingsService _settingsService;

        public ObservableCollection<EqualizerBand> Bands { get; } = new();
        public ObservableCollection<EqualizerPreset> Presets { get; } = new();

        private bool _isEnabled = true;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    _audioEngine.Equalizer.IsEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                }
            }
        }

        private float _preampGain = 0f;
        public float PreampGain
        {
            get => _preampGain;
            set
            {
                if (Math.Abs(_preampGain - value) > 0.05f)
                {
                    _preampGain = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(PreampGainFormatted));
                    SaveSettings();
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
                _selectedPreset = value;
                OnPropertyChanged();
                if (value != null)
                {
                    ApplyPreset(value);
                }
            }
        }

        public ICommand ResetCommand { get; }
        public event EventHandler? BandsChanged;

        public EqualizerViewModel(IAudioEngine audioEngine, SettingsService settingsService)
        {
            _audioEngine = audioEngine;
            _settingsService = settingsService;

            var bands = _audioEngine.Equalizer.Bands;
            string[] labels = { "32Hz", "64Hz", "125Hz", "250Hz", "500Hz", "1kHz", "2kHz", "4kHz", "8kHz", "16kHz" };

            var savedSettings = _settingsService.LoadSettings();
            _isEnabled = savedSettings.EqualizerEnabled;
            _preampGain = savedSettings.PreampGain;
            _audioEngine.Equalizer.IsEnabled = _isEnabled;

            for (int i = 0; i < bands.Length; i++)
            {
                float savedGain = (savedSettings.EqualizerGains != null && savedSettings.EqualizerGains.Length > i)
                    ? savedSettings.EqualizerGains[i]
                    : 0f;

                _audioEngine.Equalizer.SetBandGain(i, savedGain);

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
                        _audioEngine.Equalizer.SetBandGain(b.Index, b.Gain);
                        SaveSettings();
                        BandsChanged?.Invoke(this, EventArgs.Empty);
                    }
                };

                Bands.Add(band);
            }

            InitPresets(savedSettings);
            ResetCommand = new RelayCommand(Reset);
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

        public void ApplyPreset(EqualizerPreset preset)
        {
            if (preset == null || preset.Gains == null) return;
            for (int i = 0; i < Bands.Count && i < preset.Gains.Length; i++)
            {
                Bands[i].Gain = preset.Gains[i];
                _audioEngine.Equalizer.SetBandGain(i, preset.Gains[i]);
            }
            SaveSettings();
            BandsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Reset()
        {
            PreampGain = 0f;
            foreach (var b in Bands)
            {
                b.Gain = 0f;
                _audioEngine.Equalizer.SetBandGain(b.Index, 0f);
            }
            var plano = Presets.FirstOrDefault(p => p.Name == "Plano");
            if (plano != null)
            {
                _selectedPreset = plano;
                OnPropertyChanged(nameof(SelectedPreset));
            }
            SaveSettings();
            BandsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void AddCustomPreset(string name, float[] gains)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var preset = new EqualizerPreset
            {
                Name = name.Trim(),
                Gains = gains,
                IsCustom = true
            };
            Presets.Add(preset);
            SelectedPreset = preset;
            SaveSettings();
        }

        public void DeletePreset(EqualizerPreset preset)
        {
            if (preset == null || !preset.IsCustom) return;
            Presets.Remove(preset);
            if (SelectedPreset == preset)
            {
                SelectedPreset = Presets.FirstOrDefault();
            }
            SaveSettings();
        }

        public Task DeletePresetAsync(EqualizerPreset preset)
        {
            DeletePreset(preset);
            return Task.CompletedTask;
        }

        public Task SaveCurrentProfileAsync(string name)
        {
            AddCustomPreset(name, Bands.Select(b => b.Gain).ToArray());
            return Task.CompletedTask;
        }

        public void SaveSettings()
        {
            var settings = _settingsService.LoadSettings();
            settings.EqualizerEnabled = _isEnabled;
            settings.PreampGain = _preampGain;
            settings.EqualizerGains = Bands.Select(b => b.Gain).ToArray();
            settings.ActivePresetName = SelectedPreset?.Name ?? "Plano";
            settings.CustomPresets = Presets.Where(p => p.IsCustom).ToList();
            _settingsService.SaveSettings(settings);
        }
    }
}
