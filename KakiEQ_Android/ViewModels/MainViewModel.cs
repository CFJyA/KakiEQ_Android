using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Audio;
using KakiEQ_Android.Services.Data;
using Microsoft.Maui.Dispatching;

#if ANDROID
using Android.Content;
using KakiEQ_Android.Platforms.Android;
#endif

namespace KakiEQ_Android.ViewModels
{
    public sealed class ConstellationStarDto
    {
        public string FilePath { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public double Bpm { get; set; }
        public string CamelotKey { get; set; } = string.Empty;
        public int CamelotNumber { get; set; }
        public char CamelotLetter { get; set; }
        public string FillHex { get; set; } = "#BB86FC";
        public string FgHex { get; set; } = "#000000";
        public double NormX { get; set; } // Normalized 0..1 coordinates
        public double NormY { get; set; }
        public double Radius { get; set; }
        public bool IsCurrent { get; set; }
        public int RouteStep { get; set; }
        public int PlayCount { get; set; }
        public Track Track { get; set; } = null!;
    }

    public class MainViewModel : ViewModelBase
    {
        private static MainViewModel? _instance;
        public static MainViewModel Instance => _instance ??= new MainViewModel();

        private readonly DatabaseService _dbService;
        private readonly LibraryService _libService;
        private readonly SettingsService _settingsService;
        private readonly KronatlService _kronatlService;
        private readonly MobileEqualizer _equalizer;
        private readonly MultiOutputDeviceService _multiOutputService;
        private readonly MobileAudioEngine _audioEngine;
        private readonly IDispatcherTimer _timer;

        private readonly Queue<string> _recentAutomixHistory = new();
        private readonly HashSet<string> _recentAutomixSet = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Track> _constellationRoute = new();
        private readonly float[] _spectrumBands = new float[36];

        private int _playGeneration = 0;
        private int _suppressSeekDepth = 0;
        private int _activeLyricIndex = -1;
        private readonly SemaphoreSlim _scanMutex = new(1, 1);
        private bool _kronatlDirty = true;
        private long _lastMultiOutputRefreshMs = 0;
        private CancellationTokenSource? _karaokeCts;
        private CancellationTokenSource? _toastCts;

        public DatabaseService DbService => _dbService;
        public LibraryService LibService => _libService;
        public SettingsService SettingsService => _settingsService;
        public KronatlService KronatlService => _kronatlService;
        public MobileEqualizer EqualizerService => _equalizer;
        public MultiOutputDeviceService MultiOutputService => _multiOutputService;
        public MobileAudioEngine AudioEngine => _audioEngine;

        // --- Child ViewModels (Lazy) ---
        private HomeViewModel? _homeVm;
        private LibraryViewModel? _libraryVm;
        private ArtistsViewModel? _artistsVm;
        private AlbumsViewModel? _albumsVm;
        private PlaylistsViewModel? _playlistsVm;
        private EqualizerViewModel? _equalizerVm;
        private MetadataViewModel? _metadataVm;
        private SettingsViewModel? _settingsVm;
        private MultiOutputViewModel? _multiOutputVm;
        private KronatlViewModel? _kronatlVm;

        public HomeViewModel HomeVm => _homeVm ??= new HomeViewModel(_dbService, _kronatlService);
        public LibraryViewModel LibraryVm => _libraryVm ??= new LibraryViewModel(_dbService);
        public ArtistsViewModel ArtistsVm => _artistsVm ??= new ArtistsViewModel(_dbService);
        public AlbumsViewModel AlbumsVm => _albumsVm ??= new AlbumsViewModel(_dbService);
        public PlaylistsViewModel PlaylistsVm => _playlistsVm ??= new PlaylistsViewModel(_dbService);
        public EqualizerViewModel EqualizerVm => _equalizerVm ??= new EqualizerViewModel(_audioEngine, _equalizer, _multiOutputService, _settingsService, _dbService);
        public MetadataViewModel MetadataVm => _metadataVm ??= new MetadataViewModel(_dbService);
        public SettingsViewModel SettingsVm => _settingsVm ??= new SettingsViewModel(_settingsService);
        public MultiOutputViewModel MultiOutputVm => _multiOutputVm ??= new MultiOutputViewModel(_multiOutputService, _dbService);
        public KronatlViewModel KronatlVm => _kronatlVm ??= new KronatlViewModel(_kronatlService, _dbService);

        public HomeViewModel HomeVM => HomeVm;
        public LibraryViewModel LibraryVM => LibraryVm;
        public ArtistsViewModel ArtistsVM => ArtistsVm;
        public AlbumsViewModel AlbumsVM => AlbumsVm;
        public PlaylistsViewModel PlaylistsVM => PlaylistsVm;
        public EqualizerViewModel EqualizerVM => EqualizerVm;
        public EqualizerViewModel EqVM => EqualizerVm;
        public MetadataViewModel MetadataVM => MetadataVm;
        public SettingsViewModel SettingsVM => SettingsVm;
        public MultiOutputViewModel MultiOutputVM => MultiOutputVm;
        public KronatlViewModel KronatlVM => KronatlVm;

        public AlbumDetailViewModel? AlbumDetailVM { get; set; }
        public ArtistDetailViewModel? ArtistDetailVM { get; set; }
        public PlaylistDetailViewModel? PlaylistDetailVM { get; set; }

        private readonly Stack<(string ViewName, object? Vm)> _navHistory = new();

        // --- Navigation & Theme ---
        private object? _currentView = "Home";
        public object? CurrentView { get => _currentView; set { _currentView = value; OnPropertyChanged(); } }

        private string _currentSectionTitle = "Inicio";
        public string CurrentSectionTitle { get => _currentSectionTitle; set { _currentSectionTitle = value; OnPropertyChanged(); } }

        private bool _isLightTheme;
        public bool IsLightTheme { get => _isLightTheme; set { if (_isLightTheme != value) { _isLightTheme = value; OnPropertyChanged(); } } }

        // --- Scanning / Toast ---
        private bool _isScanning;
        public bool IsScanning { get => _isScanning; set { _isScanning = value; OnPropertyChanged(); } }

        private string _scanStatusText = string.Empty;
        public string ScanStatusText { get => _scanStatusText; set { _scanStatusText = value; OnPropertyChanged(); } }

        private string _toastMessage = string.Empty;
        public string ToastMessage { get => _toastMessage; private set { _toastMessage = value; OnPropertyChanged(); } }

        private bool _isToastVisible;
        public bool IsToastVisible { get => _isToastVisible; private set { _isToastVisible = value; OnPropertyChanged(); } }

        // --- Player State ---
        private Track? _currentTrack;
        public Track? CurrentTrack
        {
            get => _currentTrack;
            set
            {
                _currentTrack = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasTrack));
                OnPropertyChanged(nameof(CurrentTrackCoverCardUrl));
                OnPropertyChanged(nameof(CurrentTrackCoverHeroUrl));
                OnPropertyChanged(nameof(CurrentTrackCoverBlurUrl));
                UpdateCurrentTrackTechnicalInfo();
                _ = UpdateLikeStateAsync();
                _ = LoadLyricsForCurrentTrackAsync();
                UpdateKaraokeUiProperties();
            }
        }

        public bool HasTrack => CurrentTrack != null;
        public string CurrentTrackCoverCardUrl => CoverImageHelper.GetImageUrl(CurrentTrack?.CoverImagePath, CoverImageSize.Card);
        public string CurrentTrackCoverHeroUrl => CoverImageHelper.GetImageUrl(CurrentTrack?.CoverImagePath, CoverImageSize.Hero);
        public string CurrentTrackCoverBlurUrl => CoverImageHelper.GetImageUrl(CurrentTrack?.CoverImagePath, CoverImageSize.Blur);

