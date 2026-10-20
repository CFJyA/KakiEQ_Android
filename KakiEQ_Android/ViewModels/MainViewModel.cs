using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
    public class MainViewModel : ViewModelBase
    {
        private static MainViewModel? _instance;
        public static MainViewModel Instance => _instance ??= new MainViewModel();

        private readonly DatabaseService _dbService;
        private readonly LibraryService _libService;
        private readonly SettingsService _settingsService;
        private readonly MobileAudioEngine _audioEngine;
        private readonly IDispatcherTimer _timer;

        public DatabaseService DbService => _dbService;
        public LibraryService LibService => _libService;
        public SettingsService SettingsService => _settingsService;
        public MobileAudioEngine AudioEngine => _audioEngine;

        // --- Current View & Navigation ---
        private object? _currentView;
        public object? CurrentView
        {
            get => _currentView;
            set { _currentView = value; OnPropertyChanged(); }
        }

        private bool _isLightTheme;
        public bool IsLightTheme
        {
            get => _isLightTheme;
            set
            {
                if (_isLightTheme != value)
                {
                    _isLightTheme = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _currentSectionTitle = "Inicio";
        public string CurrentSectionTitle
        {
            get => _currentSectionTitle;
            set
            {
                _currentSectionTitle = value;
                OnPropertyChanged();
            }
        }

        // --- Scanning / Library state ---
        private bool _isScanning;
        public bool IsScanning
        {
            get => _isScanning;
            set
            {
                _isScanning = value;
                OnPropertyChanged();
            }
        }

        private string _scanStatusText = string.Empty;
        public string ScanStatusText
        {
            get => _scanStatusText;
            set { _scanStatusText = value; OnPropertyChanged(); }
        }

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
                UpdateCurrentTrackTechnicalInfo();
                _ = UpdateLikeStateAsync();
                _ = LoadLyricsForCurrentTrackAsync();
                UpdateAndroidForegroundService();
            }
        }

        public bool HasTrack => CurrentTrack != null;

        private bool _isPlaying;
        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                _isPlaying = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PlayPauseIconGlyph));
                OnPropertyChanged(nameof(PlayPauseTooltip));
                UpdateAndroidForegroundService();
            }
        }

        public string PlayPauseIconGlyph => IsPlaying ? "pause" : "play_arrow";
        public string PlayPauseTooltip => IsPlaying ? "Pausar" : "Reproducir";

        // --- NowPlaying Drawer & Lyrics State ---
        private bool _isNowPlayingQueueVisible = false;
        public bool IsNowPlayingQueueVisible
        {
            get => _isNowPlayingQueueVisible;
            set
            {
                _isNowPlayingQueueVisible = value;
                OnPropertyChanged();
            }
        }

        private bool _isLyricsVisible = false;
        public bool IsLyricsVisible
        {
            get => _isLyricsVisible;
            set
            {
                _isLyricsVisible = value;
                OnPropertyChanged();
                if (value)
                {
                    if (CurrentLyricsLines.Count == 0)
                    {
                        _ = LoadLyricsForCurrentTrackAsync();
                    }
                    else
                    {
                        UpdateActiveLyric();
                        if (_activeLyricIndex >= 0)
                        {
                            LyricLineChanged?.Invoke(this, _activeLyricIndex);
                        }
                    }
                }
            }
        }

        public ObservableCollection<LrcLine> CurrentLyricsLines { get; } = new();
        public bool HasLyrics => CurrentLyricsLines.Count > 0;
        private int _activeLyricIndex = -1;

        public event EventHandler<int>? LyricLineChanged;
        public event EventHandler? DataRefreshed;

        public void NotifyAllDataChanged()
        {
            RunOnUIThread(() =>
            {
                DataRefreshed?.Invoke(this, EventArgs.Empty);
            });
        }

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
        public bool IsMiniPlayerMode
        {
            get => _isMiniPlayerMode;
            set
            {
                _isMiniPlayerMode = value;
                OnPropertyChanged();
            }
        }

        private bool _isMetadataEditorOpen;
        public bool IsMetadataEditorOpen
        {
            get => _isMetadataEditorOpen;
            set
            {
                _isMetadataEditorOpen = value;
                OnPropertyChanged();
            }
        }

        private bool _isSettingsOpen;
        public bool IsSettingsOpen
        {
            get => _isSettingsOpen;
            set
            {
                _isSettingsOpen = value;
                OnPropertyChanged();
            }
        }

        // --- Audio Technical Specifications (NowPlaying only) ---
        private bool _showAudioTechnicalInfo = true;
        public bool ShowAudioTechnicalInfo
        {
            get => _showAudioTechnicalInfo;
            set
            {
                if (_showAudioTechnicalInfo != value)
                {
                    _showAudioTechnicalInfo = value;
                    OnPropertyChanged();
                    if (value && string.IsNullOrEmpty(CurrentTrackAudioFormat) && CurrentTrack != null)
                    {
                        UpdateCurrentTrackTechnicalInfo();
                    }
                }
            }
        }

        private string _currentTrackAudioFormat = string.Empty;
        public string CurrentTrackAudioFormat
        {
            get => _currentTrackAudioFormat;
            set { _currentTrackAudioFormat = value; OnPropertyChanged(); }
        }

        private string _currentTrackBitDepth = string.Empty;
        public string CurrentTrackBitDepth
        {
            get => _currentTrackBitDepth;
            set { _currentTrackBitDepth = value; OnPropertyChanged(); }
        }

        private string _currentTrackBitrate = string.Empty;
        public string CurrentTrackBitrate
        {
            get => _currentTrackBitrate;
            set { _currentTrackBitrate = value; OnPropertyChanged(); }
        }

        private string _currentTrackBaseDecibels = string.Empty;
        public string CurrentTrackBaseDecibels
        {
            get => _currentTrackBaseDecibels;
            set { _currentTrackBaseDecibels = value; OnPropertyChanged(); }
        }

        public void UpdateCurrentTrackTechnicalInfo()
        {
            if (CurrentTrack == null)
            {
                CurrentTrackAudioFormat = string.Empty;
                CurrentTrackBitDepth = string.Empty;
                CurrentTrackBitrate = string.Empty;
                CurrentTrackBaseDecibels = string.Empty;
                return;
            }

            AudioTechnicalInfoHelper.EnsureTrackTechnicalInfo(CurrentTrack);
            CurrentTrackAudioFormat = AudioTechnicalInfoHelper.FormatFormat(CurrentTrack.AudioFormat);
            CurrentTrackBitDepth = AudioTechnicalInfoHelper.FormatBits(CurrentTrack.BitsPerSample);
            CurrentTrackBitrate = AudioTechnicalInfoHelper.FormatBitrate(CurrentTrack.Bitrate);
            CurrentTrackBaseDecibels = AudioTechnicalInfoHelper.FormatDecibels(CurrentTrack.BaseDecibels);
        }

        // --- Playlists & Queue ---
        private ObservableCollection<Playlist> _globalPlaylists = new();
        public ObservableCollection<Playlist> GlobalPlaylists
        {
            get => _globalPlaylists;
            set { _globalPlaylists = value; OnPropertyChanged(); }
        }

        private ObservableCollection<Track> _currentQueue = new();
        public ObservableCollection<Track> CurrentQueue
        {
            get => _currentQueue;
            set
            {
                _currentQueue = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(QueueCountText));
            }
        }

        public string QueueCountText => $"COLA ({CurrentQueue.Count})";

        private int _currentQueueIndex = -1;
        public int CurrentQueueIndex
        {
            get => _currentQueueIndex;
            set { _currentQueueIndex = value; OnPropertyChanged(); }
        }

        private bool _isCurrentTrackLiked;
        public bool IsCurrentTrackLiked
        {
            get => _isCurrentTrackLiked;
            set
            {
                _isCurrentTrackLiked = value;
                OnPropertyChanged();
            }
        }

        private bool _isShuffle;
        public bool IsShuffle
        {
            get => _isShuffle;
            set
            {
                _isShuffle = value;
                OnPropertyChanged();
            }
        }

        private bool _isRepeat;
        public bool IsRepeat
        {
            get => _isRepeat;
            set
            {
                _isRepeat = value;
                OnPropertyChanged();
            }
        }

        private double _volume = 80.0;
        public double Volume
        {
            get => _volume;
            set
            {
                _volume = Math.Clamp(value, 0, 100);
                _audioEngine.SetVolume((float)(_volume / 100.0));
                OnPropertyChanged();
            }
        }

        private double _currentPositionSeconds;
        public double CurrentPositionSeconds
        {
            get => _currentPositionSeconds;
            set
            {
                _currentPositionSeconds = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentPositionFormatted));
            }
        }

        public string CurrentPositionFormatted => TimeSpan.FromSeconds(CurrentPositionSeconds).ToString(@"mm\:ss");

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

        public string TotalDurationFormatted => TimeSpan.FromSeconds(TotalDurationSeconds).ToString(@"mm\:ss");

        // --- Cached ViewModels ---
        private HomeViewModel? _homeVm;
        private LibraryViewModel? _libraryVm;
        private ArtistsViewModel? _artistsVm;
        private AlbumsViewModel? _albumsVm;
        private PlaylistsViewModel? _playlistsVm;
        private EqualizerViewModel? _equalizerVm;
        private MetadataViewModel? _metadataVm;
        private SettingsViewModel? _settingsVm;

        public HomeViewModel HomeVm => _homeVm ??= new HomeViewModel(_dbService);
        public LibraryViewModel LibraryVm => _libraryVm ??= new LibraryViewModel(_dbService);
        public ArtistsViewModel ArtistsVm => _artistsVm ??= new ArtistsViewModel(_dbService);
        public AlbumsViewModel AlbumsVm => _albumsVm ??= new AlbumsViewModel(_dbService);
        public PlaylistsViewModel PlaylistsVm => _playlistsVm ??= new PlaylistsViewModel(_dbService);
        public EqualizerViewModel EqualizerVm => _equalizerVm ??= new EqualizerViewModel(_audioEngine, _settingsService);
        public MetadataViewModel MetadataVm => _metadataVm ??= new MetadataViewModel(_dbService);
        public SettingsViewModel SettingsVm => _settingsVm ??= new SettingsViewModel(_settingsService);

        public HomeViewModel HomeVM => HomeVm;
        public LibraryViewModel LibraryVM => LibraryVm;
        public ArtistsViewModel ArtistsVM => ArtistsVm;
        public AlbumsViewModel AlbumsVM => AlbumsVm;
        public PlaylistsViewModel PlaylistsVM => PlaylistsVm;
        public EqualizerViewModel EqualizerVM => EqualizerVm;
        public EqualizerViewModel EqVM => EqualizerVm;
        public MetadataViewModel MetadataVM => MetadataVm;
        public SettingsViewModel SettingsVM => SettingsVm;

        public AlbumDetailViewModel? AlbumDetailVM { get; set; }
        public ArtistDetailViewModel? ArtistDetailVM { get; set; }
        public PlaylistDetailViewModel? PlaylistDetailVM { get; set; }

        private readonly Stack<(string ViewName, object? Vm)> _navHistory = new();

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
                CurrentView = "Home";
                CurrentSectionTitle = "Inicio";
            }
        }

        private bool _isTrackMenuOpen;
        public bool IsTrackMenuOpen
        {
            get => _isTrackMenuOpen;
            set { _isTrackMenuOpen = value; OnPropertyChanged(); }
        }

        private Track? _selectedMenuTrack;
        public Track? SelectedMenuTrack
        {
            get => _selectedMenuTrack;
            set { _selectedMenuTrack = value; OnPropertyChanged(); }
        }

        private bool _isAddToPlaylistOpen;
        public bool IsAddToPlaylistOpen
        {
            get => _isAddToPlaylistOpen;
            set { _isAddToPlaylistOpen = value; OnPropertyChanged(); }
        }

        public List<Track> TracksToAddToPlaylist { get; set; } = new();

        public void PromptAddMultipleTracksToPlaylist(List<Track> tracks)
        {
            TracksToAddToPlaylist = tracks;
            IsAddToPlaylistOpen = true;
        }

        private bool _isCreatePlaylistOpen;
        public bool IsCreatePlaylistOpen
        {
            get => _isCreatePlaylistOpen;
            set { _isCreatePlaylistOpen = value; OnPropertyChanged(); }
        }

        public void OpenMetadataForTrack(Track? track)
        {
            var target = track ?? CurrentTrack;
            if (target != null)
            {
                _ = MetadataVm.LoadTracksAsync(target);
            }
            IsMetadataEditorOpen = true;
        }

        // --- Commands ---
        public ICommand NavigateHomeCommand { get; }
        public ICommand NavigateSongsCommand { get; }
        public ICommand NavigateArtistsCommand { get; }
        public ICommand NavigateAlbumsCommand { get; }
        public ICommand NavigatePlaylistsCommand { get; }
        public ICommand NavigateEqualizerCommand { get; }

        public ICommand PlayPauseCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand ToggleShuffleCommand { get; }
        public ICommand ToggleRepeatCommand { get; }
        public ICommand LikeTrackCommand { get; }
        public ICommand OpenNowPlayingCommand { get; }
        public ICommand CloseNowPlayingCommand { get; }
        public ICommand ToggleNowPlayingQueueCommand { get; }
        public ICommand ToggleLyricsCommand { get; }
        public ICommand OpenMetadataCommand { get; }
        public ICommand CloseMetadataCommand { get; }
        public ICommand OpenSettingsCommand { get; }
        public ICommand CloseSettingsCommand { get; }
        public ICommand ToggleMiniPlayerCommand { get; }

        public MainViewModel()
        {
            _instance = this;

            _dbService = new DatabaseService();
            _libService = new LibraryService(_dbService);
            _settingsService = new SettingsService();
            _audioEngine = new MobileAudioEngine();

            var savedSettings = _settingsService.LoadSettings();
            _volume = savedSettings.Volume * 100.0;
            _audioEngine.SetVolume(savedSettings.Volume);
            _audioEngine.CrossfadeEnabled = savedSettings.CrossfadeEnabled;
            _audioEngine.CrossfadeDurationSeconds = savedSettings.CrossfadeDurationSeconds;
            _isLightTheme = !savedSettings.IsDarkMode;
            _showAudioTechnicalInfo = savedSettings.ShowAudioTechnicalInfo;

            // Timer for tracking playback progression and lyrics synchronization
            _timer = Microsoft.Maui.Controls.Application.Current?.Dispatcher.CreateTimer() 
                  ?? new FallbackTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(250);
            _timer.Tick += (s, e) =>
            {
                if (_audioEngine.IsPlaying)
                {
                    CurrentPositionSeconds = _audioEngine.CurrentPosition.TotalSeconds;
                    _audioEngine.CheckCrossfadeProgress();

                    if (IsLyricsVisible && CurrentLyricsLines.Count > 0)
                    {
                        UpdateActiveLyric();
                    }
                }
            };

            // Track Ended
            _audioEngine.TrackEnded += (s, e) =>
            {
                RunOnUIThread(async () =>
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
            };

            // Crossfade triggered
            _audioEngine.TrackCrossfadeTriggered += (s, e) =>
            {
                RunOnUIThread(async () =>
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
            };

            // Navigation Commands
            NavigateHomeCommand = new RelayCommand(() =>
            {
                CurrentSectionTitle = "Inicio";
                CurrentView = HomeVm;
            });

            NavigateSongsCommand = new RelayCommand(() =>
            {
                CurrentSectionTitle = "Canciones";
                CurrentView = LibraryVm;
            });

            NavigateArtistsCommand = new RelayCommand(() =>
            {
                CurrentSectionTitle = "Artistas";
                CurrentView = ArtistsVm;
            });

            NavigateAlbumsCommand = new RelayCommand(() =>
            {
                CurrentSectionTitle = "Álbumes";
                CurrentView = AlbumsVm;
            });

            NavigatePlaylistsCommand = new RelayCommand(() =>
            {
                CurrentSectionTitle = "Playlists";
                CurrentView = PlaylistsVm;
            });

            NavigateEqualizerCommand = new RelayCommand(() =>
            {
                CurrentSectionTitle = "Ecualizador";
                CurrentView = EqualizerVm;
            });

            // Player Commands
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

            LikeTrackCommand = new RelayCommand(async trackObj =>
            {
                var trackToLike = trackObj as Track ?? CurrentTrack;
                if (trackToLike != null)
                {
                    bool isLiked = await _dbService.IsTrackInPlaylistAsync("Yollotl", trackToLike);
                    if (isLiked)
                    {
                        await _dbService.RemoveTrackFromPlaylistAsync("Yollotl", trackToLike);
                    }
                    else
                    {
                        await _dbService.AddTrackToPlaylistAsync("Yollotl", trackToLike);
                    }

                    if (trackToLike == CurrentTrack)
                    {
                        await UpdateLikeStateAsync();
                    }
                    await LoadGlobalPlaylistsAsync();
                    PlaylistsVm.LoadData(force: true);
                    NotifyAllDataChanged();
                }
            });

            OpenNowPlayingCommand = new RelayCommand(() =>
            {
                IsNowPlayingQueueVisible = false;
                IsNowPlayingExpanded = true;
            });

            CloseNowPlayingCommand = new RelayCommand(() => IsNowPlayingExpanded = false);
            ToggleNowPlayingQueueCommand = new RelayCommand(() => IsNowPlayingQueueVisible = !IsNowPlayingQueueVisible);
            ToggleLyricsCommand = new RelayCommand(() => IsLyricsVisible = !IsLyricsVisible);

            OpenMetadataCommand = new RelayCommand(() =>
            {
                if (CurrentTrack != null)
                {
                    _ = MetadataVm.LoadTracksAsync(CurrentTrack);
                }
                IsMetadataEditorOpen = true;
            });

            CloseMetadataCommand = new RelayCommand(() => IsMetadataEditorOpen = false);
            OpenSettingsCommand = new RelayCommand(() => IsSettingsOpen = true);
            CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
            ToggleMiniPlayerCommand = new RelayCommand(() => IsMiniPlayerMode = !IsMiniPlayerMode);

            // Default view
            CurrentSectionTitle = "Inicio";
            CurrentView = HomeVm;
            _ = LoadGlobalPlaylistsAsync();
            _ = PrewarmViewModelsAsync();
            _ = CheckInitialMusicFolderAsync();
        }

        private async Task PrewarmViewModelsAsync()
        {
            await Task.Run(async () =>
            {
                try
                {
                    // Delay slightly to let the Home view mount and paint instantaneously
                    await Task.Delay(2500);

                    // Prewarm library, albums, artists and playlists sequentially in background
                    await LibraryVm.LoadLibraryAsync(false);
                    await AlbumsVm.LoadAlbumsAsync(false);
                    await ArtistsVm.LoadArtistsAsync(false);
                    await PlaylistsVm.LoadPlaylistsAsync(false);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MainViewModel] Prewarm error: {ex.Message}");
                }
            });
        }

        private async Task CheckInitialMusicFolderAsync()
        {
            try
            {
                // Only scan on first launch if library database has never been populated
                var existingTracks = await _dbService.GetAllTracksAsync();
                if (existingTracks.Count == 0)
                {
                    var settings = _settingsService.LoadSettings();
                    string? targetFolder = !string.IsNullOrEmpty(settings.MusicFolderPath) && Directory.Exists(settings.MusicFolderPath)
                        ? settings.MusicFolderPath
                        : null;

                    _ = Task.Run(async () =>
                    {
                        await ScanLibraryFolderAsync(targetFolder);
                    });
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainViewModel] Initial check error: {ex.Message}");
            }
        }

        public async Task HandleExternalAudioFileAsync(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

            var existingTracks = await _dbService.GetAllTracksAsync();
            var match = existingTracks.FirstOrDefault(t => t.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                try
                {
                    using var tfile = TagLib.File.Create(filePath);
                    match = new Track
                    {
                        Id = existingTracks.Count + 1,
                        FilePath = filePath,
                        Title = string.IsNullOrWhiteSpace(tfile.Tag.Title) ? Path.GetFileNameWithoutExtension(filePath) : tfile.Tag.Title,
                        Artist = ArtistHelper.GetArtistsFromTag(tfile.Tag),
                        Album = string.IsNullOrWhiteSpace(tfile.Tag.Album) ? "Unknown Album" : tfile.Tag.Album,
                        Duration = tfile.Properties.Duration,
                        TrackNumber = (int)tfile.Tag.Track,
                        Year = (int)tfile.Tag.Year
                    };
                }
                catch
                {
                    match = new Track
                    {
                        Id = existingTracks.Count + 1,
                        FilePath = filePath,
                        Title = Path.GetFileNameWithoutExtension(filePath),
                        Artist = "Unknown Artist",
                        Album = "Unknown Album"
                    };
                }
            }

            await PlayTrackAsync(match);
            IsNowPlayingExpanded = true;
        }

        public void NavigateToArtist(string artistName)
        {
            CurrentSectionTitle = artistName;
            CurrentView = new ArtistDetailViewModel(_dbService, artistName);
        }

        public void NavigateToAlbum(string albumTitle, string? artistName = null)
        {
            CurrentSectionTitle = albumTitle;
            CurrentView = new AlbumDetailViewModel(_dbService, albumTitle, artistName);
        }

        public void NavigateToPlaylist(Playlist playlist)
        {
            CurrentSectionTitle = playlist.Name;
            CurrentView = new PlaylistDetailViewModel(_dbService, playlist);
        }

        public void NavigateToPlaylists()
        {
            CurrentSectionTitle = "Playlists";
            CurrentView = PlaylistsVm;
        }

        public void NavigateToAlbums()
        {
            CurrentSectionTitle = "Álbumes";
            CurrentView = AlbumsVm;
        }

        public void NavigateToArtists()
        {
            CurrentSectionTitle = "Artistas";
            CurrentView = ArtistsVm;
        }

        public async Task LoadGlobalPlaylistsAsync()
        {
            var playlists = await _dbService.GetAllPlaylistsAsync();
            RunOnUIThread(() =>
            {
                GlobalPlaylists.Clear();
                foreach (var p in playlists.Where(x => !x.IsCreateCard))
                {
                    GlobalPlaylists.Add(p);
                }
            });
        }

        public async Task PlayTrackAsync(Track track, List<Track>? contextQueue = null, bool isCrossfade = false)
        {
            if (contextQueue != null)
            {
                CurrentQueue = new ObservableCollection<Track>(contextQueue);
                CurrentQueueIndex = contextQueue.IndexOf(track);
            }
            else if (!CurrentQueue.Contains(track))
            {
                CurrentQueue.Add(track);
                CurrentQueueIndex = CurrentQueue.IndexOf(track);
            }
            else
            {
                CurrentQueueIndex = CurrentQueue.IndexOf(track);
            }

            CurrentTrack = track;
            TotalDurationSeconds = track.Duration.TotalSeconds;
            CurrentPositionSeconds = 0;

            await _audioEngine.LoadFileAsync(track.FilePath, isCrossfade);
            if (!isCrossfade)
            {
                await _audioEngine.PlayAsync();
            }

            IsPlaying = true;
            _timer.Start();

            _ = _dbService.RecordTrackPlayAsync(track);
            _homeVm?.OnTrackPlayedRealtime(track);
            UpdateAndroidForegroundService();
        }

        public async Task PlayNextAsync(bool isCrossfade = false)
        {
            if (CurrentQueue == null || CurrentQueue.Count == 0)
            {
                var allLibTracks = await _dbService.GetAllTracksAsync();
                if (allLibTracks.Count > 0)
                {
                    var randomTrack = allLibTracks[Random.Shared.Next(allLibTracks.Count)];
                    CurrentQueue = new ObservableCollection<Track> { randomTrack };
                    CurrentQueueIndex = 0;
                    await PlayTrackAsync(randomTrack, isCrossfade: isCrossfade);
                }
                return;
            }

            if (IsShuffle)
            {
                CurrentQueueIndex = Random.Shared.Next(CurrentQueue.Count);
            }
            else
            {
                if (CurrentQueueIndex + 1 >= CurrentQueue.Count)
                {
                    var allLibTracks = await _dbService.GetAllTracksAsync();
                    if (allLibTracks.Count > 0)
                    {
                        var candidates = allLibTracks.Where(t => t.FilePath != CurrentTrack?.FilePath).ToList();
                        if (candidates.Count == 0) candidates = allLibTracks;
                        var nextRandomTrack = candidates[Random.Shared.Next(candidates.Count)];

                        CurrentQueue.Add(nextRandomTrack);
                        CurrentQueueIndex = CurrentQueue.Count - 1;
                    }
                    else
                    {
                        CurrentQueueIndex = 0;
                    }
                }
                else
                {
                    CurrentQueueIndex++;
                }
            }

            if (CurrentQueueIndex >= 0 && CurrentQueueIndex < CurrentQueue.Count)
            {
                var nextTrack = CurrentQueue[CurrentQueueIndex];
                await PlayTrackAsync(nextTrack, isCrossfade: isCrossfade);
            }
        }

        public async Task PlayPreviousAsync()
        {
            if (CurrentQueue == null || CurrentQueue.Count == 0) return;

            if (CurrentPositionSeconds > 3.0 && CurrentTrack != null)
            {
                SeekTo(0);
                return;
            }

            CurrentQueueIndex--;
            if (CurrentQueueIndex < 0)
            {
                CurrentQueueIndex = CurrentQueue.Count - 1;
            }

            var prevTrack = CurrentQueue[CurrentQueueIndex];
            await PlayTrackAsync(prevTrack);
        }

        public void SeekTo(double seconds)
        {
            CurrentPositionSeconds = seconds;
            _audioEngine.SetPosition(TimeSpan.FromSeconds(seconds));
            if (IsLyricsVisible && CurrentLyricsLines.Count > 0)
            {
                UpdateActiveLyric();
            }
        }

        public void AddTrackNext(Track track)
        {
            if (track == null) return;
            int insertIndex = CurrentQueueIndex >= 0 && CurrentQueueIndex < CurrentQueue.Count
                ? CurrentQueueIndex + 1
                : CurrentQueue.Count;
            CurrentQueue.Insert(insertIndex, track);
        }

        public void AddTrackToQueue(Track track)
        {
            if (track == null) return;
            CurrentQueue.Add(track);
            if (CurrentTrack == null)
            {
                _ = PlayTrackAsync(track);
            }
        }

        public void RemoveTrackFromQueue(Track track)
        {
            if (track == null) return;
            CurrentQueue.Remove(track);
            SyncQueueAfterReorder();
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
        }

        public void SyncQueueAfterReorder()
        {
            if (CurrentTrack != null)
            {
                CurrentQueueIndex = CurrentQueue.IndexOf(CurrentTrack);
            }
            else
            {
                CurrentQueueIndex = -1;
            }
        }

        private async Task UpdateLikeStateAsync()
        {
            if (_currentTrack != null)
            {
                IsCurrentTrackLiked = await _dbService.IsTrackInPlaylistAsync("Yollotl", _currentTrack);
            }
            else
            {
                IsCurrentTrackLiked = false;
            }
        }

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
            var parsed = LrcService.Parse(lrcRaw);

            RunOnUIThread(() =>
            {
                CurrentLyricsLines.Clear();
                _activeLyricIndex = -1;
                foreach (var line in parsed)
                {
                    CurrentLyricsLines.Add(line);
                }
                OnPropertyChanged(nameof(HasLyrics));
                if (IsLyricsVisible)
                {
                    UpdateActiveLyric();
                }
            });
        }

        public void UpdateActiveLyric()
        {
            if (CurrentLyricsLines.Count == 0) return;
            var pos = TimeSpan.FromSeconds(CurrentPositionSeconds);
            var list = CurrentLyricsLines.ToList();
            int newIndex = LrcService.FindActiveIndex(list, pos);
            if (newIndex != _activeLyricIndex)
            {
                if (_activeLyricIndex >= 0 && _activeLyricIndex < CurrentLyricsLines.Count)
                {
                    CurrentLyricsLines[_activeLyricIndex].IsActive = false;
                }
                _activeLyricIndex = newIndex;
                if (_activeLyricIndex >= 0 && _activeLyricIndex < CurrentLyricsLines.Count)
                {
                    CurrentLyricsLines[_activeLyricIndex].IsActive = true;
                    LyricLineChanged?.Invoke(this, _activeLyricIndex);
                }
            }
        }

        public async Task ScanLibraryFolderAsync(string? folderPath)
        {
            if (IsScanning) return;

            try
            {
                IsScanning = true;
                ScanStatusText = "Buscando canciones...";

                var progress = new Progress<(int current, int total, string file)>(p =>
                {
                    ScanStatusText = $"Indexando ({p.current}/{p.total}): {p.file}";
                });

                await _libService.ScanFolderAsync(folderPath, progress);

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

            await LoadGlobalPlaylistsAsync();
            if (_libraryVm != null) await _libraryVm.LoadLibraryAsync(true);
            if (_homeVm != null) await _homeVm.LoadSuggestionsAsync(true);
            if (_albumsVm != null) await _albumsVm.LoadAlbumsAsync(true);
            if (_artistsVm != null) await _artistsVm.LoadArtistsAsync(true);
            if (_playlistsVm != null) await _playlistsVm.LoadPlaylistsAsync(true);
        }

        public void NotifyLyricsChanged(Track track)
        {
            if (track == null) return;
            RunOnUIThread(async () =>
            {
                if (CurrentTrack != null && (CurrentTrack.Id == track.Id || (!string.IsNullOrEmpty(CurrentTrack.FilePath) && CurrentTrack.FilePath.Equals(track.FilePath, StringComparison.OrdinalIgnoreCase))))
                {
                    await LoadLyricsForCurrentTrackAsync();
                }
            });
        }

        public void NotifyTrackMetadataChanged(Track updatedTrack, bool lyricsUpdated = false)
        {
            if (updatedTrack == null) return;

            RunOnUIThread(async () =>
            {
                if (CurrentTrack != null && (CurrentTrack.Id == updatedTrack.Id || (!string.IsNullOrEmpty(CurrentTrack.FilePath) && CurrentTrack.FilePath.Equals(updatedTrack.FilePath, StringComparison.OrdinalIgnoreCase))))
                {
                    CurrentTrack.Title = updatedTrack.Title;
                    CurrentTrack.Artist = updatedTrack.Artist;
                    CurrentTrack.Album = updatedTrack.Album;
                    CurrentTrack.Genre = updatedTrack.Genre;
                    CurrentTrack.Year = updatedTrack.Year;
                    CurrentTrack.TrackNumber = updatedTrack.TrackNumber;

                    if (!string.IsNullOrEmpty(updatedTrack.CoverImagePath))
                    {
                        CurrentTrack.CoverImagePath = updatedTrack.CoverImagePath;
                    }

                    OnPropertyChanged(nameof(CurrentTrack));
                    UpdateCurrentTrackTechnicalInfo();

                    if (lyricsUpdated)
                    {
                        await LoadLyricsForCurrentTrackAsync();
                    }
                }

                foreach (var qTrack in CurrentQueue)
                {
                    if (qTrack.Id == updatedTrack.Id || (!string.IsNullOrEmpty(qTrack.FilePath) && qTrack.FilePath.Equals(updatedTrack.FilePath, StringComparison.OrdinalIgnoreCase)))
                    {
                        qTrack.Title = updatedTrack.Title;
                        qTrack.Artist = updatedTrack.Artist;
                        qTrack.Album = updatedTrack.Album;
                        qTrack.Genre = updatedTrack.Genre;
                        qTrack.Year = updatedTrack.Year;
                        qTrack.TrackNumber = updatedTrack.TrackNumber;
                        if (!string.IsNullOrEmpty(updatedTrack.CoverImagePath))
                        {
                            qTrack.CoverImagePath = updatedTrack.CoverImagePath;
                        }
                    }
                }

                _homeVm?.NotifyTrackMetadataChanged(updatedTrack);
                if (_libraryVm != null)
                {
                    _libraryVm.UpdateTrackInRealTime(updatedTrack);
                }
                if (_albumsVm != null) await _albumsVm.LoadAlbumsAsync(force: true);
                if (_artistsVm != null) await _artistsVm.LoadArtistsAsync(force: true);
                if (_playlistsVm != null) await _playlistsVm.LoadPlaylistsAsync(force: true);
                UpdateAndroidForegroundService();
                NotifyAllDataChanged();
            });
        }

        private void UpdateAndroidForegroundService()
        {
#if ANDROID
            try
            {
                // CRITICAL FOR ANDROID 14/15/16:
                // Only start foreground service if track is selected AND audio is actually playing!
                // Calling StartForegroundService when no audio is playing throws ForegroundServiceStartNotAllowedException / SecurityException!
                if (!IsPlaying || CurrentTrack == null)
                {
                    return;
                }

                var context = Android.App.Application.Context;
                var serviceIntent = new Intent(context, typeof(KakiAudioService));
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    context.StartForegroundService(serviceIntent);
                }
                else
                {
                    context.StartService(serviceIntent);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainViewModel] Foreground Service start warning: {ex.Message}");
            }
#endif
        }
    }

    // Helper fallback timer when MAUI Application.Current is null
    internal class FallbackTimer : IDispatcherTimer
    {
        private readonly System.Timers.Timer _t = new();
        public TimeSpan Interval { get => TimeSpan.FromMilliseconds(_t.Interval); set => _t.Interval = value.TotalMilliseconds; }
        public bool IsRunning => _t.Enabled;
        public bool IsRepeating { get => _t.AutoReset; set => _t.AutoReset = value; }
        public event EventHandler? Tick;

        public FallbackTimer()
        {
            _t.Elapsed += (s, e) => Tick?.Invoke(this, EventArgs.Empty);
        }

        public void Start() => _t.Start();
        public void Stop() => _t.Stop();
    }
}
