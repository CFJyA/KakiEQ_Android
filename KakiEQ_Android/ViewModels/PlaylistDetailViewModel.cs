using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class PlaylistDetailViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;

        public Playlist CurrentPlaylist { get; }

        public string PlaylistName
        {
            get => CurrentPlaylist.Name;
            set
            {
                if (CurrentPlaylist.Name != value)
                {
                    CurrentPlaylist.Name = value;
                    OnPropertyChanged();
                    _ = SavePlaylistMetaAsync();
                }
            }
        }

        public string Description
        {
            get => CurrentPlaylist.Description ?? string.Empty;
            set
            {
                if (CurrentPlaylist.Description != value)
                {
                    CurrentPlaylist.Description = value;
                    OnPropertyChanged();
                    _ = SavePlaylistMetaAsync();
                }
            }
        }

        public string? CoverImagePath
        {
            get => CurrentPlaylist.CoverImagePath;
            set
            {
                if (CurrentPlaylist.CoverImagePath != value)
                {
                    CurrentPlaylist.CoverImagePath = value;
                    OnPropertyChanged();
                    _ = SavePlaylistMetaAsync();
                }
            }
        }

        public int TotalSongs => Tracks.Count;
        public int TotalTracks => Tracks.Count;
        public string TotalSongsText => $"PISTAS ({Tracks.Count})";
        public string SongCountText => $"{Tracks.Count} canciones";

        private string _totalLength = string.Empty;
        public string TotalLength
        {
            get => _totalLength;
            set { _totalLength = value; OnPropertyChanged(); }
        }

        public bool CanDelete => true;

        public ObservableCollection<Track> Tracks { get; } = new();

        public ICommand GoBackCommand { get; }
        public ICommand PlayAllCommand { get; }
        public ICommand RemoveTrackCommand { get; }
        public ICommand DeletePlaylistCommand { get; }

        public PlaylistDetailViewModel(DatabaseService dbService, Playlist playlist)
        {
            _dbService = dbService;
            CurrentPlaylist = playlist;

            GoBackCommand = new RelayCommand(() =>
            {
                MainViewModel.Instance?.NavigateToPlaylists();
            });

            PlayAllCommand = new RelayCommand(async () =>
            {
                if (Tracks.Any())
                {
                    await MainViewModel.Instance!.PlayTrackAsync(Tracks.First(), Tracks.ToList());
                }
            });

            RemoveTrackCommand = new RelayCommand(async trackObj =>
            {
                if (trackObj is Track track)
                {
                    await _dbService.RemoveTrackFromPlaylistAsync(CurrentPlaylist.Name, track);
                    await LoadPlaylistDetailsAsync();
                    if (MainViewModel.Instance != null)
                    {
                        await MainViewModel.Instance.LoadGlobalPlaylistsAsync();
                    }
                }
            });

            DeletePlaylistCommand = new RelayCommand(async () =>
            {
                if (!CanDelete) return;
                await _dbService.DeletePlaylistAsync(CurrentPlaylist.Id);
                if (MainViewModel.Instance != null)
                {
                    await MainViewModel.Instance.LoadGlobalPlaylistsAsync();
                    MainViewModel.Instance.NavigateToPlaylists();
                }
            });

            _ = LoadPlaylistDetailsAsync();
        }

        public async Task ReorderTracksAsync()
        {
            for (int i = 0; i < Tracks.Count; i++)
            {
                Tracks[i].DisplayIndex = i + 1;
            }

            CurrentPlaylist.TrackIds = Tracks.Select(t => t.Id).ToList();
            CurrentPlaylist.TrackFilePaths = Tracks.Where(t => !string.IsNullOrEmpty(t.FilePath)).Select(t => t.FilePath).ToList();
            CurrentPlaylist.TrackCount = Tracks.Count;

            await _dbService.UpdatePlaylistTracksOrderAsync(CurrentPlaylist.Name, Tracks);

            TimeSpan totalSpan = TimeSpan.FromSeconds(Tracks.Sum(t => t.Duration.TotalSeconds));
            TotalLength = $"{(int)totalSpan.TotalMinutes}m {totalSpan.Seconds}s";

            OnPropertyChanged(nameof(TotalSongs));
            OnPropertyChanged(nameof(TotalSongsText));
            OnPropertyChanged(nameof(SongCountText));
            OnPropertyChanged(nameof(TotalLength));
        }

        public async Task MoveTrackUpAsync(int index)
        {
            if (index > 0 && index < Tracks.Count)
            {
                var track = Tracks[index];
                Tracks.RemoveAt(index);
                Tracks.Insert(index - 1, track);
                await ReorderTracksAsync();
            }
        }

        public async Task MoveTrackDownAsync(int index)
        {
            if (index >= 0 && index < Tracks.Count - 1)
            {
                var track = Tracks[index];
                Tracks.RemoveAt(index);
                Tracks.Insert(index + 1, track);
                await ReorderTracksAsync();
            }
        }

        public async Task PickCoverImageAsync()
        {
            try
            {
                var result = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = "Seleccionar portada para la playlist",
                    FileTypes = FilePickerFileType.Images
                });

                if (result != null)
                {
                    string ext = System.IO.Path.GetExtension(result.FullPath);
                    if (string.IsNullOrEmpty(ext)) ext = ".jpg";
                    string destFolder = System.IO.Path.Combine(_dbService.DataFolder, "Playlists");
                    System.IO.Directory.CreateDirectory(destFolder);
                    string destFile = System.IO.Path.Combine(destFolder, $"cover_{CurrentPlaylist.Id}_{DateTime.Now.Ticks}{ext}");
                    System.IO.File.Copy(result.FullPath, destFile, true);

                    CoverImageHelper.Invalidate(destFile);
                    CoverImagePath = destFile;
                    await SavePlaylistMetaAsync();
                    if (MainViewModel.Instance != null)
                    {
                        await MainViewModel.Instance.LoadGlobalPlaylistsAsync();
                        MainViewModel.Instance.PlaylistsVM.LoadData();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PlaylistDetailVM] Error picking cover: {ex.Message}");
            }
        }

        public async Task RemoveCoverImageAsync()
        {
            CoverImagePath = null;
            await SavePlaylistMetaAsync();
            if (MainViewModel.Instance != null)
            {
                await MainViewModel.Instance.LoadGlobalPlaylistsAsync();
                MainViewModel.Instance.PlaylistsVM.LoadData();
            }
        }

        public async Task SavePlaylistMetaAsync()
        {
            await _dbService.UpdatePlaylistAsync(CurrentPlaylist);
            OnPropertyChanged(nameof(PlaylistName));
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(CoverImagePath));
            OnPropertyChanged(nameof(CurrentPlaylist));
        }

        public async Task RefreshDetailsAsync()
        {
            await LoadPlaylistDetailsAsync();
            OnPropertyChanged(nameof(CurrentPlaylist));
        }

        private async Task LoadPlaylistDetailsAsync()
        {
            var playlistTracks = await _dbService.GetTracksForPlaylistAsync(CurrentPlaylist.Name);

            RunOnUIThread(() =>
            {
                Tracks.Clear();
                for (int i = 0; i < playlistTracks.Count; i++)
                {
                    playlistTracks[i].DisplayIndex = i + 1;
                    Tracks.Add(playlistTracks[i]);
                }

                TimeSpan totalSpan = TimeSpan.FromSeconds(playlistTracks.Sum(t => t.Duration.TotalSeconds));
                TotalLength = $"{(int)totalSpan.TotalMinutes}m {totalSpan.Seconds}s";

                OnPropertyChanged(nameof(Tracks));
                OnPropertyChanged(nameof(TotalSongs));
                OnPropertyChanged(nameof(TotalSongsText));
                OnPropertyChanged(nameof(SongCountText));
                OnPropertyChanged(nameof(TotalLength));
                OnPropertyChanged(nameof(CurrentPlaylist));
            });
        }
    }
}
