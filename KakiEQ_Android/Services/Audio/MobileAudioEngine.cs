using System;
using System.IO;
using System.Threading.Tasks;

#if ANDROID
using Android.Media;
using Android.Content;
#endif

namespace KakiEQ_Android.Services.Audio
{
    public class MobileAudioEngine : IAudioEngine, IDisposable
    {
        private readonly MobileEqualizer _equalizer;
        private float _volume = 0.8f;
        private bool _isPlaying;
        private TimeSpan _currentPosition = TimeSpan.Zero;
        private TimeSpan _totalDuration = TimeSpan.Zero;
        private string? _currentFilePath;
        private readonly object _lock = new();

        private bool _crossfadeTriggeredForCurrentTrack = false;

        public EqualizerBase Equalizer => _equalizer;
        public bool IsPlaying => _isPlaying;
        public float Volume => _volume;
        public TimeSpan CurrentPosition => GetAccuratePosition();
        public TimeSpan TotalDuration => _totalDuration;

        public bool CrossfadeEnabled { get; set; } = false;
        public int CrossfadeDurationSeconds { get; set; } = 3;

        public event EventHandler? PlaybackPositionChanged;
        public event EventHandler? PlaybackStateChanged;
        public event EventHandler? TrackEnded;
        public event EventHandler? TrackCrossfadeTriggered;

#if ANDROID
        private MediaPlayer? _activePlayer;
        private MediaPlayer? _fadingPlayer;
#else
        private System.Diagnostics.Stopwatch _simStopwatch = new();
        private TimeSpan _simOffset = TimeSpan.Zero;
#endif

        public MobileAudioEngine()
        {
            _equalizer = new MobileEqualizer();
        }

        private TimeSpan GetAccuratePosition()
        {
#if ANDROID
            try
            {
                if (_activePlayer != null && _isPlaying)
                {
                    int msec = _activePlayer.CurrentPosition;
                    if (msec >= 0)
                    {
                        return TimeSpan.FromMilliseconds(msec);
                    }
                }
            }
            catch { }
            return _currentPosition;
#else
            if (_isPlaying)
            {
                var elapsed = _simOffset + _simStopwatch.Elapsed;
                if (elapsed >= _totalDuration && _totalDuration > TimeSpan.Zero)
                {
                    _isPlaying = false;
                    _simStopwatch.Stop();
                    TrackEnded?.Invoke(this, EventArgs.Empty);
                    return _totalDuration;
                }
                return elapsed;
            }
            return _currentPosition;
#endif
        }

        public Task PlayAsync()
        {
            lock (_lock)
            {
#if ANDROID
                try
                {
                    if (_activePlayer != null && !_activePlayer.IsPlaying)
                    {
                        _activePlayer.Start();
                        _isPlaying = true;
                        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AudioEngine] PlayAsync error: {ex.Message}");
                }
#else
                _isPlaying = true;
                _simStopwatch.Restart();
                PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
#endif
            }
            return Task.CompletedTask;
        }

        public Task PauseAsync()
        {
            lock (_lock)
            {
#if ANDROID
                try
                {
                    if (_activePlayer != null && _activePlayer.IsPlaying)
                    {
                        _activePlayer.Pause();
                        _currentPosition = TimeSpan.FromMilliseconds(_activePlayer.CurrentPosition);
                        _isPlaying = false;
                        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AudioEngine] PauseAsync error: {ex.Message}");
                }
#else
                if (_isPlaying)
                {
                    _simOffset += _simStopwatch.Elapsed;
                    _simStopwatch.Reset();
                    _currentPosition = _simOffset;
                    _isPlaying = false;
                    PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
                }
#endif
            }
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            lock (_lock)
            {
#if ANDROID
                try
                {
                    if (_activePlayer != null)
                    {
                        if (_activePlayer.IsPlaying) _activePlayer.Stop();
                        _activePlayer.Reset();
                    }
                }
                catch { }
#else
                _simStopwatch.Reset();
                _simOffset = TimeSpan.Zero;
#endif
                _currentPosition = TimeSpan.Zero;
                _isPlaying = false;
                PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
            }
            return Task.CompletedTask;
        }

        public Task LoadFileAsync(string filePath)
        {
            return LoadFileAsync(filePath, isCrossfade: false);
        }

