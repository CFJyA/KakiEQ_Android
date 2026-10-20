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

        public void LoadData(bool force = false) => _ = LoadPlaylistsAsync(force);

        public PlaylistsViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            CreatePlaylistCommand = new RelayCommand(async () => await CreatePlaylistAsync());
            _ = LoadPlaylistsAsync(false);
        }

        public async Task LoadPlaylistsAsync(bool force = false)
        {
            if (!force && Playlists.Count > 0)
                return;

            var playlists = await _dbService.GetAllPlaylistsAsync(force);
            RunOnUIThread(() =>
            {
                Playlists.Clear();
                foreach (var p in playlists.Where(x => !x.IsCreateCard))
                {
                    Playlists.Add(p);
                }
                OnPropertyChanged(nameof(Playlists));
            });
        }

        public async Task CreatePlaylistAsync(string? name = null)
        {
            int realCount = Playlists.Count(p => !p.IsCreateCard);
            string playlistName = string.IsNullOrWhiteSpace(name) ? $"Playlist {realCount + 1}" : name;
            var newPlaylist = new Playlist { Name = playlistName, TrackCount = 0 };
            await _dbService.AddPlaylistAsync(newPlaylist);
            await LoadPlaylistsAsync(force: true);
            if (MainViewModel.Instance != null)
            {
                await MainViewModel.Instance.LoadGlobalPlaylistsAsync();
            }
        }

        public async Task DeletePlaylistAsync(Playlist playlist)
        {
            if (playlist == null || playlist.IsCreateCard) return;
            RunOnUIThread(() =>
            {
                var match = Playlists.FirstOrDefault(p => p.Id == playlist.Id || p.Name.Equals(playlist.Name, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    Playlists.Remove(match);
                }
            });
            await _dbService.DeletePlaylistAsync(playlist.Id);
            await _dbService.DeletePlaylistAsync(playlist.Name);
            await LoadPlaylistsAsync(force: true);
            if (MainViewModel.Instance != null)
            {
                await MainViewModel.Instance.LoadGlobalPlaylistsAsync();
            }
        }
    }
}
