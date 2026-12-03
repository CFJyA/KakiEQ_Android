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

        public BulkObservableCollection<Track> AllTracks { get; } = new();
        public ObservableCollection<Track> FilteredTracks { get; } = new();

        public static readonly string[] SortModeLabels =
        {
            "Título (A-Z)",
            "Título (Z-A)",
            "Artista / Álbum",
            "Año",
            "Duración",
            "BPM Progresivo",
            "Orden Armónico (Camelot)"
        };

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
                    FilterAndSortTracks();
                }
            }
        }

        private int _selectedSortIndex = 0;
        public int SelectedSortIndex
        {
            get => _selectedSortIndex;
            set
            {
                int clamped = Math.Clamp(value, 0, SortModeLabels.Length - 1);
                if (_selectedSortIndex != clamped)
                {
                    _selectedSortIndex = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SelectedSortLabel));
                    FilterAndSortTracks();
                }
            }
        }

        public string SelectedSortLabel => SortModeLabels[Math.Clamp(_selectedSortIndex, 0, SortModeLabels.Length - 1)];

        public string TotalSongsCountFormatted => $"{FilteredTracks.Count} {(FilteredTracks.Count == 1 ? "canción" : "canciones")}";

        public ICommand RefreshCommand { get; }
        public ICommand CycleSortCommand { get; }

        public LibraryViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            RefreshCommand = new RelayCommand(async () => await LoadLibraryAsync(force: true));
            CycleSortCommand = new RelayCommand(() =>
            {
                SelectedSortIndex = (SelectedSortIndex + 1) % SortModeLabels.Length;
            });
            LoadData();
        }

        public void LoadData(bool force = false) => _ = LoadLibraryAsync(force);

        public async Task LoadLibraryAsync(bool force = false)
        {
            var tracks = await _dbService.GetAllTracksAsync(force);

            RunOnUIThread(() =>
            {
                AllTracks.ReplaceAll(tracks);
                FilterAndSortTracks();
            });

            HarmonicAnalysisHelper.EnqueueTracksForAnalysis(tracks, _dbService, updatedTrack =>
            {
                RunOnUIThread(() => UpdateTrackInRealTime(updatedTrack));
            });
        }

        public void FilterAndSortTracks()
        {
            IEnumerable<Track> query = AllTracks;

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                string q = SearchQuery.Trim();
                query = query.Where(t =>
                    t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    t.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    t.AlbumArtist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    t.Album.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    t.Genre.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    t.CamelotKeyFormatted.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            List<Track> sorted = SelectedSortIndex switch
            {
                0 => query.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList(),
                1 => query.OrderByDescending(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList(),
                2 => query.OrderBy(t => t.Artist, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(t => int.TryParse(t.Disc, out int dn) ? dn : 999)
                          .ThenBy(t => t.Disc ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(t => t.TrackNumber).ToList(),
                3 => query.OrderByDescending(t => t.Year).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList(),
                4 => query.OrderByDescending(t => t.Duration).ToList(),
                5 => query.OrderBy(t => t.Bpm <= 0 ? 9999.0 : t.Bpm).ThenBy(t => t.CamelotKeyFormatted).ToList(),
                6 => HarmonicAnalysisHelper.SortTracksHarmonically(query),
                _ => query.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList()
            };

            FilteredTracks.Clear();
            foreach (var item in sorted)
            {
                FilteredTracks.Add(item);
            }
            OnPropertyChanged(nameof(TotalSongsCountFormatted));
        }

        public void UpdateTrackInRealTime(Track updatedTrack)
        {
            if (updatedTrack == null) return;
            for (int i = 0; i < AllTracks.Count; i++)
            {
                var existing = AllTracks[i];
                if (existing.Id == updatedTrack.Id || (!string.IsNullOrEmpty(existing.FilePath) && existing.FilePath.Equals(updatedTrack.FilePath, StringComparison.OrdinalIgnoreCase)))
                {
                    existing.Title = updatedTrack.Title;
                    existing.Artist = updatedTrack.Artist;
                    existing.AlbumArtist = updatedTrack.AlbumArtist;
                    existing.Album = updatedTrack.Album;
                    existing.Genre = updatedTrack.Genre;
                    existing.Year = updatedTrack.Year;
                    existing.TrackNumber = updatedTrack.TrackNumber;
                    existing.Disc = updatedTrack.Disc;
                    existing.ReleaseType = updatedTrack.RawReleaseType;
                    existing.Bpm = updatedTrack.Bpm;
                    existing.CamelotKey = updatedTrack.CamelotKey;
                    existing.HasUnembeddedMetadata = updatedTrack.HasUnembeddedMetadata;
                    if (!string.IsNullOrEmpty(updatedTrack.CoverImagePath))
                    {
                        existing.CoverImagePath = updatedTrack.CoverImagePath;
                    }
                    break;
                }
            }
            OnPropertyChanged(nameof(FilteredTracks));
        }
    }
}
