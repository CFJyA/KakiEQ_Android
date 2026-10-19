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
        private AppSettings _currentSettings;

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
                _currentSettings.RunInBackgroundPreference = value;
                OnPropertyChanged();
                SaveSettings();
            }
        }

        public bool BackgroundAudioEnabled
        {
            get => RunInBackgroundPreference == "always";
            set => RunInBackgroundPreference = value ? "always" : "never";
        }

        public async Task PickFolderAsync()
        {
            try
            {
                string? picked = await FolderPickerHelper.PickFolderAsync();
                if (!string.IsNullOrEmpty(picked))
                {
                    MusicFolderPath = picked;
                    if (MainViewModel.Instance != null)
                    {
                        await MainViewModel.Instance.ScanLibraryFolderAsync(picked);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] PickFolder error: {ex.Message}");
            }
        }

        public async Task ResetToAllMusicAsync()
        {
            MusicFolderPath = string.Empty;
            if (MainViewModel.Instance != null)
            {
                await MainViewModel.Instance.ScanLibraryFolderAsync(null);
            }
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
                    await MainViewModel.Instance.ScanLibraryFolderAsync(_currentSettings.MusicFolderPath);
                }
            });

            PickFolderCommand = new RelayCommand(async () =>
            {
                await PickFolderAsync();
            });
        }

        private void SaveSettings()
        {
            _settingsService.SaveSettings(_currentSettings);
        }
    }
}
