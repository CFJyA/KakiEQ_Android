using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class LibraryViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;
        private List<Track> _allTracksCache = new();

        public ObservableCollection<Track> FilteredTracks { get; } = new();

        private string _searchQuery = string.Empty;
        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                if (_searchQuery != value)
                {
                    _searchQuery = value;
                    OnPropertyChanged();
                    ApplyFilterAndSort();
                }
            }
        }

        private int _selectedSortIndex = 0;
        public int SelectedSortIndex
        {
            get => _selectedSortIndex;
            set
            {
                if (_selectedSortIndex != value)
                {
                    _selectedSortIndex = value;
                    OnPropertyChanged();
                    ApplyFilterAndSort();
                }
            }
        }

        public ICommand ShuffleAllCommand { get; }

        public void Refresh(bool force = true) => _ = LoadLibraryAsync(force);
        public void LoadData(bool force = false) => _ = LoadLibraryAsync(force);

        public LibraryViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            ShuffleAllCommand = new RelayCommand(ShuffleAll);
            _ = LoadLibraryAsync(false);
        }

        public async Task LoadLibraryAsync(bool force = false)
        {
            if (!force && _allTracksCache.Count > 0 && FilteredTracks.Count > 0)
                return;

            _allTracksCache = await _dbService.GetAllTracksAsync(force);
            ApplyFilterAndSort();
        }

        private void ApplyFilterAndSort()
        {
            var query = _allTracksCache.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(_searchQuery))
            {
                query = query.Where(t =>
                    t.Title.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    t.Artist.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    t.Album.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase));
            }

            query = _selectedSortIndex switch
            {
                0 => query.OrderBy(t => t.Title),
                1 => query.OrderByDescending(t => t.Title),
                2 => query.OrderBy(t => t.Artist).ThenBy(t => t.Album).ThenBy(t => t.TrackNumber),
                3 => query.OrderByDescending(t => t.Year),
                4 => query.OrderByDescending(t => t.Duration),
                _ => query.OrderBy(t => t.Title)
            };

            var list = query.ToList();

            RunOnUIThread(() =>
            {
                FilteredTracks.Clear();
                foreach (var track in list)
                {
                    FilteredTracks.Add(track);
                }
                OnPropertyChanged(nameof(FilteredTracks));
                OnPropertyChanged(nameof(TotalTracksCount));
                OnPropertyChanged(nameof(TotalTracksCountFormatted));
            });
        }

        public int TotalTracksCount => FilteredTracks.Count;
        public string TotalTracksCountFormatted => $"{FilteredTracks.Count} canciones";

        public void UpdateTrackInRealTime(Track updatedTrack)
        {
            if (updatedTrack == null) return;
            var matchCache = _allTracksCache.FirstOrDefault(t => t.Id == updatedTrack.Id || (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(updatedTrack.FilePath, StringComparison.OrdinalIgnoreCase)));
            if (matchCache != null)
            {
                matchCache.Title = updatedTrack.Title;
                matchCache.Artist = updatedTrack.Artist;
                matchCache.Album = updatedTrack.Album;
                matchCache.Genre = updatedTrack.Genre;
                matchCache.Year = updatedTrack.Year;
                matchCache.TrackNumber = updatedTrack.TrackNumber;
                if (!string.IsNullOrEmpty(updatedTrack.CoverImagePath))
                {
                    matchCache.CoverImagePath = updatedTrack.CoverImagePath;
                }
            }

            var matchFiltered = FilteredTracks.FirstOrDefault(t => t.Id == updatedTrack.Id || (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(updatedTrack.FilePath, StringComparison.OrdinalIgnoreCase)));
            if (matchFiltered != null)
            {
                matchFiltered.Title = updatedTrack.Title;
                matchFiltered.Artist = updatedTrack.Artist;
                matchFiltered.Album = updatedTrack.Album;
                matchFiltered.Genre = updatedTrack.Genre;
                matchFiltered.Year = updatedTrack.Year;
                matchFiltered.TrackNumber = updatedTrack.TrackNumber;
                if (!string.IsNullOrEmpty(updatedTrack.CoverImagePath))
                {
                    matchFiltered.CoverImagePath = updatedTrack.CoverImagePath;
                }
            }

            OnPropertyChanged(nameof(FilteredTracks));
        }

        private void ShuffleAll()
        {
            if (!_allTracksCache.Any()) return;
            var rng = new Random();
            var shuffled = _allTracksCache.OrderBy(_ => rng.Next()).ToList();
            if (shuffled.Any())
            {
                _ = MainViewModel.Instance?.PlayTrackAsync(shuffled[0], shuffled);
            }
        }
    }
}