        private bool _isPlaying;
        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                if (_isPlaying != value)
                {
                    _isPlaying = value;
                    OnPropertyChanged();
                    UpdateAndroidForegroundService();
                }
            }
        }

        private double _currentPositionSeconds;
        public double CurrentPositionSeconds
        {
            get => _currentPositionSeconds;
            set
            {
                int prevSec = (int)_currentPositionSeconds;
                _currentPositionSeconds = value;
                OnPropertyChanged();
                if (prevSec != (int)value)
                {
                    OnPropertyChanged(nameof(CurrentPositionFormatted));
                }
            }
        }

        public string CurrentPositionFormatted => TimeSpan.FromSeconds(Math.Max(0, CurrentPositionSeconds)).ToString(@"mm\:ss");

        private double _totalDurationSeconds;
        public double TotalDurationSeconds
        {
            get => _totalDurationSeconds;
            set
            {
                _totalDurationSeconds = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalDurationFormatted));
            }
        }

        public string TotalDurationFormatted => TimeSpan.FromSeconds(Math.Max(0, TotalDurationSeconds)).ToString(@"mm\:ss");

        private float _volume = 0.8f;
        public float Volume
        {
            get => _volume;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                if (Math.Abs(_volume - clamped) > 0.004f)
                {
                    _volume = clamped;
                    _audioEngine.SetVolume(clamped);
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(VolumePercent));
                    OnPropertyChanged(nameof(VolumeGlyph));
                    OnPropertyChanged(nameof(IsMuted));
                    var s = _settingsService.LoadSettings();
                    s.Volume = clamped;
                    _settingsService.SaveSettings(s);
                }
            }
        }

        public int VolumePercent
        {
            get => (int)Math.Round(Volume * 100);
            set => Volume = value / 100f;
        }

        public bool IsMuted => Volume <= 0.005f;
        public string VolumeGlyph => Volume <= 0.005f ? "mute" : (Volume < 0.4f ? "low" : (Volume < 0.75f ? "mid" : "high"));

        private bool _isShuffle;
        public bool IsShuffle { get => _isShuffle; set { _isShuffle = value; OnPropertyChanged(); } }

        private bool _isRepeat;
        public bool IsRepeat { get => _isRepeat; set { _isRepeat = value; OnPropertyChanged(); } }

        private bool _isHarmonicAutomix;
        public bool IsHarmonicAutomix
        {
            get => _isHarmonicAutomix;
            set
            {
                if (_isHarmonicAutomix != value)
                {
                    _isHarmonicAutomix = value;
                    _audioEngine.HarmonicAutomixEnabled = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HarmonicAutomixTooltip));

                    var settings = _settingsService.LoadSettings();
                    settings.HarmonicAutomixEnabled = value;
                    _settingsService.SaveSettings(settings);

                    if (value && CurrentTrack != null && CurrentQueue.Count > CurrentQueueIndex + 2)
                    {
                        var cur = CurrentTrack;
                        int start = CurrentQueueIndex + 1;
                        var tail = CurrentQueue.Skip(start).ToList();
                        _ = Task.Run(() =>
                        {
                            var sorted = HarmonicAnalysisHelper.SortUpcomingQueueHarmonically(cur, tail);
                            RunOnUIThread(() =>
                            {
                                if (!IsHarmonicAutomix || !IsSameTrackReference(CurrentTrack, cur)) return;
                                for (int k = 0; k < sorted.Count && start + k < CurrentQueue.Count; k++)
                                {
                                    CurrentQueue[start + k] = sorted[k];
                                }
                            });
                        });
                    }
                    ShowToast(value ? "Automix Armónico Activado" : "Automix Armónico Desactivado");
                }
            }
        }

        public string HarmonicAutomixTooltip => IsHarmonicAutomix
            ? "Automix Armónico Activo: orden Camelot, crossfade BPM y flujo continuo"
            : "Activar Automix Armónico (Camelot × BPM)";

        private bool _isSpectrumAnalyzerEnabled = true;
        public bool IsSpectrumAnalyzerEnabled
        {
            get => _isSpectrumAnalyzerEnabled;
            set
            {
                if (_isSpectrumAnalyzerEnabled != value)
                {
                    _isSpectrumAnalyzerEnabled = value;
                    OnPropertyChanged();
                }
            }
        }

        // --- Overlays & Center NowPlaying Modes ---
        private bool _isNowPlayingExpanded;
        public bool IsNowPlayingExpanded
        {
            get => _isNowPlayingExpanded;
            set
            {
                _isNowPlayingExpanded = value;
                OnPropertyChanged();
            }
        }

        private bool _isMiniPlayerMode;
        public bool IsMiniPlayerMode { get => _isMiniPlayerMode; set { _isMiniPlayerMode = value; OnPropertyChanged(); } }

        private bool _isLyricsVisible;
        public bool IsLyricsVisible
        {
            get => _isLyricsVisible;
            set
            {
                if (_isLyricsVisible != value)
                {
                    _isLyricsVisible = value;
                    if (value && _isConstellationVisible)
                    {
                        _isConstellationVisible = false;
                        OnPropertyChanged(nameof(IsConstellationVisible));
                    }
                    OnPropertyChanged();
                    UpdateActiveLyric();
                }
            }
        }

        private bool _isConstellationVisible;
        public bool IsConstellationVisible
        {
            get => _isConstellationVisible;
            set
            {
                if (_isConstellationVisible != value)
                {
                    _isConstellationVisible = value;
                    if (value && _isLyricsVisible)
                    {
                        _isLyricsVisible = false;
                        OnPropertyChanged(nameof(IsLyricsVisible));
                    }
                    OnPropertyChanged();
                }
            }
        }

        private bool _isNowPlayingQueueVisible;
        public bool IsNowPlayingQueueVisible { get => _isNowPlayingQueueVisible; set { _isNowPlayingQueueVisible = value; OnPropertyChanged(); } }

        private bool _isCurrentTrackLiked;
        public bool IsCurrentTrackLiked { get => _isCurrentTrackLiked; set { _isCurrentTrackLiked = value; OnPropertyChanged(); } }

        // --- Karaoke (On-Device MDX-Net ONNX + Instant Mid/Side DSP) ---
        private bool _isKaraokeActive;
        private bool _isKaraokeProcessing;
        private int _karaokeProgressPercent;
        private string _karaokeStatusText = string.Empty;

        public bool IsKaraokeActive
        {
            get => _isKaraokeActive;
            private set
            {
                if (_isKaraokeActive != value)
                {
                    _isKaraokeActive = value;
                    _audioEngine.IsKaraokeMode = value;
                    OnPropertyChanged();
                    UpdateKaraokeUiProperties();
                }
            }
        }

        public bool IsKaraokeProcessing
        {
            get => _isKaraokeProcessing;
            private set
            {
                if (_isKaraokeProcessing != value)
                {
                    _isKaraokeProcessing = value;
                    OnPropertyChanged();
                    UpdateKaraokeUiProperties();
                }
            }
        }

        public int KaraokeProgressPercent
        {
            get => _karaokeProgressPercent;
            private set
            {
                _karaokeProgressPercent = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(KaraokeButtonText));
            }
        }

        public string KaraokeStatusText { get => _karaokeStatusText; private set { _karaokeStatusText = value; OnPropertyChanged(); } }

        public bool IsInstantDspKaraoke => _audioEngine.InstantDspKaraokeEnabled && IsKaraokeActive;

        public string KaraokeButtonText
        {
            get
            {
                if (IsKaraokeProcessing)
                    return KaraokeProgressPercent > 0 ? $"Separando IA ({KaraokeProgressPercent}%)" : "Preparando IA...";
                if (IsKaraokeActive)
                    return _audioEngine.InstantDspKaraokeEnabled ? "Karaoke DSP (Activo)" : "Karaoke IA (Activo)";
                if (KaraokeService.IsTrackReady(CurrentTrack))
                    return "Modo Karaoke IA (Listo)";
                return "Modo Karaoke";
            }
        }

        public bool IsTrackKaraokeReady => KaraokeService.IsTrackReady(CurrentTrack);

        private void UpdateKaraokeUiProperties()
        {
            OnPropertyChanged(nameof(KaraokeButtonText));
            OnPropertyChanged(nameof(IsTrackKaraokeReady));
            OnPropertyChanged(nameof(IsInstantDspKaraoke));
        }

        // --- Lyrics ---
        public ObservableCollection<LrcLine> CurrentLyricsLines { get; } = new();
        public bool HasLyrics => CurrentLyricsLines.Count > 0;
        public int ActiveLyricIndex => _activeLyricIndex;

        // --- Technical Audio Badges ---
        private bool _showAudioTechnicalInfo;
        public bool ShowAudioTechnicalInfo
        {
            get => _showAudioTechnicalInfo;
            set
            {
                if (_showAudioTechnicalInfo != value)
                {
                    _showAudioTechnicalInfo = value;
                    OnPropertyChanged();
                    if (value && CurrentTrack != null) UpdateCurrentTrackTechnicalInfo();
                }
            }
        }

        private string _currentTrackAudioFormat = string.Empty;
        public string CurrentTrackAudioFormat { get => _currentTrackAudioFormat; set { _currentTrackAudioFormat = value; OnPropertyChanged(); } }

        private string _currentTrackBitDepth = string.Empty;
        public string CurrentTrackBitDepth { get => _currentTrackBitDepth; set { _currentTrackBitDepth = value; OnPropertyChanged(); } }

        private string _currentTrackBitrate = string.Empty;
        public string CurrentTrackBitrate { get => _currentTrackBitrate; set { _currentTrackBitrate = value; OnPropertyChanged(); } }

        private string _currentTrackDynamicRange = string.Empty;
        public string CurrentTrackDynamicRange { get => _currentTrackDynamicRange; set { _currentTrackDynamicRange = value; OnPropertyChanged(); } }

        public void UpdateCurrentTrackTechnicalInfo()
        {
            if (CurrentTrack == null)
            {
                CurrentTrackAudioFormat = string.Empty;
                CurrentTrackBitDepth = string.Empty;
                CurrentTrackBitrate = string.Empty;
                CurrentTrackDynamicRange = string.Empty;
                return;
            }

            AudioTechnicalInfoHelper.EnsureTrackTechnicalInfo(CurrentTrack);
            CurrentTrackAudioFormat = AudioTechnicalInfoHelper.FormatFormat(CurrentTrack.AudioFormat);
            CurrentTrackBitDepth = AudioTechnicalInfoHelper.FormatBits(CurrentTrack.BitsPerSample);
            CurrentTrackBitrate = AudioTechnicalInfoHelper.FormatBitrate(CurrentTrack.Bitrate);
            CurrentTrackDynamicRange = AudioTechnicalInfoHelper.FormatDecibels(CurrentTrack.BaseDecibels);
        }

        // --- Modals & Global Lists ---
        private bool _isMetadataEditorOpen;
        public bool IsMetadataEditorOpen { get => _isMetadataEditorOpen; set { _isMetadataEditorOpen = value; OnPropertyChanged(); } }

        private bool _isSettingsOpen;
        public bool IsSettingsOpen { get => _isSettingsOpen; set { _isSettingsOpen = value; OnPropertyChanged(); } }

        private bool _isTrackMenuOpen;
        public bool IsTrackMenuOpen { get => _isTrackMenuOpen; set { _isTrackMenuOpen = value; OnPropertyChanged(); } }

        private Track? _selectedMenuTrack;
        public Track? SelectedMenuTrack { get => _selectedMenuTrack; set { _selectedMenuTrack = value; OnPropertyChanged(); } }

        private bool _isAddToPlaylistOpen;
        public bool IsAddToPlaylistOpen { get => _isAddToPlaylistOpen; set { _isAddToPlaylistOpen = value; OnPropertyChanged(); } }

        public List<Track> TracksToAddToPlaylist { get; set; } = new();

        private bool _isCreatePlaylistOpen;
        public bool IsCreatePlaylistOpen { get => _isCreatePlaylistOpen; set { _isCreatePlaylistOpen = value; OnPropertyChanged(); } }

        private KronatlSeason? _activeCodexSeason;
        public KronatlSeason? ActiveCodexSeason { get => _activeCodexSeason; set { _activeCodexSeason = value; OnPropertyChanged(); } }

        private bool _isCodexOpen;
        public bool IsCodexOpen { get => _isCodexOpen; set { _isCodexOpen = value; OnPropertyChanged(); } }

        public ObservableCollection<Track> CurrentQueue { get; set; } = new();
        private int _currentQueueIndex = -1;
        public int CurrentQueueIndex { get => _currentQueueIndex; set { _currentQueueIndex = value; OnPropertyChanged(); OnPropertyChanged(nameof(QueueCountText)); } }
        public string QueueCountText => $"COLA ({CurrentQueue.Count})";

        public ObservableCollection<Playlist> GlobalPlaylists { get; } = new();

        // --- Events ---
        public event EventHandler<int>? LyricLineChanged;
        public event EventHandler? DataRefreshed;

        public void NotifyAllDataChanged()
        {
            RunOnUIThread(() => DataRefreshed?.Invoke(this, EventArgs.Empty));
        }

        // --- Commands ---
        public ICommand NavigateHomeCommand { get; }
        public ICommand NavigateSongsCommand { get; }
        public ICommand NavigateArtistsCommand { get; }
        public ICommand NavigateAlbumsCommand { get; }
        public ICommand NavigatePlaylistsCommand { get; }
        public ICommand NavigateEqualizerCommand { get; }
        public ICommand NavigateMultiOutputCommand { get; }
        public ICommand NavigateKronatlCommand { get; }

        public ICommand PlayPauseCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand ToggleShuffleCommand { get; }
        public ICommand ToggleRepeatCommand { get; }
        public ICommand ToggleHarmonicAutomixCommand { get; }
        public ICommand ToggleMuteCommand { get; }
        public ICommand LikeTrackCommand { get; }
        public ICommand OpenNowPlayingCommand { get; }
        public ICommand CloseNowPlayingCommand { get; }
        public ICommand ToggleLyricsCommand { get; }
        public ICommand ToggleConstellationCommand { get; }
        public ICommand ToggleNowPlayingQueueCommand { get; }
        public ICommand ToggleKaraokeCommand { get; }

        private float _preMuteVolume = 0.8f;

        public MainViewModel()
        {
            _instance = this;
            _dbService = new DatabaseService();
            _libService = new LibraryService(_dbService);
            _settingsService = new SettingsService();
            _kronatlService = new KronatlService(_dbService);
            _equalizer = new MobileEqualizer();
            _multiOutputService = new MultiOutputDeviceService(_equalizer, _dbService);
            _audioEngine = new MobileAudioEngine(_equalizer, _multiOutputService);

            var initialSettings = _settingsService.LoadSettings();
            _volume = Math.Clamp(initialSettings.Volume, 0f, 1f);
            _isLightTheme = !initialSettings.IsDarkMode;
            _showAudioTechnicalInfo = initialSettings.ShowAudioTechnicalInfo;
            _isSpectrumAnalyzerEnabled = initialSettings.SpectrumAnalyzerEnabled;
            _isHarmonicAutomix = initialSettings.HarmonicAutomixEnabled;

            _audioEngine.SetVolume(_volume);
            _audioEngine.CrossfadeEnabled = initialSettings.CrossfadeEnabled;
            _audioEngine.CrossfadeDurationSeconds = Math.Clamp(initialSettings.CrossfadeDurationSeconds, 1, 10);
            _audioEngine.StemMorphCrossfadeEnabled = initialSettings.StemMorphCrossfadeEnabled;
            _audioEngine.VolumeNormalizationEnabled = initialSettings.VolumeNormalizationEnabled;
            _audioEngine.HarmonicAutomixEnabled = initialSettings.HarmonicAutomixEnabled;
            _audioEngine.WasapiExclusiveEnabled = initialSettings.WasapiExclusiveEnabled;

            _ = _multiOutputService.LoadDeviceEqProfilesAsync();

            var dispatcher = Application.Current?.Dispatcher;
            _timer = dispatcher != null ? dispatcher.CreateTimer() : new FallbackTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(220);
            _timer.IsRepeating = true;
            _timer.Tick += (s, e) =>
            {
                if (_audioEngine.IsPlaying && Volatile.Read(ref _suppressSeekDepth) == 0)
                {
                    CurrentPositionSeconds = _audioEngine.CurrentPosition.TotalSeconds;
                    var dur = _audioEngine.TotalDuration.TotalSeconds;
                    if (dur > 0) TotalDurationSeconds = dur;

                    if (IsLyricsVisible && CurrentLyricsLines.Count > 0)
                    {
                        UpdateActiveLyric();
                    }
                }
            };

            _audioEngine.PlaybackStateChanged += (s, e) => RunOnUIThread(() =>
            {
                IsPlaying = _audioEngine.IsPlaying;
                if (IsPlaying) _timer.Start();
                else _timer.Stop();
                UpdateAndroidForegroundService();
            });

            _audioEngine.TrackEnded += (s, e) => RunOnUIThread(async () =>
            {
                if (IsRepeat && CurrentTrack != null)
                {
                    await PlayTrackAsync(CurrentTrack);
                }
                else
                {
                    await PlayNextAsync();
                }
            });

            _audioEngine.TrackCrossfadeTriggered += (s, e) => RunOnUIThread(async () =>
            {
                if (IsRepeat && CurrentTrack != null)
                {
                    await PlayTrackAsync(CurrentTrack, isCrossfade: true);
                }
                else
                {
                    await PlayNextAsync(isCrossfade: true);
                }
            });

            KaraokeService.TrackKaraokeReady += (s, track) => RunOnUIThread(() =>
            {
                if (IsSameTrackReference(CurrentTrack, track))
                {
                    UpdateKaraokeUiProperties();
                }
            });

            NavigateHomeCommand = new RelayCommand(NavigateHome);
            NavigateSongsCommand = new RelayCommand(NavigateSongs);
            NavigateArtistsCommand = new RelayCommand(NavigateToArtists);
            NavigateAlbumsCommand = new RelayCommand(NavigateToAlbums);
            NavigatePlaylistsCommand = new RelayCommand(NavigateToPlaylists);
            NavigateEqualizerCommand = new RelayCommand(NavigateEqualizer);
            NavigateMultiOutputCommand = new RelayCommand(NavigateMultiOutput);
            NavigateKronatlCommand = new RelayCommand(NavigateKronatl);

            PlayPauseCommand = new RelayCommand(async () =>
            {
                if (CurrentTrack == null) return;
                if (IsPlaying)
                {
                    await _audioEngine.PauseAsync();
                    IsPlaying = false;
                    _timer.Stop();
                }
                else
                {
                    await _audioEngine.PlayAsync();
                    IsPlaying = true;
                    _timer.Start();
                }
            });

            NextCommand = new RelayCommand(async () => await PlayNextAsync());
            PreviousCommand = new RelayCommand(async () => await PlayPreviousAsync());
            ToggleShuffleCommand = new RelayCommand(() => IsShuffle = !IsShuffle);
            ToggleRepeatCommand = new RelayCommand(() => IsRepeat = !IsRepeat);
            ToggleHarmonicAutomixCommand = new RelayCommand(() => IsHarmonicAutomix = !IsHarmonicAutomix);

            ToggleMuteCommand = new RelayCommand(() =>
            {
                if (Volume > 0.01f)
                {
                    _preMuteVolume = Volume;
                    Volume = 0f;
                }
                else
                {
                    Volume = _preMuteVolume > 0.05f ? _preMuteVolume : 0.8f;
                }
            });

            LikeTrackCommand = new RelayCommand(async trackObj =>
            {
                var target = trackObj as Track ?? CurrentTrack;
                if (target == null) return;
                bool isLiked = await _dbService.IsTrackInPlaylistAsync("Yollotl", target);
                if (isLiked) await _dbService.RemoveTrackFromPlaylistAsync("Yollotl", target);
                else await _dbService.AddTrackToPlaylistAsync("Yollotl", target);

                if (IsSameTrackReference(CurrentTrack, target)) await UpdateLikeStateAsync();
                await SyncPlaylistStatsAsync("Yollotl");
            });

            OpenNowPlayingCommand = new RelayCommand(() =>
            {
                IsNowPlayingQueueVisible = false;
                IsNowPlayingExpanded = true;
            });
            CloseNowPlayingCommand = new RelayCommand(() => IsNowPlayingExpanded = false);
            ToggleLyricsCommand = new RelayCommand(() => IsLyricsVisible = !IsLyricsVisible);
            ToggleConstellationCommand = new RelayCommand(() => IsConstellationVisible = !IsConstellationVisible);
            ToggleNowPlayingQueueCommand = new RelayCommand(() => IsNowPlayingQueueVisible = !IsNowPlayingQueueVisible);
            ToggleKaraokeCommand = new RelayCommand(async () => await ToggleKaraokeAsync());

            _ = InitializeBackgroundStartupAsync(initialSettings);
        }

        private static bool HasAudioReadPermission()
        {
#if ANDROID
            try
            {
                var ctx = global::Android.App.Application.Context;
                string perm = OperatingSystem.IsAndroidVersionAtLeast(33)
                    ? global::Android.Manifest.Permission.ReadMediaAudio
                    : global::Android.Manifest.Permission.ReadExternalStorage;
                return AndroidX.Core.Content.ContextCompat.CheckSelfPermission(ctx, perm)
                       == global::Android.Content.PM.Permission.Granted;
            }
            catch { return true; }
#else
            return true;
#endif
        }

        private bool _hasAllFilesAccess = true;
        public bool HasAllFilesAccess
        {
            get => _hasAllFilesAccess;
            private set { if (_hasAllFilesAccess != value) { _hasAllFilesAccess = value; OnPropertyChanged(); } }
        }

        public void RefreshStoragePermissionState()
        {
#if ANDROID
            HasAllFilesAccess = MainActivity.HasAllFilesAccessPermission();
#else
            HasAllFilesAccess = true;
#endif
        }

        public void RequestAllFilesAccessPermission()
        {
#if ANDROID
            MainActivity.Current?.OpenAllFilesAccessSettings();
#endif
        }

        private async Task InitializeBackgroundStartupAsync(AppSettings initialSettings)
        {
            RefreshStoragePermissionState();
            await LoadGlobalPlaylistsAsync();
            var tracks = await _dbService.GetAllTracksAsync();
            if (tracks.Count == 0 && HasAudioReadPermission())
            {
                await ScanLibraryFolderAsync(initialSettings.MusicFolderPath);
                tracks = await _dbService.GetAllTracksAsync();
            }

            if (tracks.Count > 0)
            {
                await _kronatlService.EnsureHistorySeededAsync(tracks);
                _kronatlDirty = true;
                _ = HomeVm.RefreshKronatlBannerAsync(tracks);

                // Pre-warm all section ViewModels in background right after boot so first tab taps have zero pause
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(120);
                        await LibraryVm.LoadLibraryAsync();
                        await AlbumsVm.LoadAlbumsAsync();
                        await ArtistsVm.LoadArtistsAsync();
                        await PlaylistsVm.LoadPlaylistsAsync();
                        _ = EqualizerVm;
                        _ = MultiOutputVm;
                        await KronatlVm.LoadSeasonsAsync(silent: true);
                        _kronatlDirty = false;
                    }
                    catch { }
                });

                HarmonicAnalysisHelper.EnqueueTracksForAnalysis(tracks, _dbService, updated =>
                {
                    RunOnUIThread(() => _libraryVm?.UpdateTrackInRealTime(updated));
                });
            }
        }

        public void ShowToast(string message, int durationMs = 2600)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            RunOnUIThread(() =>
            {
                try { _toastCts?.Cancel(); _toastCts?.Dispose(); } catch { }
                _toastCts = new CancellationTokenSource();
                var token = _toastCts.Token;

                ToastMessage = message;
                IsToastVisible = true;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(durationMs, token);
                        if (!token.IsCancellationRequested)
                        {
                            RunOnUIThread(() => IsToastVisible = false);
                        }
                    }
                    catch { }
                }, token);
            });
        }

        // --- Navigation ---
        public void NavigateHome()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Inicio";
            CurrentView = "Home";
        }

        public void NavigateSongs()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Canciones";
            CurrentView = "Songs";
        }

        public void NavigateEqualizer()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Ecualizador";
            CurrentView = "Equalizer";
        }

        public void NavigateMultiOutput()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Salidas de Audio";
            CurrentView = "MultiOutput";
            long now = Environment.TickCount64;
            if (_multiOutputService.Devices.Count == 0 || now - _lastMultiOutputRefreshMs > 3500)
            {
                _lastMultiOutputRefreshMs = now;
                _ = _multiOutputService.RefreshDevicesAsync();
            }
        }

        public void NavigateKronatl()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Kronatl";
            CurrentView = "Kronatl";
            if (_kronatlDirty || KronatlVm.Seasons.Count == 0)
            {
                _kronatlDirty = false;
                _ = KronatlVm.LoadSeasonsAsync(silent: KronatlVm.Seasons.Count > 0);
            }
        }

        public void NavigateToAlbums()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Álbumes";
            CurrentView = "Albums";
        }

        public void NavigateToArtists()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Artistas";
            CurrentView = "Artists";
        }

        public void NavigateToPlaylists()
        {
            IsNowPlayingExpanded = false;
            CurrentSectionTitle = "Playlists";
            CurrentView = "Playlists";
        }

        public void NavigateToAlbum(string albumTitle, string? artistName = null)
        {
            IsNowPlayingExpanded = false;
            OpenAlbumDetail(new AlbumItem { Title = albumTitle, Artist = artistName ?? string.Empty });
        }

        public void NavigateToArtist(string artistName)
        {
            IsNowPlayingExpanded = false;
            OpenArtistDetail(new ArtistItem { Name = artistName });
        }

        public void NavigateToPlaylist(Playlist playlist)
        {
            IsNowPlayingExpanded = false;
            OpenPlaylistDetail(playlist);
        }

        public void OpenAlbumDetail(AlbumItem album)
        {
            _navHistory.Push((CurrentView?.ToString() ?? "Albums", CurrentView));
            AlbumDetailVM = new AlbumDetailViewModel(_dbService, album.Title, album.Artist);
            CurrentSectionTitle = album.Title;
            CurrentView = "AlbumDetail";
        }

        public void OpenArtistDetail(ArtistItem artist)
        {
            _navHistory.Push((CurrentView?.ToString() ?? "Artists", CurrentView));
            ArtistDetailVM = new ArtistDetailViewModel(_dbService, artist.Name);
            CurrentSectionTitle = artist.Name;
            CurrentView = "ArtistDetail";
        }

        public void OpenPlaylistDetail(Playlist playlist)
        {
            _navHistory.Push((CurrentView?.ToString() ?? "Playlists", CurrentView));
            PlaylistDetailVM = new PlaylistDetailViewModel(_dbService, playlist);
            CurrentSectionTitle = playlist.Name;
            CurrentView = "PlaylistDetail";
        }

        public void GoBack()
        {
            if (_navHistory.Count > 0)
            {
                var prev = _navHistory.Pop();
                CurrentView = prev.ViewName;
                CurrentSectionTitle = prev.ViewName;
            }
            else
            {
                NavigateHome();
            }
        }

        public void OpenKronatlCodex(KronatlSeason season)
        {
            if (season == null) return;
            ActiveCodexSeason = season;
            IsCodexOpen = true;
        }

        public async void OpenKronatlCodexByPlaylistName(string playlistName)
        {
            if (string.IsNullOrWhiteSpace(playlistName)) return;
            if (KronatlVm.Seasons.Count == 0)
            {
                await KronatlVm.LoadSeasonsAsync();
            }
            var match = KronatlVm.Seasons.FirstOrDefault(s => s.PlaylistName.Equals(playlistName, StringComparison.OrdinalIgnoreCase));
            if (match != null) OpenKronatlCodex(match);
            else NavigateKronatl();
        }

        public void CloseKronatlCodex()
        {
            IsCodexOpen = false;
        }

        public void PromptAddMultipleTracksToPlaylist(List<Track> tracks)
        {
            TracksToAddToPlaylist = tracks;
            IsAddToPlaylistOpen = true;
        }

        public void OpenMetadataForTrack(Track? track)
        {
            var target = track ?? CurrentTrack;
            _ = MetadataVm.LoadLibraryAsync(target);
            IsMetadataEditorOpen = true;
        }

        // --- Spectrum & Constellation ---
        public float[] GetLatestSpectrumBands()
        {
            if (!IsSpectrumAnalyzerEnabled || !IsPlaying)
            {
                Array.Clear(_spectrumBands, 0, _spectrumBands.Length);
                return _spectrumBands;
            }
            _audioEngine.GetSpectrumBands(_spectrumBands);
            return _spectrumBands;
        }

        public List<ConstellationStarDto> GetConstellationNodes()
        {
            var sourceTracks = LibraryVm.AllTracks.Count > 0
                ? LibraryVm.AllTracks.ToList()
                : CurrentQueue.ToList();

            var valid = sourceTracks
                .Where(t => !string.IsNullOrEmpty(t.FilePath) && (t.Bpm > 0 || !string.IsNullOrEmpty(t.CamelotKey)))
                .ToList();

            if (CurrentTrack != null && valid.All(t => !IsSameTrackReference(t, CurrentTrack)))
            {
                valid.Insert(0, CurrentTrack);
            }

            if (valid.Count > 180)
            {
                valid = valid
                    .OrderByDescending(t => IsSameTrackReference(t, CurrentTrack!))
                    .ThenByDescending(t => t.PlayCount)
                    .Take(180)
                    .ToList();
            }

            var routeStepByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _constellationRoute.Count; i++)
            {
                routeStepByPath[_constellationRoute[i].FilePath] = i + 1;
            }

            const double minBpm = 68.0;
            const double maxBpm = 172.0;
            const double minR = 0.085;
            const double maxR = 0.415;

            var nodes = new List<ConstellationStarDto>(valid.Count);
            foreach (var t in valid)
            {
                double effBpm = t.Bpm > 0 ? Math.Clamp(t.Bpm, 60, 190) : 120.0;
                if (!HarmonicAnalysisHelper.TryParseCamelot(t.CamelotKey, out int num, out char letter))
                {
                    num = 8;
                    letter = 'A';
                }

                string normCam = $"{num}{letter}";
                uint hCode = (uint)(t.FilePath?.GetHashCode() ?? t.Id);
                double jitterDeg = ((hCode % 19) - 9) * 0.95;
                double sectorOffset = letter == 'A' ? -4.5 : 4.5;
                double angle = ((num % 12) * 30.0 + sectorOffset + jitterDeg - 90.0) * Math.PI / 180.0;

                double bpmNorm = Math.Clamp((effBpm - minBpm) / (maxBpm - minBpm), 0.04, 0.98);
                double ringBias = letter == 'A' ? -0.04 : 0.04;
                double r = minR + Math.Clamp(bpmNorm + ringBias, 0.02, 1.0) * (maxR - minR);

                bool isCur = IsSameTrackReference(CurrentTrack, t);
                routeStepByPath.TryGetValue(t.FilePath, out int step);

                nodes.Add(new ConstellationStarDto
                {
                    FilePath = t.FilePath,
                    Title = t.Title ?? "Sin título",
                    Artist = t.Artist ?? "Artista desconocido",
                    Bpm = effBpm,
                    CamelotKey = normCam,
                    CamelotNumber = num,
                    CamelotLetter = letter,
                    FillHex = CamelotColorConverter.GetHexColor(normCam),
                    FgHex = CamelotColorConverter.GetForegroundHex(normCam),
                    NormX = 0.50 + Math.Cos(angle) * r,
                    NormY = 0.50 + Math.Sin(angle) * r,
                    Radius = Math.Clamp(4.5 + Math.Log10(t.PlayCount + 1) * 3.0, 4.5, 9.5),
                    IsCurrent = isCur,
                    RouteStep = step,
                    PlayCount = t.PlayCount,
                    Track = t
                });
            }

            return nodes;
        }

        public void ToggleStarInConstellationRoute(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            int idx = _constellationRoute.FindIndex(t => t.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _constellationRoute.RemoveAt(idx);
            }
            else
            {
                var track = LibraryVm.AllTracks.FirstOrDefault(t => t.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase))
                            ?? CurrentQueue.FirstOrDefault(t => t.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase));
                if (track != null) _constellationRoute.Add(track);
            }
            OnPropertyChanged(nameof(ConstellationRouteCount));
        }

        public void ClearConstellationRoute()
        {
            _constellationRoute.Clear();
            OnPropertyChanged(nameof(ConstellationRouteCount));
        }

        public int ConstellationRouteCount => _constellationRoute.Count;

        public List<ConstellationStarDto> GetConstellationRouteStars()
        {
            var allNodes = GetConstellationNodes()
                .GroupBy(n => n.FilePath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var list = new List<ConstellationStarDto>();
            foreach (var rt in _constellationRoute)
            {
                if (allNodes.TryGetValue(rt.FilePath, out var dto)) list.Add(dto);
            }
            return list;
        }

        public void BuildAutoConstellationRoute(int mode)
        {
            var nodes = GetConstellationNodes();
            if (nodes.Count < 2) return;

            var anchor = _constellationRoute.Count > 0
                ? nodes.FirstOrDefault(n => n.FilePath.Equals(_constellationRoute[^1].FilePath, StringComparison.OrdinalIgnoreCase))
                : nodes.FirstOrDefault(n => n.IsCurrent);
            anchor ??= nodes[0];

            var route = new List<ConstellationStarDto> { anchor };
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { anchor.FilePath };

            for (int step = 0; step < 7; step++)
            {
                var prev = route[^1];
                ConstellationStarDto? best = null;
                double bestScore = double.MaxValue;

                foreach (var candidate in nodes)
                {
                    if (used.Contains(candidate.FilePath)) continue;
                    double score = ComputeConstellationTransitionCost(prev, candidate, mode);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }
                }

                if (best == null) break;
                route.Add(best);
                used.Add(best.FilePath);
            }

            _constellationRoute.Clear();
            foreach (var s in route) _constellationRoute.Add(s.Track);
            OnPropertyChanged(nameof(ConstellationRouteCount));

            string modeName = mode > 0 ? "+ Energía" : (mode < 0 ? "- Energía" : "Flujo Armónico");
            ShowToast($"Ruta \"{modeName}\" trazada ({_constellationRoute.Count} pistas)");
        }

        private static double ComputeConstellationTransitionCost(ConstellationStarDto from, ConstellationStarDto to, int mode)
        {
            int diffClock = (to.CamelotNumber - from.CamelotNumber + 12) % 12;
            bool sameLetter = to.CamelotLetter == from.CamelotLetter;
            double bpmDelta = to.Bpm - from.Bpm;
            double bpmAbsRatio = Math.Abs(bpmDelta) / Math.Max(60.0, from.Bpm);

            if (mode > 0)
            {
                double keyCost = (diffClock == 1 && sameLetter) ? 0.0
                               : (diffClock == 2 && sameLetter) ? 0.6
                               : (diffClock == 0 && !sameLetter && to.CamelotLetter == 'B') ? 1.2
                               : (diffClock == 0 && sameLetter) ? 3.5
                               : 12.0 + Math.Min(diffClock, 12 - diffClock);

                double bpmCost = bpmDelta >= 0 && bpmDelta <= 14 ? bpmDelta * 0.15
                               : bpmDelta > 14 ? 4.0 + bpmDelta * 0.25
                               : 6.0 + Math.Abs(bpmDelta) * 0.4;
                return keyCost + bpmCost;
            }
            if (mode < 0)
            {
                double keyCost = (diffClock == 11 && sameLetter) ? 0.0
                               : (diffClock == 0 && !sameLetter && to.CamelotLetter == 'A') ? 1.0
                               : (diffClock == 10 && sameLetter) ? 2.0
                               : (diffClock == 0 && sameLetter) ? 3.0
                               : 12.0 + Math.Min(diffClock, 12 - diffClock);

                double bpmCost = bpmDelta <= 0 && bpmDelta >= -14 ? Math.Abs(bpmDelta) * 0.15
                               : bpmDelta < -14 ? 4.0 + Math.Abs(bpmDelta) * 0.25
                               : 6.0 + bpmDelta * 0.4;
                return keyCost + bpmCost;
            }

            int minCirc = Math.Min(diffClock, 12 - diffClock);
            double smoothKeyCost = (diffClock == 0 && sameLetter) ? 0.0
                                 : (diffClock == 0 && !sameLetter) ? 0.8
                                 : (minCirc == 1 && sameLetter) ? 1.0
                                 : 6.0 + minCirc * 2.5;
            return smoothKeyCost + bpmAbsRatio * 18.0;
        }

        public static string DescribeConstellationCompatibility(ConstellationStarDto anchor, ConstellationStarDto target, out bool isHarmonic)
        {
            if (anchor.CamelotNumber == target.CamelotNumber && anchor.CamelotLetter == target.CamelotLetter)
            {
                isHarmonic = true;
                return $"Armonía Exacta ({(target.Bpm - anchor.Bpm >= 0 ? "+" : "")}{target.Bpm - anchor.Bpm:0} BPM)";
            }
            if (anchor.CamelotNumber == target.CamelotNumber && anchor.CamelotLetter != target.CamelotLetter)
            {
                isHarmonic = true;
                return $"Relativa Mayor/Menor ({(target.Bpm - anchor.Bpm >= 0 ? "+" : "")}{target.Bpm - anchor.Bpm:0} BPM)";
            }
            int diff = (target.CamelotNumber - anchor.CamelotNumber + 12) % 12;
            if (anchor.CamelotLetter == target.CamelotLetter && (diff == 1 || diff == 11))
            {
                isHarmonic = true;
                return diff == 1 ? "+1 Impulso Camelot" : "-1 Transición Suave";
            }
            if (anchor.CamelotLetter == target.CamelotLetter && diff == 2)
            {
                isHarmonic = true;
                return "+2 Salto de Energía";
            }
            isHarmonic = false;
            return $"Cruce Creativo ({(target.Bpm - anchor.Bpm >= 0 ? "+" : "")}{target.Bpm - anchor.Bpm:0} BPM)";
        }

        public async Task ApplyConstellationRouteAsync()
        {
            if (_constellationRoute.Count == 0)
            {
                ShowToast("Toca o arrastra estrellas para trazar una ruta primero.");
                return;
            }

            var chosen = _constellationRoute.ToList();
            IsHarmonicAutomix = true;
            await PlayTrackAsync(chosen[0], chosen);
            ShowToast($"Ruta armónica aplicada a la cola ({chosen.Count} pistas)");
        }

        // --- Karaoke Toggle (MDX-Net AI .kinst + Instant Mid/Side DSP) ---
        public async Task ToggleKaraokeAsync()
        {
            var track = CurrentTrack;
            if (track == null || string.IsNullOrEmpty(track.FilePath)) return;

            if (IsKaraokeActive)
            {
                _karaokeCts?.Cancel();
                IsKaraokeProcessing = false;
                _audioEngine.InstantDspKaraokeEnabled = false;
                IsKaraokeActive = false;
                await _audioEngine.SwitchStreamPreservingPositionAsync(track.FilePath);
                ShowToast("Modo original restaurado");
                return;
            }

            if (IsKaraokeProcessing)
            {
                _karaokeCts?.Cancel();
                IsKaraokeProcessing = false;
                _audioEngine.InstantDspKaraokeEnabled = false;
                IsKaraokeActive = false;
                ShowToast("Separación IA cancelada");
                return;
            }

            string? readyKinst = KaraokeService.GetInstrumentalPath(track);
            if (!string.IsNullOrEmpty(readyKinst) && File.Exists(readyKinst))
            {
                _audioEngine.InstantDspKaraokeEnabled = false;
                if (await _audioEngine.SwitchStreamPreservingPositionAsync(readyKinst))
                {
                    IsKaraokeActive = true;
                    ShowToast("Karaoke IA activo (Pista instrumental de estudio)");
                    return;
                }
            }

            // Enable real-time Mid/Side DSP immediately while ONNX MDX-Net computes in background!
            _audioEngine.InstantDspKaraokeEnabled = true;
            IsKaraokeActive = true;
            IsKaraokeProcessing = true;
            KaraokeProgressPercent = 2;
            KaraokeStatusText = "Supresión vocal DSP activa mientras IA separa pistas...";
            ShowToast("Karaoke DSP inmediato activo · Procesando pista IA MDX-Net...");

            _karaokeCts = new CancellationTokenSource();
            var ct = _karaokeCts.Token;
            var targetTrack = track;

            var progress = new Progress<int>(pct => RunOnUIThread(() =>
            {
                if (IsSameTrackReference(CurrentTrack, targetTrack)) KaraokeProgressPercent = pct;
            }));

            try
            {
                string? resultPath = await KaraokeService.SeparateTrackAsync(
                    targetTrack,
                    progress,
                    msg => RunOnUIThread(() => KaraokeStatusText = msg),
                    ct);

                if (ct.IsCancellationRequested || !IsSameTrackReference(CurrentTrack, targetTrack))
                    return;

                IsKaraokeProcessing = false;

                if (!string.IsNullOrEmpty(resultPath) && File.Exists(resultPath))
                {
                    _audioEngine.InstantDspKaraokeEnabled = false;
                    await _audioEngine.SwitchStreamPreservingPositionAsync(resultPath);
                    IsKaraokeActive = true;
                    UpdateKaraokeUiProperties();
                    ShowToast("Instrumental IA MDX-Net lista (Cambio perfecto sin cortes)");
                }
                else
                {
                    UpdateKaraokeUiProperties();
                    ShowToast("Modelo IA no disponible: manteniendo filtro vocal DSP en vivo");
                }
            }
            catch (OperationCanceledException)
            {
                IsKaraokeProcessing = false;
            }
            catch
            {
                IsKaraokeProcessing = false;
            }
        }

        // --- Playback Pipeline ---
        public async Task HandleExternalAudioFileAsync(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            try
            {
                using var tfile = TagLib.File.Create(filePath);
                var extTrack = new Track
                {
                    Id = -1,
                    FilePath = filePath,
                    Title = string.IsNullOrWhiteSpace(tfile.Tag.Title) ? Path.GetFileNameWithoutExtension(filePath) : tfile.Tag.Title,
                    Artist = ArtistHelper.GetArtistsFromTag(tfile.Tag),
                    Album = string.IsNullOrWhiteSpace(tfile.Tag.Album) ? "Single" : tfile.Tag.Album,
                    Duration = tfile.Properties.Duration,
                    AudioFormat = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant(),
                    BitsPerSample = tfile.Properties.BitsPerSample > 0 ? tfile.Properties.BitsPerSample : 16,
                    Bitrate = tfile.Properties.AudioBitrate
                };
                await PlayTrackAsync(extTrack, new List<Track> { extTrack }, recordStats: false);
            }
            catch { }
        }

        private void RecordAutomixHistory(Track track)
        {
            if (track == null || string.IsNullOrEmpty(track.FilePath)) return;
            if (_recentAutomixSet.Add(track.FilePath))
            {
                _recentAutomixHistory.Enqueue(track.FilePath);
                while (_recentAutomixHistory.Count > 12)
                {
                    string removed = _recentAutomixHistory.Dequeue();
                    _recentAutomixSet.Remove(removed);
                }
            }
        }

        public async Task PlayTrackAsync(Track track, List<Track>? contextQueue = null, bool isCrossfade = false, bool recordStats = true)
        {
            if (track == null || string.IsNullOrEmpty(track.FilePath)) return;

            if (contextQueue != null)
            {
                CurrentQueue = new ObservableCollection<Track>(contextQueue);
                OnPropertyChanged(nameof(CurrentQueue));
                int idx = -1;
                for (int i = 0; i < CurrentQueue.Count; i++)
                {
                    if (IsSameTrackReference(CurrentQueue[i], track)) { idx = i; break; }
                }
                if (idx < 0)
                {
                    CurrentQueue.Insert(0, track);
                    idx = 0;
                }
                CurrentQueueIndex = idx;
                OnPropertyChanged(nameof(QueueCountText));
            }
            else if (CurrentQueue.Count == 0 || CurrentQueueIndex < 0)
            {
                CurrentQueue = new ObservableCollection<Track> { track };
                OnPropertyChanged(nameof(CurrentQueue));
                CurrentQueueIndex = 0;
                OnPropertyChanged(nameof(QueueCountText));
            }

            CurrentTrack = track;
            RecordAutomixHistory(track);

            double nextBpm = (CurrentQueueIndex >= 0 && CurrentQueueIndex + 1 < CurrentQueue.Count)
                ? CurrentQueue[CurrentQueueIndex + 1].Bpm
                : 0;
            _audioEngine.SetTrackBpmContext(track.Bpm, nextBpm);

            int myPlayGen = Interlocked.Increment(ref _playGeneration);
            Interlocked.Increment(ref _suppressSeekDepth);
            try
            {
                CurrentPositionSeconds = 0;
                TotalDurationSeconds = track.Duration.TotalSeconds > 0
                    ? track.Duration.TotalSeconds
                    : Math.Max(1.0, TotalDurationSeconds);

                if (IsKaraokeProcessing)
                {
                    _karaokeCts?.Cancel();
                    IsKaraokeProcessing = false;
                }

                string fileToPlay = track.FilePath;
                if (IsKaraokeActive)
                {
                    string? instPath = KaraokeService.GetInstrumentalPath(track);
                    if (!string.IsNullOrEmpty(instPath) && File.Exists(instPath))
                    {
                        _audioEngine.InstantDspKaraokeEnabled = false;
                        fileToPlay = instPath;
                    }
                    else
                    {
                        _audioEngine.InstantDspKaraokeEnabled = false;
                        IsKaraokeActive = false;
                    }
                }

                await _audioEngine.LoadFileAsync(fileToPlay, isCrossfade);
                if (myPlayGen != Volatile.Read(ref _playGeneration)) return;

                await _audioEngine.PlayAsync();
                if (myPlayGen != Volatile.Read(ref _playGeneration)) return;

                double loadedDur = _audioEngine.TotalDuration.TotalSeconds;
                if (track.Duration.TotalSeconds <= 0 && loadedDur > 0)
                    TotalDurationSeconds = loadedDur;
                CurrentPositionSeconds = _audioEngine.CurrentPosition.TotalSeconds;
            }
            finally
            {
                Interlocked.Decrement(ref _suppressSeekDepth);
            }

            IsPlaying = true;
            _timer.Start();

            if ((track.BaseDecibels == null || Math.Abs(track.BaseDecibels.Value) < 0.01) &&
                Math.Abs(_audioEngine.CurrentNormalizationGainDb) >= 0.05f)
            {
                track.BaseDecibels = Math.Round(_audioEngine.CurrentNormalizationGainDb, 1);
            }
            UpdateCurrentTrackTechnicalInfo();
            UpdateAndroidForegroundService();

            // Pre-warm next track LUFS normalization profile in background
            if (CurrentQueueIndex >= 0 && CurrentQueueIndex + 1 < CurrentQueue.Count)
            {
                _audioEngine.PrewarmTrackAudioProfile(CurrentQueue[CurrentQueueIndex + 1].FilePath);
            }

            if (recordStats)
            {
                double recDur = TotalDurationSeconds > 0 ? TotalDurationSeconds : _audioEngine.TotalDuration.TotalSeconds;
                _ = RecordPlayAndSyncKronatlAsync(track, recDur);
                HomeVm.OnTrackPlayedRealtime(track);
            }

            if (contextQueue != null && IsHarmonicAutomix && CurrentQueueIndex >= 0 && CurrentQueueIndex + 1 < CurrentQueue.Count - 1)
            {
                int startIdxSnapshot = CurrentQueueIndex + 1;
                var upcomingSnapshot = CurrentQueue.Skip(startIdxSnapshot).ToList();
                _ = Task.Run(() =>
                {
                    var sorted = HarmonicAnalysisHelper.SortUpcomingQueueHarmonically(track, upcomingSnapshot);
                    RunOnUIThread(() =>
                    {
                        if (myPlayGen != Volatile.Read(ref _playGeneration) || !IsHarmonicAutomix) return;
                        for (int k = 0; k < sorted.Count && startIdxSnapshot + k < CurrentQueue.Count; k++)
                        {
                            CurrentQueue[startIdxSnapshot + k] = sorted[k];
                        }
                    });
                });
            }
        }

        private async Task RecordPlayAndSyncKronatlAsync(Track track, double durationSec)
        {
            try
            {
                await _dbService.RecordTrackPlayAsync(track);
                await _kronatlService.RecordPlaybackSessionAsync(track, durationSec, completedWithoutSkip: true);
                _kronatlDirty = true;
                var lib = await _dbService.GetAllTracksAsync();
                await _kronatlService.SyncSavedKronatlPlaylistsAsync(lib);
            }
            catch { }
        }

        public async Task PlayTrackAtQueueIndexAsync(int index)
        {
            if (index >= 0 && index < CurrentQueue.Count)
            {
                CurrentQueueIndex = index;
                await PlayTrackAsync(CurrentQueue[index]);
            }
        }

        public async Task PlayNextAsync(bool isCrossfade = false)
        {
            if (CurrentQueue.Count == 0) return;

            if (IsHarmonicAutomix && CurrentTrack != null && CurrentQueue.Count > 1)
            {
                var candidates = CurrentQueue.Where(t => !IsSameTrackReference(t, CurrentTrack)).ToList();
                if (candidates.Count > 0)
                {
                    var best = HarmonicAnalysisHelper.SelectBestHarmonicNextTrack(CurrentTrack, candidates, _recentAutomixSet);
                    if (best != null)
                    {
                        CurrentQueueIndex = CurrentQueue.IndexOf(best);
                        await PlayTrackAsync(best, isCrossfade: isCrossfade);
                        return;
                    }
                }
            }

            if (IsShuffle)
            {
                var rng = new Random();
                CurrentQueueIndex = rng.Next(CurrentQueue.Count);
            }
            else
            {
                CurrentQueueIndex = (CurrentQueueIndex + 1) % CurrentQueue.Count;
            }

            await PlayTrackAsync(CurrentQueue[CurrentQueueIndex], isCrossfade: isCrossfade);
        }

        public async Task PlayPreviousAsync()
        {
            if (CurrentQueue.Count == 0) return;
            if (CurrentPositionSeconds > 3.0 && CurrentTrack != null)
            {
                SeekTo(0);
                return;
            }

            CurrentQueueIndex--;
            if (CurrentQueueIndex < 0) CurrentQueueIndex = CurrentQueue.Count - 1;
            await PlayTrackAsync(CurrentQueue[CurrentQueueIndex]);
        }

        public Task PauseAsync()
        {
            IsPlaying = false;
            _timer.Stop();
            return _audioEngine.PauseAsync();
        }

        public Task StopAsync()
        {
            _timer.Stop();
            IsPlaying = false;
            CurrentPositionSeconds = 0;
            return _audioEngine.StopAsync();
        }

        public void SeekTo(double seconds)
        {
            CurrentPositionSeconds = seconds;
            _audioEngine.SetPosition(TimeSpan.FromSeconds(seconds));
            if (CurrentLyricsLines.Count > 0) UpdateActiveLyric();
        }

        public void SeekToSeconds(double seconds) => SeekTo(seconds);

        public void AddTrackNext(Track track)
        {
            if (track == null) return;
            if (CurrentQueue.Count == 0)
            {
                CurrentQueue.Add(track);
                _ = PlayTrackAsync(track, CurrentQueue.ToList());
                return;
            }
            int insertIdx = Math.Clamp(CurrentQueueIndex + 1, 0, CurrentQueue.Count);
            CurrentQueue.Insert(insertIdx, track);
            OnPropertyChanged(nameof(QueueCountText));
            ShowToast($"\"{track.Title}\" sonará a continuación");
        }

        public void AddTrackToQueue(Track track)
        {
            if (track == null) return;
            CurrentQueue.Add(track);
            OnPropertyChanged(nameof(QueueCountText));
            if (CurrentQueue.Count == 1 && CurrentTrack == null)
            {
                _ = PlayTrackAsync(track, CurrentQueue.ToList());
            }
            else
            {
                ShowToast($"\"{track.Title}\" añadida a la cola");
            }
        }

        public void RemoveTrackFromQueue(Track track)
        {
            if (track == null) return;
            CurrentQueue.Remove(track);
            SyncQueueAfterReorder();
            OnPropertyChanged(nameof(QueueCountText));
        }

        public void ClearQueue()
        {
            var cur = CurrentTrack;
            CurrentQueue.Clear();
            if (cur != null)
            {
                CurrentQueue.Add(cur);
                CurrentQueueIndex = 0;
            }
            else
            {
                CurrentQueueIndex = -1;
            }
            OnPropertyChanged(nameof(QueueCountText));
        }

        public void SyncQueueAfterReorder()
        {
            if (CurrentTrack != null)
            {
                int idx = -1;
                for (int i = 0; i < CurrentQueue.Count; i++)
                {
                    if (IsSameTrackReference(CurrentQueue[i], CurrentTrack)) { idx = i; break; }
                }
                CurrentQueueIndex = idx;
            }
            else
            {
                CurrentQueueIndex = -1;
            }
        }

        // --- Lyrics & Distance Fade ---
        public async Task LoadLyricsForCurrentTrackAsync()
        {
            var track = CurrentTrack;
            if (track == null)
            {
                RunOnUIThread(() =>
                {
                    CurrentLyricsLines.Clear();
                    _activeLyricIndex = -1;
                    OnPropertyChanged(nameof(HasLyrics));
                });
                return;
            }

            var lrcRaw = await LrcService.LoadRawLrcForTrackAsync(track);
            if (!IsSameTrackReference(CurrentTrack, track)) return;

            var parsed = LrcService.Parse(lrcRaw);
            RunOnUIThread(() =>
            {
                if (!IsSameTrackReference(CurrentTrack, track)) return;
                CurrentLyricsLines.Clear();
                _activeLyricIndex = -1;
                foreach (var line in parsed)
                {
                    line.IsActive = false;
                    line.DistanceFromActive = 3;
                    CurrentLyricsLines.Add(line);
                }
                OnPropertyChanged(nameof(HasLyrics));
                UpdateActiveLyric();
            });
        }

        public void UpdateActiveLyric()
        {
            if (CurrentLyricsLines.Count == 0) return;

            int newIdx = -1;
            double cur = CurrentPositionSeconds;
            for (int i = 0; i < CurrentLyricsLines.Count; i++)
            {
                if (CurrentLyricsLines[i].Timestamp.TotalSeconds <= cur + 0.12)
                {
                    newIdx = i;
                }
                else
                {
                    break;
                }
            }

            if (newIdx != _activeLyricIndex)
            {
                _activeLyricIndex = newIdx;
                for (int i = 0; i < CurrentLyricsLines.Count; i++)
                {
                    CurrentLyricsLines[i].IsActive = (i == newIdx);
                    CurrentLyricsLines[i].DistanceFromActive = newIdx >= 0 ? Math.Abs(i - newIdx) : Math.Min(3, i + 1);
                }
                OnPropertyChanged(nameof(ActiveLyricIndex));
                LyricLineChanged?.Invoke(this, newIdx);
            }
        }

        private async Task UpdateLikeStateAsync()
        {
            if (_currentTrack != null)
                IsCurrentTrackLiked = await _dbService.IsTrackInPlaylistAsync("Yollotl", _currentTrack);
            else
                IsCurrentTrackLiked = false;
        }

        public async Task LoadGlobalPlaylistsAsync()
        {
            var list = await _dbService.GetAllPlaylistsAsync();
            RunOnUIThread(() =>
            {
                GlobalPlaylists.Clear();
                foreach (var p in list) GlobalPlaylists.Add(p);
            });
        }

        public void SyncPlaylistStatsInstant(string playlistName, int count, string? cover)
        {
            PlaylistsVm.UpdatePlaylistStatsInstant(playlistName, count, cover);
            var match = GlobalPlaylists.FirstOrDefault(p => p.Name.Equals(playlistName, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                match.TrackCount = count;
                if (!string.IsNullOrEmpty(cover) && string.IsNullOrEmpty(match.CoverImagePath)) match.CoverImagePath = cover;
            }
        }

        public async Task SyncPlaylistStatsAsync(string playlistName)
        {
            var tracks = await _dbService.GetTracksForPlaylistAsync(playlistName);
            SyncPlaylistStatsInstant(playlistName, tracks.Count, tracks.FirstOrDefault()?.CoverImagePath);
        }

        private async Task RefreshVisibleLibraryViewModelsAsync(bool includeKronatl = false)
        {
            await LoadGlobalPlaylistsAsync();
            if (_libraryVm != null) await _libraryVm.LoadLibraryAsync(true);
            if (_homeVm != null) await _homeVm.LoadSuggestionsAsync(true);
            if (_albumsVm != null) await _albumsVm.LoadAlbumsAsync(true);
            if (_artistsVm != null) await _artistsVm.LoadArtistsAsync(true);
            if (_playlistsVm != null) await _playlistsVm.LoadPlaylistsAsync(true);
            if (includeKronatl && _kronatlVm != null)
            {
                _kronatlDirty = false;
                await _kronatlVm.LoadSeasonsAsync(silent: true);
            }
            else if (includeKronatl)
            {
                _kronatlDirty = true;
            }
            NotifyAllDataChanged();
        }

        public async Task ScanLibraryFolderAsync(string? folderPath)
        {
            await _scanMutex.WaitAsync();
            try
            {
                bool hadExistingLibrary = (await _dbService.GetAllTracksAsync()).Count > 0;
                if (!hadExistingLibrary)
                {
                    IsScanning = true;
                    ScanStatusText = "Buscando canciones...";
                }

                bool hasChanges = false;
                bool quickSeeded = false;
                try
                {
                    var progress = new Progress<(int current, int total, string file)>(p =>
                    {
                        if (quickSeeded) return; // Stage 1 already populated UI; let Stage 2 enrich quietly
                        if (!IsScanning) IsScanning = true;
                        ScanStatusText = string.IsNullOrEmpty(p.file)
                            ? $"Finalizando ({p.total} canciones)..."
                            : $"Indexando ({p.current}/{p.total}): {p.file}";
                    });

                    var (_, changed) = await _libService.ScanFolderWithStatusAsync(
                        folderPath,
                        progress,
                        onQuickSeeded: () =>
                        {
                            quickSeeded = true;
                            IsScanning = false;
                            ScanStatusText = string.Empty;
                            _ = RefreshVisibleLibraryViewModelsAsync(includeKronatl: false);
                        });
                    hasChanges = changed;

                    var settings = _settingsService.LoadSettings();
                    settings.MusicFolderPath = folderPath ?? string.Empty;
                    _settingsService.SaveSettings(settings);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MainViewModel] Scan error: {ex.Message}");
                }
                finally
                {
                    IsScanning = false;
                    ScanStatusText = string.Empty;
                }

                if (hasChanges || quickSeeded || (await _dbService.GetAllTracksAsync()).Count > 0)
                {
                    await RefreshVisibleLibraryViewModelsAsync(includeKronatl: true);
                }

                var allTracks = await _dbService.GetAllTracksAsync();
                HarmonicAnalysisHelper.EnqueueTracksForAnalysis(allTracks, _dbService, updated =>
                {
                    RunOnUIThread(() => _libraryVm?.UpdateTrackInRealTime(updated));
                });
            }
            finally
            {
                _scanMutex.Release();
            }
        }

        public void NotifyArtistPhotoChanged(string artistName, string photoPath)
        {
            CoverImageHelper.Invalidate(photoPath);
            RunOnUIThread(() => _artistsVm?.NotifyArtistPhotoChanged(artistName, photoPath));
        }

        public void NotifyLyricsChanged(Track track)
        {
            if (track == null) return;
            RunOnUIThread(async () =>
            {
                if (IsSameTrackReference(CurrentTrack, track))
                {
                    await LoadLyricsForCurrentTrackAsync();
                }
            });
        }

        public void NotifyTrackMetadataChanged(Track updatedTrack, bool lyricsUpdated = false)
        {
            if (updatedTrack == null) return;
            NotifyTracksMetadataChanged(new[] { updatedTrack }, lyricsUpdated);
        }

        public void NotifyTracksMetadataChanged(IEnumerable<Track> updatedTracks, bool lyricsUpdated = false)
        {
            var updates = updatedTracks?.Where(t => t != null).ToList();
            if (updates == null || updates.Count == 0) return;

            foreach (var tr in updates) CoverImageHelper.Invalidate(tr.CoverImagePath);

            RunOnUIThread(async () =>
            {
                foreach (var updatedTrack in updates)
                {
                    if (IsSameTrackReference(CurrentTrack, updatedTrack))
                    {
                        CoverImageHelper.Invalidate(CurrentTrack!.CoverImagePath);
                        ApplyTrackMetadata(CurrentTrack!, updatedTrack);
                        OnPropertyChanged(nameof(CurrentTrack));
                        OnPropertyChanged(nameof(CurrentTrackCoverCardUrl));
                        OnPropertyChanged(nameof(CurrentTrackCoverHeroUrl));
                        OnPropertyChanged(nameof(CurrentTrackCoverBlurUrl));
                        UpdateCurrentTrackTechnicalInfo();
                        UpdateAndroidForegroundService();

                        if (lyricsUpdated) await LoadLyricsForCurrentTrackAsync();
                    }

                    foreach (var qTrack in CurrentQueue)
                    {
                        if (IsSameTrackReference(qTrack, updatedTrack))
                            ApplyTrackMetadata(qTrack, updatedTrack);
                    }

                    _homeVm?.NotifyTrackMetadataChanged(updatedTrack);
                    _libraryVm?.UpdateTrackInRealTime(updatedTrack);
                }

                if (_albumsVm != null) await _albumsVm.LoadAlbumsAsync(force: true);
                if (_artistsVm != null) await _artistsVm.LoadArtistsAsync(force: true);
                if (_playlistsVm != null) await _playlistsVm.LoadPlaylistsAsync(force: true);
                if (_kronatlVm != null) await _kronatlVm.LoadSeasonsAsync(silent: true);

                if (AlbumDetailVM != null && CurrentView?.ToString() == "AlbumDetail")
                {
                    await AlbumDetailVM.LoadAlbumDetailsAsync();
                }
                else if (ArtistDetailVM != null && CurrentView?.ToString() == "ArtistDetail")
                {
                    await ArtistDetailVM.LoadArtistDetailsAsync();
                }
                else if (PlaylistDetailVM != null && CurrentView?.ToString() == "PlaylistDetail")
                {
                    await PlaylistDetailVM.RefreshDetailsAsync();
                }

                NotifyAllDataChanged();
            });
        }

        private static bool IsSameTrackReference(Track? target, Track? source)
        {
            if (target == null || source == null) return false;
            if (!string.IsNullOrEmpty(target.FilePath) && !string.IsNullOrEmpty(source.FilePath))
                return target.FilePath.Equals(source.FilePath, StringComparison.OrdinalIgnoreCase);
            return target.Id > 0 && target.Id == source.Id;
        }

        private static void ApplyTrackMetadata(Track target, Track source)
        {
            target.Title = source.Title;
            target.Artist = source.Artist;
            target.AlbumArtist = source.AlbumArtist;
            target.Album = source.Album;
            target.Genre = source.Genre;
            target.Year = source.Year;
            target.TrackNumber = source.TrackNumber;
            target.Disc = source.Disc;
            target.ReleaseType = source.RawReleaseType;
            target.Bpm = source.Bpm;
            target.CamelotKey = source.CamelotKey;
            target.HasUnembeddedMetadata = source.HasUnembeddedMetadata;
            if (!string.IsNullOrEmpty(source.CoverImagePath)) target.CoverImagePath = source.CoverImagePath;
            if (source.FileSize > 0) target.FileSize = source.FileSize;
            if (source.LastWriteTimeUtcTicks > 0) target.LastWriteTimeUtcTicks = source.LastWriteTimeUtcTicks;
        }

        private void UpdateAndroidForegroundService()
        {
#if ANDROID
            try
            {
                if (CurrentTrack == null) return;
                if (KakiAudioService.Instance != null)
                {
                    KakiAudioService.Instance.UpdateNotification();
                    return;
                }
                if (!IsPlaying) return;

                var context = Android.App.Application.Context;
                var serviceIntent = new Intent(context, typeof(KakiAudioService));
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                    context.StartForegroundService(serviceIntent);
                else
                    context.StartService(serviceIntent);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainViewModel] Foreground service warning: {ex.Message}");
            }
#endif
        }
    }

    internal class FallbackTimer : IDispatcherTimer
    {
        private readonly System.Timers.Timer _t = new();
        public TimeSpan Interval { get => TimeSpan.FromMilliseconds(_t.Interval); set => _t.Interval = value.TotalMilliseconds; }
        public bool IsRunning => _t.Enabled;
        public bool IsRepeating { get => _t.AutoReset; set => _t.AutoReset = value; }
        public event EventHandler? Tick;

        public FallbackTimer() => _t.Elapsed += (s, e) => Tick?.Invoke(this, EventArgs.Empty);
        public void Start() => _t.Start();
        public void Stop() => _t.Stop();
    }
}
