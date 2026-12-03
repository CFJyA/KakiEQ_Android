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
        private KronatlService? _kronatlService;

        public ObservableCollection<Track> HistoryTracks { get; } = new();
        public ObservableCollection<Track> SuggestedTracks { get; } = new();
        public ObservableCollection<Track> FavoriteTracks { get; } = new();
        public ObservableCollection<Track> RecentlyAddedTracks { get; } = new();

        private KronatlSeason? _activeKronatlSeason;
        public KronatlSeason? ActiveKronatlSeason
        {
            get => _activeKronatlSeason;
            set
            {
                if (_activeKronatlSeason != value)
                {
                    _activeKronatlSeason = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasActiveKronatlSeason));
                }
            }
        }

        public bool HasActiveKronatlSeason => ActiveKronatlSeason != null;

        public ICommand RefreshSuggestionsCommand { get; }
        public ICommand PlayRandomCommand { get; }
        public ICommand OpenActiveKronatlCommand { get; }

        public HomeViewModel(DatabaseService dbService, KronatlService? kronatlService = null)
        {
            _dbService = dbService;
            _kronatlService = kronatlService;
            RefreshSuggestionsCommand = new RelayCommand(async () => await LoadSuggestionsAsync(force: true));
            PlayRandomCommand = new RelayCommand(async () => await PlayRandomAsync());
            OpenActiveKronatlCommand = new RelayCommand(() =>
            {
                if (ActiveKronatlSeason != null)
                    MainViewModel.Instance?.OpenKronatlCodex(ActiveKronatlSeason);
                else
                    MainViewModel.Instance?.NavigateKronatlCommand.Execute(null);
            });
            LoadData();
        }

        public void SetKronatlService(KronatlService service) => _kronatlService = service;

        public void LoadData(bool force = false) => _ = LoadSuggestionsAsync(force);

        public async Task LoadSuggestionsAsync(bool force = false)
        {
            if (!force && (HistoryTracks.Count > 0 || SuggestedTracks.Count > 0 || FavoriteTracks.Count > 0))
                return;

            var allTracks = await _dbService.GetAllTracksAsync(force);
            if (allTracks.Count > 0)
            {
                var rng = new Random();

                var history = allTracks.Where(t => t.LastPlayed.HasValue)
                                       .OrderByDescending(t => t.LastPlayed)
                                       .Take(10).ToList();
                if (history.Count == 0)
                {
                    history = allTracks.Take(10).ToList();
                }

                var suggestions = allTracks.OrderBy(_ => rng.Next()).Take(20).ToList();

                var likedTracks = await _dbService.GetTracksForPlaylistAsync("Yollotl");
                var favorites = likedTracks.Count > 0
                    ? likedTracks.OrderByDescending(t => t.PlayCount).Take(10).ToList()
                    : allTracks.OrderByDescending(t => t.PlayCount).Take(10).ToList();

                var recent = allTracks.OrderByDescending(t => t.DateAdded)
                                      .ThenByDescending(t => t.Id)
                                      .Take(10).ToList();

                RunOnUIThread(() =>
                {
                    HistoryTracks.Clear();
                    foreach (var t in history) HistoryTracks.Add(t);

                    SuggestedTracks.Clear();
                    foreach (var t in suggestions) SuggestedTracks.Add(t);

                    FavoriteTracks.Clear();
                    foreach (var t in favorites) FavoriteTracks.Add(t);

                    RecentlyAddedTracks.Clear();
                    foreach (var t in recent) RecentlyAddedTracks.Add(t);
                });
            }

            if (_kronatlService != null)
            {
                _ = RefreshKronatlBannerAsync(allTracks);
            }
        }

        public async Task RefreshKronatlBannerAsync(System.Collections.Generic.List<Track>? tracks = null)
        {
            if (_kronatlService == null) return;
            try
            {
                var lib = tracks ?? await _dbService.GetAllTracksAsync();
                var active = await _kronatlService.GetActiveNotificationSeasonAsync(lib);
                RunOnUIThread(() => ActiveKronatlSeason = active);
            }
            catch { }
        }

        public void OnTrackPlayedRealtime(Track playedTrack)
        {
            if (playedTrack == null) return;
            RunOnUIThread(() =>
            {
                var existing = HistoryTracks.FirstOrDefault(t =>
                    (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(playedTrack.FilePath, StringComparison.OrdinalIgnoreCase)) ||
                    t.Id == playedTrack.Id);

                if (existing != null)
                {
                    HistoryTracks.Remove(existing);
                }

                HistoryTracks.Insert(0, playedTrack);
                while (HistoryTracks.Count > 10)
                {
                    HistoryTracks.RemoveAt(HistoryTracks.Count - 1);
                }
            });
        }

        public async Task PlayRandomAsync()
        {
            var allTracks = await _dbService.GetAllTracksAsync();
            if (allTracks.Count == 0) return;
            var rng = new Random();
            var shuffled = allTracks.OrderBy(_ => rng.Next()).ToList();
            if (MainViewModel.Instance != null)
            {
                MainViewModel.Instance.IsShuffle = true;
                await MainViewModel.Instance.PlayTrackAsync(shuffled[0], shuffled);
            }
        }

        public void NotifyTrackMetadataChanged(Track updated)
        {
            if (updated == null) return;
            RunOnUIThread(() =>
            {
                void UpdateIn(ObservableCollection<Track> list)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var t = list[i];
                        if ((!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(updated.FilePath, StringComparison.OrdinalIgnoreCase)) ||
                            t.Id == updated.Id)
                        {
                            t.Title = updated.Title;
                            t.Artist = updated.Artist;
                            t.AlbumArtist = updated.AlbumArtist;
                            t.Album = updated.Album;
                            t.Genre = updated.Genre;
                            t.Year = updated.Year;
                            t.Disc = updated.Disc;
                            t.ReleaseType = updated.RawReleaseType;
                            t.Bpm = updated.Bpm;
                            t.CamelotKey = updated.CamelotKey;
                            t.TrackNumber = updated.TrackNumber;
                            t.CoverImagePath = updated.CoverImagePath;
                        }
                    }
                }

                UpdateIn(HistoryTracks);
                UpdateIn(SuggestedTracks);
                UpdateIn(FavoriteTracks);
                UpdateIn(RecentlyAddedTracks);
            });
        }
    }
}