        public Task LoadFileAsync(string filePath, bool isCrossfade)
        {
            return Task.Run(() =>
            {
                lock (_lock)
                {
                    _crossfadeTriggeredForCurrentTrack = false;
                    _currentFilePath = filePath;

                    try
                    {
                        if (File.Exists(filePath))
                        {
                            using var tfile = TagLib.File.Create(filePath);
                            _totalDuration = tfile.Properties.Duration;
                        }
                    }
                    catch
                    {
                        _totalDuration = TimeSpan.Zero;
                    }

#if ANDROID
                    try
                    {
                        int crossfadeMs = Math.Clamp(CrossfadeDurationSeconds, 1, 10) * 1000;

                        if (isCrossfade && CrossfadeEnabled && _activePlayer != null && _activePlayer.IsPlaying)
                        {
                            var oldPlayer = _activePlayer;
                            _fadingPlayer = oldPlayer;

                            var newPlayer = new MediaPlayer();
                            newPlayer.SetDataSource(filePath);
                            newPlayer.Prepare();
                            newPlayer.SetVolume(0f, 0f);
                            newPlayer.Start();

                            newPlayer.Completion += (s, e) =>
                            {
                                TrackEnded?.Invoke(this, EventArgs.Empty);
                            };

                            _activePlayer = newPlayer;
                            _equalizer.AttachAndroidAudioSession(newPlayer.AudioSessionId);
                            _isPlaying = true;

                            // Smooth volume slide
                            Task.Run(async () =>
                            {
                                int steps = 20;
                                int stepDelay = crossfadeMs / steps;
                                for (int i = 1; i <= steps; i++)
                                {
                                    float factor = (float)i / steps;
                                    float newVol = _volume * factor;
                                    float oldVol = _volume * (1f - factor);

                                    try
                                    {
                                        newPlayer.SetVolume(newVol, newVol);
                                        oldPlayer.SetVolume(oldVol, oldVol);
                                    }
                                    catch { }

                                    await Task.Delay(stepDelay);
                                }

                                try
                                {
                                    if (oldPlayer.IsPlaying) oldPlayer.Stop();
                                    oldPlayer.Release();
                                    if (_fadingPlayer == oldPlayer) _fadingPlayer = null;
                                }
                                catch { }
                            });

                            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
                            return;
                        }

                        if (_activePlayer != null)
                        {
                            try
                            {
                                if (_activePlayer.IsPlaying) _activePlayer.Stop();
                                _activePlayer.Release();
                            }
                            catch { }
                            _activePlayer = null;
                        }

                        var player = new MediaPlayer();
                        player.SetDataSource(filePath);
                        player.Prepare();
                        player.SetVolume(_volume, _volume);

                        if (_totalDuration == TimeSpan.Zero && player.Duration > 0)
                        {
                            _totalDuration = TimeSpan.FromMilliseconds(player.Duration);
                        }

                        player.Completion += (s, e) =>
                        {
                            TrackEnded?.Invoke(this, EventArgs.Empty);
                        };

                        _activePlayer = player;
                        _equalizer.AttachAndroidAudioSession(player.AudioSessionId);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[AudioEngine] Android LoadFile error: {ex.Message}");
                    }
#else
                    _currentPosition = TimeSpan.Zero;
                    _simOffset = TimeSpan.Zero;
                    _simStopwatch.Reset();
#endif
                    _currentPosition = TimeSpan.Zero;
                    PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
                }
            });
        }

        public void SetPosition(TimeSpan position)
        {
            lock (_lock)
            {
                _currentPosition = position;
#if ANDROID
                try
                {
                    if (_activePlayer != null)
                    {
                        _activePlayer.SeekTo((int)position.TotalMilliseconds);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AudioEngine] Seek error: {ex.Message}");
                }
#else
                _simOffset = position;
                if (_isPlaying)
                {
                    _simStopwatch.Restart();
                }
#endif
                PlaybackPositionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void SetVolume(float volume)
        {
            _volume = Math.Clamp(volume, 0f, 1f);
#if ANDROID
            try
            {
                _activePlayer?.SetVolume(_volume, _volume);
            }
            catch { }
#endif
        }

        public void CheckCrossfadeProgress()
        {
            if (!CrossfadeEnabled || _crossfadeTriggeredForCurrentTrack || !_isPlaying) return;

            var total = _totalDuration;
            var current = CurrentPosition;

            if (total.TotalSeconds > CrossfadeDurationSeconds + 2)
            {
                double remaining = total.TotalSeconds - current.TotalSeconds;
                if (remaining <= CrossfadeDurationSeconds && remaining > 0)
                {
                    _crossfadeTriggeredForCurrentTrack = true;
                    TrackCrossfadeTriggered?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public void Dispose()
        {
#if ANDROID
            try
            {
                if (_activePlayer != null)
                {
                    if (_activePlayer.IsPlaying) _activePlayer.Stop();
                    _activePlayer.Release();
                    _activePlayer = null;
                }
                if (_fadingPlayer != null)
                {
                    _fadingPlayer.Release();
                    _fadingPlayer = null;
                }
            }
            catch { }
#endif
        }
    }
}
