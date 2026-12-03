using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class SettingsViewModel : ViewModelBase
    {
        private readonly SettingsService _settingsService;
        private readonly AppSettings _currentSettings;

        public string MusicFolderPath
        {
            get => _currentSettings.MusicFolderPath ?? string.Empty;
            set
            {
                _currentSettings.MusicFolderPath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MusicFolderDisplay));
                SaveSettings();
            }
        }

        public string MusicFolderDisplay => string.IsNullOrEmpty(_currentSettings.MusicFolderPath)
            ? "Almacenamiento del dispositivo (Todo / Automático)"
            : _currentSettings.MusicFolderPath;

        public bool IsDarkMode
        {
            get => _currentSettings.IsDarkMode;
            set
            {
                if (_currentSettings.IsDarkMode != value)
                {
                    _currentSettings.IsDarkMode = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.IsLightTheme = !value;
                    }
                }
            }
        }

        public bool CrossfadeEnabled
        {
            get => _currentSettings.CrossfadeEnabled;
            set
            {
                if (_currentSettings.CrossfadeEnabled != value)
                {
                    _currentSettings.CrossfadeEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.AudioEngine.CrossfadeEnabled = value;
                    }
                }
            }
        }

        public int CrossfadeDurationSeconds
        {
            get => _currentSettings.CrossfadeDurationSeconds;
            set
            {
                int clamped = Math.Clamp(value, 1, 10);
                if (_currentSettings.CrossfadeDurationSeconds != clamped)
                {
                    _currentSettings.CrossfadeDurationSeconds = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CrossfadeDurationFormatted));
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.AudioEngine.CrossfadeDurationSeconds = clamped;
                    }
                }
            }
        }

        public string CrossfadeDurationFormatted => $"{CrossfadeDurationSeconds} s";

        public bool StemMorphCrossfadeEnabled
        {
            get => _currentSettings.StemMorphCrossfadeEnabled;
            set
            {
                if (_currentSettings.StemMorphCrossfadeEnabled != value)
                {
                    _currentSettings.StemMorphCrossfadeEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.AudioEngine.StemMorphCrossfadeEnabled = value;
                    }
                }
            }
        }

        public bool VolumeNormalizationEnabled
        {
            get => _currentSettings.VolumeNormalizationEnabled;
            set
            {
                if (_currentSettings.VolumeNormalizationEnabled != value)
                {
                    _currentSettings.VolumeNormalizationEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.AudioEngine.VolumeNormalizationEnabled = value;
                    }
                }
            }
        }

        public bool HarmonicAutomixEnabled
        {
            get => _currentSettings.HarmonicAutomixEnabled;
            set
            {
                if (_currentSettings.HarmonicAutomixEnabled != value)
                {
                    _currentSettings.HarmonicAutomixEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.IsHarmonicAutomix = value;
                    }
                }
            }
        }

        public bool SpectrumAnalyzerEnabled
        {
            get => _currentSettings.SpectrumAnalyzerEnabled;
            set
            {
                if (_currentSettings.SpectrumAnalyzerEnabled != value)
                {
                    _currentSettings.SpectrumAnalyzerEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.IsSpectrumAnalyzerEnabled = value;
                    }
                }
            }
        }

        /// <summary>
        /// Salida Directa Hi-Res / Baja Latencia Android (equivalente a Modo Exclusivo WASAPI en escritorio).
        /// </summary>
        public bool WasapiExclusiveEnabled
        {
            get => _currentSettings.WasapiExclusiveEnabled;
            set
            {
                if (_currentSettings.WasapiExclusiveEnabled != value)
                {
                    _currentSettings.WasapiExclusiveEnabled = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.AudioEngine.WasapiExclusiveEnabled = value;
                    }
                }
            }
        }

        public bool ShowAudioTechnicalInfo
        {
            get => _currentSettings.ShowAudioTechnicalInfo;
            set
            {
                if (_currentSettings.ShowAudioTechnicalInfo != value)
                {
                    _currentSettings.ShowAudioTechnicalInfo = value;
                    OnPropertyChanged();
                    SaveSettings();
                    if (MainViewModel.Instance != null)
                    {
                        MainViewModel.Instance.ShowAudioTechnicalInfo = value;
                    }
                }
            }
        }

        public string RunInBackgroundPreference
        {
            get => _currentSettings.RunInBackgroundPreference;
            set
            {
                if (_currentSettings.RunInBackgroundPreference != value)
                {
                    _currentSettings.RunInBackgroundPreference = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(BackgroundAudioEnabled));
                    SaveSettings();
                }
            }
        }

        public bool BackgroundAudioEnabled
        {
            get => _currentSettings.RunInBackgroundPreference == "Background";
            set => RunInBackgroundPreference = value ? "Background" : "Exit";
        }

        public ICommand RescanCommand { get; }
        public ICommand PickFolderCommand { get; }

        public SettingsViewModel(SettingsService settingsService)
        {
            _settingsService = settingsService;
            _currentSettings = _settingsService.LoadSettings();

            RescanCommand = new RelayCommand(async () =>
            {
                if (MainViewModel.Instance != null)
                {
                    await MainViewModel.Instance.ScanLibraryFolderAsync(MusicFolderPath);
                    MainViewModel.Instance.ShowToast("Biblioteca actualizada correctamente");
                }
            });

            PickFolderCommand = new RelayCommand(async () => await PickFolderAsync());
        }

        public async Task PickFolderAsync()
        {
            string? selectedFolder = await FolderPickerHelper.PickFolderAsync();
            if (!string.IsNullOrEmpty(selectedFolder) && Directory.Exists(selectedFolder))
            {
                MusicFolderPath = selectedFolder;
                if (MainViewModel.Instance != null)
                {
                    await MainViewModel.Instance.ScanLibraryFolderAsync(selectedFolder);
                }
            }
        }

        public async Task ResetToAllMusicAsync()
        {
            MusicFolderPath = string.Empty;
            if (MainViewModel.Instance != null)
            {
                await MainViewModel.Instance.ScanLibraryFolderAsync(string.Empty);
            }
        }

        private void SaveSettings() => _settingsService.SaveSettings(_currentSettings);
    }
}
