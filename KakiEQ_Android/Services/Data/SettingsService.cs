using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using KakiEQ_Android.Models;
using Microsoft.Maui.Storage;

namespace KakiEQ_Android.Services.Data
{
    public class AppSettings
    {
        public string MusicFolderPath { get; set; } = string.Empty;
        public float Volume { get; set; } = 0.8f;
        public bool EqualizerEnabled { get; set; } = true;
        public float[] EqualizerGains { get; set; } = new float[10];
        public float PreampGain { get; set; } = 0f;
        public string ActivePresetName { get; set; } = "Plano";
        public List<EqualizerPreset> CustomPresets { get; set; } = new();
        public bool IsDarkMode { get; set; } = true;
        public bool CrossfadeEnabled { get; set; } = false;
        public int CrossfadeDurationSeconds { get; set; } = 3;
        public bool StartOnBoot { get; set; } = false;

        [JsonIgnore]
        public bool StartWithWindows
        {
            get => StartOnBoot;
            set => StartOnBoot = value;
        }

        public string RunInBackgroundPreference { get; set; } = "Background"; // "Ask", "Background", "Exit"
        public bool ShowAudioTechnicalInfo { get; set; } = false;
        public bool VolumeNormalizationEnabled { get; set; } = false;
        public bool HarmonicAutomixEnabled { get; set; } = false;
        public bool SpectrumAnalyzerEnabled { get; set; } = true;

        /// <summary>
        /// En Android activa la salida PCM Directa / Baja Latencia de Alta Fidelidad (PerformanceMode.LowLatency + Float32 nativo).
        /// </summary>
        public bool WasapiExclusiveEnabled { get; set; } = false;

        public bool StemMorphCrossfadeEnabled { get; set; } = false;
    }

    public class SettingsService
    {
        private readonly string _settingsPath;
        private readonly object _lock = new();
        private AppSettings? _cachedSettings;
        private CancellationTokenSource? _saveDebounceCts;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true
        };

        public SettingsService()
        {
            string dataFolder = FileSystem.AppDataDirectory;
            if (string.IsNullOrEmpty(dataFolder))
            {
                dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakiEQ");
            }
            _settingsPath = Path.Combine(dataFolder, "settings.json");
            Directory.CreateDirectory(dataFolder);
        }

        public AppSettings LoadSettings()
        {
            lock (_lock)
            {
                if (_cachedSettings != null)
                {
                    return _cachedSettings;
                }

                if (File.Exists(_settingsPath))
                {
                    try
                    {
                        var json = File.ReadAllText(_settingsPath);
                        _cachedSettings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                        if (_cachedSettings.EqualizerGains == null || _cachedSettings.EqualizerGains.Length != 10)
                            _cachedSettings.EqualizerGains = new float[10];
                        return _cachedSettings;
                    }
                    catch
                    {
                        _cachedSettings = new AppSettings();
                        return _cachedSettings;
                    }
                }

                _cachedSettings = new AppSettings();
                return _cachedSettings;
            }
        }

        public void SaveSettings(AppSettings settings)
        {
            lock (_lock)
            {
                _cachedSettings = settings;
                var prevCts = _saveDebounceCts;
                _saveDebounceCts = new CancellationTokenSource();
                try { prevCts?.Cancel(); } catch { }
                try { prevCts?.Dispose(); } catch { }
                var token = _saveDebounceCts.Token;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(180, token);
                        if (token.IsCancellationRequested) return;
                        WriteSettingsAtomicLockedSnapshot();
                    }
                    catch
                    {
                    }
                }, token);
            }
        }

        public void FlushPendingSave()
        {
            lock (_lock)
            {
                try { _saveDebounceCts?.Cancel(); } catch { }
                try { _saveDebounceCts?.Dispose(); } catch { }
                _saveDebounceCts = null;
                WriteSettingsAtomicLockedSnapshot();
            }
        }

        private void WriteSettingsAtomicLockedSnapshot()
        {
            string? json = null;
            lock (_lock)
            {
                if (_cachedSettings == null) return;
                json = JsonSerializer.Serialize(_cachedSettings, JsonOptions);
            }

            try
            {
                string tmp = _settingsPath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _settingsPath, overwrite: true);
            }
            catch
            {
                try { File.WriteAllText(_settingsPath, json); } catch { }
            }
        }
    }
}
