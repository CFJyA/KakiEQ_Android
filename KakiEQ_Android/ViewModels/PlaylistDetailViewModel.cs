using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Data;
using Microsoft.Maui.Storage;

namespace KakiEQ_Android.ViewModels
{
    public enum PlaylistSortMode
    {
        Custom = 0,
        BpmAscending = 1,
        Harmonic = 2
    }

    public class PlaylistDetailViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;
        private List<Track> _customOrderTracks = new();

        public Playlist Playlist { get; private set; }

        public ObservableCollection<Track> Tracks { get; } = new();

        private PlaylistSortMode _sortMode = PlaylistSortMode.Custom;
        public PlaylistSortMode SortMode
        {
            get => _sortMode;
            set
            {
                if (_sortMode != value)
                {
                    _sortMode = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsCustomSort));
                    OnPropertyChanged(nameof(IsBpmSort));
                    OnPropertyChanged(nameof(IsHarmonicSort));
                    OnPropertyChanged(nameof(SortModeText));
                    ApplyCurrentSort();
                }
            }
        }

        public bool IsCustomSort => SortMode == PlaylistSortMode.Custom;
        public bool IsBpmSort => SortMode == PlaylistSortMode.BpmAscending;
        public bool IsHarmonicSort => SortMode == PlaylistSortMode.Harmonic;

        public string SortModeText => SortMode switch
        {
            PlaylistSortMode.BpmAscending => "BPM Progresivo",
            PlaylistSortMode.Harmonic => "Orden Armónico",
            _ => "Orden Personalizado"
        };

        public string PlaylistName
        {
            get => Playlist.Name;
            set
            {
                if (Playlist.Name != value)
                {
                    Playlist.Name = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CanDelete));
                    OnPropertyChanged(nameof(IsKronatlPlaylist));
                }
            }
        }

        public string Description
        {
            get => Playlist.Description;
            set
            {
                if (Playlist.Description != value)
                {
                    Playlist.Description = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? CoverImagePath
        {
            get => Playlist.CoverImagePath;
            set
            {
                Playlist.CoverImagePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CoverUrl));
            }
        }

        public string CoverUrl => CoverImageHelper.GetImageUrl(CoverImagePath, CoverImageSize.Hero);

        public bool IsKronatlPlaylist => Playlist.IsKronatlPlaylist;
        public bool CanDelete => !Playlist.Name.Equals("Yollotl", StringComparison.OrdinalIgnoreCase);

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

        public ICommand GoBackCommand { get; }
        public ICommand PlayAllCommand { get; }
        public ICommand RemoveTrackCommand { get; }
        public ICommand DeletePlaylistCommand { get; }
        public ICommand CycleSortModeCommand { get; }
        public ICommand OpenKronatlCodexCommand { get; }

        public PlaylistDetailViewModel(DatabaseService dbService, Playlist playlist)
        {
            _dbService = dbService;
            Playlist = playlist;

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

            RemoveTrackCommand = new RelayCommand<Track>(async track =>
            {
                if (track == null) return;
                await _dbService.RemoveTrackFromPlaylistAsync(Playlist.Name, track);
                Tracks.Remove(track);
                _customOrderTracks.Remove(track);
                UpdateStats();
                MainViewModel.Instance?.SyncPlaylistStatsInstant(Playlist.Name, Tracks.Count, Tracks.FirstOrDefault()?.CoverImagePath);
            });

            DeletePlaylistCommand = new RelayCommand(async () =>
            {
                if (!CanDelete) return;
                await _dbService.DeletePlaylistAsync(Playlist.Name);
                MainViewModel.Instance?.PlaylistsVm.RemovePlaylistInstant(Playlist);
                await MainViewModel.Instance!.LoadGlobalPlaylistsAsync();
                MainViewModel.Instance?.NavigateToPlaylists();
            });

            CycleSortModeCommand = new RelayCommand(() =>
            {
                SortMode = (PlaylistSortMode)(((int)SortMode + 1) % 3);
            });

            OpenKronatlCodexCommand = new RelayCommand(() =>
            {
                MainViewModel.Instance?.OpenKronatlCodexByPlaylistName(Playlist.Name);
            });

            _ = RefreshDetailsAsync();
        }

        public void SetSortMode(PlaylistSortMode mode) => SortMode = mode;

        public async Task RefreshDetailsAsync()
        {
            var latestList = await _dbService.GetAllPlaylistsAsync();
            var match = latestList.FirstOrDefault(p => p.Id == Playlist.Id || p.Name.Equals(Playlist.Name, StringComparison.OrdinalIgnoreCase));
            if (match != null) Playlist = match;

            var playlistTracks = await _dbService.GetTracksForPlaylistAsync(Playlist.Name);
            _customOrderTracks = playlistTracks.ToList();

            RunOnUIThread(() =>
            {
                ApplyCurrentSort();
                OnPropertyChanged(nameof(PlaylistName));
                OnPropertyChanged(nameof(Description));
                OnPropertyChanged(nameof(CoverImagePath));
                OnPropertyChanged(nameof(CoverUrl));
                OnPropertyChanged(nameof(IsKronatlPlaylist));
            });

            HarmonicAnalysisHelper.EnqueueTracksForAnalysis(playlistTracks, _dbService);
        }

        private void ApplyCurrentSort()
        {
            List<Track> sorted = SortMode switch
            {
                PlaylistSortMode.BpmAscending => _customOrderTracks
                    .OrderBy(t => t.Bpm <= 0 ? 9999.0 : t.Bpm)
                    .ThenBy(t => t.CamelotKeyFormatted)
                    .ToList(),
                PlaylistSortMode.Harmonic => HarmonicAnalysisHelper.SortTracksHarmonically(_customOrderTracks),
                _ => _customOrderTracks.ToList()
            };

            Tracks.Clear();
            foreach (var t in sorted) Tracks.Add(t);
            UpdateStats();
        }

        private void UpdateStats()
        {
            var totalSec = Tracks.Sum(t => t.Duration.TotalSeconds);
            var ts = TimeSpan.FromSeconds(totalSec);
            TotalLength = ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours} h {ts.Minutes} m"
                : $"{ts.Minutes} m {ts.Seconds} s";

            Playlist.TrackCount = Tracks.Count;
            OnPropertyChanged(nameof(TotalSongs));
            OnPropertyChanged(nameof(TotalTracks));
            OnPropertyChanged(nameof(TotalSongsText));
            OnPropertyChanged(nameof(SongCountText));
        }

        public async Task ReorderTracksAsync()
        {
            if (SortMode != PlaylistSortMode.Custom) return;
            _customOrderTracks = Tracks.ToList();
            await _dbService.UpdatePlaylistTracksOrderAsync(Playlist.Name, Tracks);
            MainViewModel.Instance?.SyncPlaylistStatsInstant(Playlist.Name, Tracks.Count, Tracks.FirstOrDefault()?.CoverImagePath);
        }

        public async Task MoveTrackUpAsync(int index)
        {
            if (SortMode != PlaylistSortMode.Custom) SortMode = PlaylistSortMode.Custom;
            if (index <= 0 || index >= Tracks.Count) return;
            var item = Tracks[index];
            Tracks.RemoveAt(index);
            Tracks.Insert(index - 1, item);
            await ReorderTracksAsync();
        }

        public async Task MoveTrackDownAsync(int index)
        {
            if (SortMode != PlaylistSortMode.Custom) SortMode = PlaylistSortMode.Custom;
            if (index < 0 || index >= Tracks.Count - 1) return;
            var item = Tracks[index];
            Tracks.RemoveAt(index);
            Tracks.Insert(index + 1, item);
            await ReorderTracksAsync();
        }

        public async Task PickCoverImageAsync()
        {
            try
            {
                var file = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = "Seleccionar portada de Playlist",
                    FileTypes = FilePickerFileType.Images
                });

                if (file == null) return;

                var coversFolder = Path.Combine(_dbService.DataFolder, "Covers", "Playlists");
                Directory.CreateDirectory(coversFolder);
                string ext = Path.GetExtension(file.FileName);
                if (string.IsNullOrEmpty(ext)) ext = ".jpg";
                string destPath = Path.Combine(coversFolder, $"pl_{Playlist.Id}_{DateTime.Now.Ticks}{ext}");

                await using (var src = await file.OpenReadAsync())
                await using (var dst = File.Create(destPath))
                {
                    await src.CopyToAsync(dst);
                }

                CoverImageHelper.Invalidate(Playlist.CoverImagePath);
                CoverImagePath = destPath;
                await SavePlaylistMetaAsync();
            }
            catch { }
        }

        public async Task RemoveCoverImageAsync()
        {
            CoverImageHelper.Invalidate(Playlist.CoverImagePath);
            CoverImagePath = null;
            await SavePlaylistMetaAsync();
        }

        public async Task SavePlaylistMetaAsync()
        {
            await _dbService.UpdatePlaylistAsync(Playlist);
            MainViewModel.Instance?.PlaylistsVm.UpdatePlaylistInstant(Playlist);
            await MainViewModel.Instance!.LoadGlobalPlaylistsAsync();
        }
    }
}
