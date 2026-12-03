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
    public class PlaylistsViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;

        public ObservableCollection<Playlist> Playlists { get; } = new();

        public ICommand CreatePlaylistCommand { get; }

        public PlaylistsViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            CreatePlaylistCommand = new RelayCommand(async () => await CreatePlaylistAsync(null));
            LoadData();
        }

        public void LoadData(bool force = false) => _ = LoadPlaylistsAsync(force);

        public async Task LoadPlaylistsAsync(bool force = false)
        {
            var list = await _dbService.GetAllPlaylistsAsync(force);
            RunOnUIThread(() =>
            {
                Playlists.Clear();
                foreach (var item in list)
                {
                    Playlists.Add(item);
                }
            });
        }

        public async Task<Playlist> CreatePlaylistAsync(string? name = null, string? description = null, string? coverImagePath = null)
        {
            string finalName = string.IsNullOrWhiteSpace(name) ? $"Mi Playlist #{Playlists.Count + 1}" : name.Trim();
            var newPlaylist = new Playlist
            {
                Name = finalName,
                Description = description?.Trim() ?? string.Empty,
                CoverImagePath = coverImagePath
            };

            var created = await _dbService.CreatePlaylistWithTracksAsync(newPlaylist);
            InsertPlaylistInstant(created);
            await MainViewModel.Instance!.LoadGlobalPlaylistsAsync();
            return created;
        }

        public void InsertPlaylistInstant(Playlist playlist)
        {
            if (playlist == null || playlist.IsCreateCard) return;
            RunOnUIThread(() =>
            {
                if (!Playlists.Any(p => p.Id == playlist.Id && playlist.Id > 0))
                {
                    Playlists.Add(playlist);
                }
            });
        }

        public void UpdatePlaylistInstant(Playlist playlist)
        {
            if (playlist == null) return;
            RunOnUIThread(() =>
            {
                var existing = Playlists.FirstOrDefault(p => p.Id == playlist.Id || p.Name.Equals(playlist.Name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.Name = playlist.Name;
                    existing.Description = playlist.Description;
                    existing.CoverImagePath = playlist.CoverImagePath;
                    existing.TrackCount = playlist.TrackCount;
                    existing.TrackIds = playlist.TrackIds;
                    existing.TrackFilePaths = playlist.TrackFilePaths;
                    CoverImageHelper.Invalidate(playlist.CoverImagePath);
                    OnPropertyChanged(nameof(Playlists));
                }
            });
        }

        public void UpdatePlaylistStatsInstant(string playlistName, int count, string? firstCover)
        {
            RunOnUIThread(() =>
            {
                var existing = Playlists.FirstOrDefault(p => p.Name.Equals(playlistName, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.TrackCount = count;
                    if (!string.IsNullOrEmpty(firstCover) && string.IsNullOrEmpty(existing.CoverImagePath))
                    {
                        existing.CoverImagePath = firstCover;
                    }
                    OnPropertyChanged(nameof(Playlists));
                }
            });
        }

        public void RemovePlaylistInstant(Playlist playlist)
        {
            if (playlist == null) return;
            RunOnUIThread(() =>
            {
                var existing = Playlists.FirstOrDefault(p => p.Id == playlist.Id || p.Name.Equals(playlist.Name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) Playlists.Remove(existing);
            });
        }

        public async Task DeletePlaylistAsync(Playlist playlist)
        {
            if (playlist == null || playlist.Name.Equals("Yollotl", StringComparison.OrdinalIgnoreCase)) return;
            await _dbService.DeletePlaylistAsync(playlist.Name);
            RemovePlaylistInstant(playlist);
            await MainViewModel.Instance!.LoadGlobalPlaylistsAsync();
        }
    }
}
