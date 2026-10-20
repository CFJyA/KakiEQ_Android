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
    public class HomeViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;

        public ObservableCollection<Track> HistoryTracks { get; } = new();
        public ObservableCollection<Track> SuggestedTracks { get; } = new();
        public ObservableCollection<Track> FavoriteTracks { get; } = new();
        public ObservableCollection<Track> RecentlyAddedTracks { get; } = new();

        public ICommand RefreshSuggestionsCommand { get; }
        public ICommand PlayRandomCommand { get; }

        public HomeViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            RefreshSuggestionsCommand = new RelayCommand(async () => await LoadSuggestionsAsync());
            PlayRandomCommand = new RelayCommand(async () => await PlayRandomAsync());
            LoadData();
        }

        public void LoadData(bool force = false) => _ = LoadSuggestionsAsync(force);

        public async Task LoadSuggestionsAsync(bool force = false)
        {
            if (!force && (HistoryTracks.Count > 0 || SuggestedTracks.Count > 0 || FavoriteTracks.Count > 0))
                return;

            var allTracks = await _dbService.GetAllTracksAsync(force);
            if (allTracks.Count > 0)
            {
                var rng = new Random();

                // 1. Historial Musical
                var history = allTracks.Where(t => t.LastPlayed.HasValue)
                                       .OrderByDescending(t => t.LastPlayed)
                                       .Take(10).ToList();
                if (history.Count == 0)
                {
                    history = allTracks.Take(10).ToList();
                }

                // 2. Recomendados para ti
                var suggestions = allTracks.OrderBy(_ => rng.Next()).Take(20).ToList();

                // 3. Tus Favoritos (Prioritizes Yollotl liked songs)
                var likedTracks = await _dbService.GetTracksForPlaylistAsync("Yollotl");
                List<Track> favorites;
                if (likedTracks.Count > 0)
                {
                    favorites = likedTracks.Take(15).ToList();
                }
                else
                {
                    favorites = allTracks.Where(t => t.PlayCount > 0)
                                         .OrderByDescending(t => t.PlayCount)
                                         .Take(10).ToList();
                    if (favorites.Count == 0)
                    {
                        favorites = allTracks.OrderBy(_ => rng.Next()).Take(10).ToList();
                    }
                }

                // 4. Añadidos recientemente
                var recents = allTracks.OrderByDescending(t => t.DateAdded).Take(10).ToList();

                RunOnUIThread(() =>
                {
                    HistoryTracks.Clear();
                    foreach (var h in history) HistoryTracks.Add(h);

                    SuggestedTracks.Clear();
                    foreach (var s in suggestions) SuggestedTracks.Add(s);

                    FavoriteTracks.Clear();
                    foreach (var f in favorites) FavoriteTracks.Add(f);

                    RecentlyAddedTracks.Clear();
                    foreach (var r in recents) RecentlyAddedTracks.Add(r);

                    OnPropertyChanged(nameof(HistoryTracks));
                    OnPropertyChanged(nameof(SuggestedTracks));
                    OnPropertyChanged(nameof(FavoriteTracks));
                    OnPropertyChanged(nameof(RecentlyAddedTracks));
                });
            }
        }

        private async Task PlayRandomAsync()
        {
            var allTracks = await _dbService.GetAllTracksAsync();
            if (allTracks.Any())
            {
                var rng = new Random();
                int idx = rng.Next(allTracks.Count);
                if (MainViewModel.Instance != null)
                {
                    await MainViewModel.Instance.PlayTrackAsync(allTracks[idx], allTracks);
                }
            }
        }

        public void OnTrackPlayedRealtime(Track track)
        {
            if (track == null) return;
            RunOnUIThread(() =>
            {
                var match = HistoryTracks.FirstOrDefault(t => t.Id == track.Id || (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(track.FilePath, StringComparison.OrdinalIgnoreCase)));
                if (match != null)
                {
                    HistoryTracks.Remove(match);
                    match.LastPlayed = DateTime.Now;
                    match.PlayCount++;
                    HistoryTracks.Insert(0, match);
                }
                else
                {
                    track.LastPlayed = DateTime.Now;
                    HistoryTracks.Insert(0, track);
                    if (HistoryTracks.Count > 10)
                    {
                        HistoryTracks.RemoveAt(HistoryTracks.Count - 1);
                    }
                }
                OnPropertyChanged(nameof(HistoryTracks));
            });
        }

        public void NotifyTrackMetadataChanged(Track updatedTrack)
        {
            if (updatedTrack == null) return;
            RunOnUIThread(() =>
            {
                void UpdateTrackInCollection(ObservableCollection<Track> col)
                {
                    var match = col.FirstOrDefault(t => t.Id == updatedTrack.Id || (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(updatedTrack.FilePath, StringComparison.OrdinalIgnoreCase)));
                    if (match != null)
                    {
                        match.Title = updatedTrack.Title;
                        match.Artist = updatedTrack.Artist;
                        match.Album = updatedTrack.Album;
                        match.Genre = updatedTrack.Genre;
                        match.Year = updatedTrack.Year;
                        match.TrackNumber = updatedTrack.TrackNumber;
                        if (!string.IsNullOrEmpty(updatedTrack.CoverImagePath))
                        {
                            match.CoverImagePath = updatedTrack.CoverImagePath;
                        }
                    }
                }

                UpdateTrackInCollection(HistoryTracks);
                UpdateTrackInCollection(SuggestedTracks);
                UpdateTrackInCollection(FavoriteTracks);
                UpdateTrackInCollection(RecentlyAddedTracks);
            });
        }
    }
}
