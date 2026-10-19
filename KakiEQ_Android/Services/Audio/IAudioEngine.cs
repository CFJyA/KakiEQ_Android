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
        void SetPosition(TimeSpan position);
        void SetVolume(float volume); // 0.0 to 1.0

        bool IsPlaying { get; }
        TimeSpan CurrentPosition { get; }
        TimeSpan TotalDuration { get; }
        float Volume { get; }
        bool CrossfadeEnabled { get; set; }
        int CrossfadeDurationSeconds { get; set; }

        event EventHandler PlaybackPositionChanged;
        event EventHandler PlaybackStateChanged;
        event EventHandler TrackEnded;
        event EventHandler TrackCrossfadeTriggered;

        void CheckCrossfadeProgress();

        EqualizerBase Equalizer { get; }
    }
}
