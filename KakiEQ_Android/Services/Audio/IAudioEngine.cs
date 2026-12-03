using System;
using System.Threading.Tasks;

namespace KakiEQ_Android.Services.Audio
{
    public interface IAudioEngine
    {
        Task PlayAsync();
        Task PauseAsync();
        Task StopAsync();
        Task LoadFileAsync(string filePath);
        Task LoadFileAsync(string filePath, bool isCrossfade);
        Task<bool> SwitchStreamPreservingPositionAsync(string filePath);
        Task<bool> SwitchStreamFromMemoryAsync(byte[] audioData);
        void SetPosition(TimeSpan position);
        void SetVolume(float volume); // 0.0 to 1.0

        bool IsPlaying { get; }
        TimeSpan CurrentPosition { get; }
        TimeSpan TotalDuration { get; }
        float Volume { get; }
        bool CrossfadeEnabled { get; set; }
        int CrossfadeDurationSeconds { get; set; }
        bool VolumeNormalizationEnabled { get; set; }
        bool HarmonicAutomixEnabled { get; set; }
        bool StemMorphCrossfadeEnabled { get; set; }
        bool WasapiExclusiveEnabled { get; set; }
        float CurrentNormalizationGainDb { get; }

        void SetTrackBpmContext(double currentTrackBpm, double nextTrackBpm = 0);
        void PrewarmTrackAudioProfile(string? filePath);
        bool GetSpectrumBands(float[] bandsOut);

        bool IsKaraokeMode { get; set; }
        float KaraokeVocalAttenuation { get; set; }

        /// <summary>
        /// Real-time Mid/Side vocal suppression fallback when AI .kinst track is not active yet.
        /// </summary>
        bool InstantDspKaraokeEnabled { get; set; }

        void CheckCrossfadeProgress();

        event EventHandler PlaybackPositionChanged;
        event EventHandler PlaybackStateChanged;
        event EventHandler KaraokeModeChanged;
        event EventHandler TrackEnded;
        event EventHandler TrackCrossfadeTriggered;

        EqualizerBase Equalizer { get; }
    }
}
