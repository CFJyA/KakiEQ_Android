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
    public enum AlbumReleaseFilter
    {
        All,
        Singles,
        EPs,
        Albums
    }

    public class AlbumsViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;
        private List<AlbumItem> _allAlbums = new();

        public ObservableCollection<AlbumItem> Albums { get; } = new();

        private AlbumReleaseFilter _releaseFilter = AlbumReleaseFilter.All;
        public AlbumReleaseFilter ReleaseFilter
        {
            get => _releaseFilter;
            set
            {
                if (_releaseFilter != value)
                {
                    _releaseFilter = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsAllFilter));
                    OnPropertyChanged(nameof(IsSinglesFilter));
                    OnPropertyChanged(nameof(IsEpsFilter));
                    OnPropertyChanged(nameof(IsAlbumsFilter));
                    FilterAlbums();
                }
            }
        }

        public bool IsAllFilter => ReleaseFilter == AlbumReleaseFilter.All;
        public bool IsSinglesFilter => ReleaseFilter == AlbumReleaseFilter.Singles;
        public bool IsEpsFilter => ReleaseFilter == AlbumReleaseFilter.EPs;
        public bool IsAlbumsFilter => ReleaseFilter == AlbumReleaseFilter.Albums;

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
                    FilterAlbums();
                }
            }
        }

        public string TotalAlbumsCountFormatted => $"{Albums.Count} {(Albums.Count == 1 ? "lanzamiento" : "lanzamientos")}";

        public ICommand SetFilterCommand { get; }

        public AlbumsViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            SetFilterCommand = new RelayCommand<string>(filterStr =>
            {
                ReleaseFilter = filterStr?.ToUpperInvariant() switch
                {
                    "SINGLES" or "SENCILLOS" => AlbumReleaseFilter.Singles,
                    "EP" or "EPS" => AlbumReleaseFilter.EPs,
                    "ALBUMS" or "ÁLBUMES" or "ALBUMES" => AlbumReleaseFilter.Albums,
                    _ => AlbumReleaseFilter.All
                };
            });
            LoadData();
        }

        public void LoadData(bool force = false) => _ = LoadAlbumsAsync(force);

        public async Task LoadAlbumsAsync(bool force = false)
        {
            var tracks = await _dbService.GetAllTracksAsync(force);
            var albumList = await Task.Run(() => AlbumHelper.BuildAlbumItems(tracks));

            RunOnUIThread(() =>
            {
                _allAlbums = albumList;
                FilterAlbums();
            });
        }

        public void FilterAlbums()
        {
            IEnumerable<AlbumItem> query = _allAlbums;

            query = ReleaseFilter switch
            {
                AlbumReleaseFilter.Singles => query.Where(a => a.ReleaseType == ReleaseTypeHelper.TypeSingle),
                AlbumReleaseFilter.EPs => query.Where(a => a.ReleaseType == ReleaseTypeHelper.TypeEp),
                AlbumReleaseFilter.Albums => query.Where(a => a.ReleaseType == ReleaseTypeHelper.TypeAlbum),
                _ => query
            };

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                string q = SearchQuery.Trim();
                query = query.Where(a =>
                    a.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.ReleaseType.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.YearText.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            var filtered = query.ToList();
            Albums.Clear();
            foreach (var alb in filtered)
            {
                Albums.Add(alb);
            }
            OnPropertyChanged(nameof(TotalAlbumsCountFormatted));
        }
    }
}
