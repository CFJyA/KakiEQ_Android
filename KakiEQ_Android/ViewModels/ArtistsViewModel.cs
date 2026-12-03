using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class ArtistsViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;
        private List<ArtistItem> _allArtists = new();

        public BulkObservableCollection<ArtistItem> Artists { get; } = new();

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
                    FilterArtists();
                }
            }
        }

        public string TotalArtistsCountFormatted => $"{Artists.Count} {(Artists.Count == 1 ? "artista" : "artistas")}";

        public ArtistsViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            LoadData();
        }

        public void LoadData(bool force = false) => _ = LoadArtistsAsync(force);

        public async Task LoadArtistsAsync(bool force = false)
        {
            var tracks = await _dbService.GetAllTracksAsync(force);
            var albumItems = await Task.Run(() => AlbumHelper.BuildAlbumItems(tracks));

            var artistList = await Task.Run(() =>
            {
                var artistGroups = new Dictionary<string, (List<Track> tracks, string? cover)>(StringComparer.OrdinalIgnoreCase);

                foreach (var track in tracks)
                {
                    var trackArtists = ArtistHelper.SplitArtists(track.Artist);
                    if (trackArtists.Count == 0 && !string.IsNullOrWhiteSpace(track.Artist))
                        trackArtists.Add(track.Artist);

                    foreach (var artName in trackArtists)
                    {
                        if (string.IsNullOrWhiteSpace(artName)) continue;

                        if (!artistGroups.TryGetValue(artName, out var entry))
                        {
                            string? customPhoto = _dbService.GetArtistPhotoPath(artName);
                            string? cover = !string.IsNullOrEmpty(customPhoto) ? customPhoto : track.CoverImagePath;
                            entry = (new List<Track>(), cover);
                            artistGroups[artName] = entry;
                        }

                        entry.tracks.Add(track);
                        if (string.IsNullOrEmpty(entry.cover) && !string.IsNullOrEmpty(track.CoverImagePath))
                        {
                            entry.cover = track.CoverImagePath;
                            artistGroups[artName] = entry;
                        }
                    }
                }

                // Pre-index album counts in O(total album tracks) instead of O(artists * albums)
                var albumCountByArtist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var alb in albumItems)
                {
                    var albumArtists = new HashSet<string>(ArtistHelper.SplitArtists(alb.Artist), StringComparer.OrdinalIgnoreCase);
                    foreach (var t in alb.Tracks)
                    {
                        foreach (var a in ArtistHelper.SplitArtists(t.Artist)) albumArtists.Add(a);
                    }
                    foreach (var artName in albumArtists)
                    {
                        if (artistGroups.ContainsKey(artName) && AlbumHelper.AlbumBelongsToArtist(alb, artName))
                        {
                            albumCountByArtist[artName] = albumCountByArtist.GetValueOrDefault(artName) + 1;
                        }
                    }
                }

                var list = new List<ArtistItem>(artistGroups.Count);
                foreach (var kvp in artistGroups.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    int albumCount = albumCountByArtist.GetValueOrDefault(kvp.Key);
                    list.Add(new ArtistItem
                    {
                        Name = kvp.Key,
                        TrackCount = kvp.Value.tracks.Count,
                        AlbumCount = Math.Max(1, albumCount),
                        CoverImagePath = kvp.Value.cover
                    });
                }

                return list;
            });

            RunOnUIThread(() =>
            {
                _allArtists = artistList;
                FilterArtists();
            });
        }

        public void FilterArtists()
        {
            IEnumerable<ArtistItem> query = _allArtists;
            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                string q = SearchQuery.Trim();
                query = query.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            var filtered = query.ToList();
            Artists.ReplaceAll(filtered);
            OnPropertyChanged(nameof(TotalArtistsCountFormatted));
        }

        public void NotifyArtistPhotoChanged(string artistName, string photoPath)
        {
            if (string.IsNullOrWhiteSpace(artistName)) return;
            CoverImageHelper.Invalidate(photoPath);

            RunOnUIThread(() =>
            {
                var inAll = _allArtists.FirstOrDefault(a => a.Name.Equals(artistName, StringComparison.OrdinalIgnoreCase));
                if (inAll != null) inAll.CoverImagePath = photoPath;

                var inDisplay = Artists.FirstOrDefault(a => a.Name.Equals(artistName, StringComparison.OrdinalIgnoreCase));
                if (inDisplay != null)
                {
                    inDisplay.CoverImagePath = photoPath;
                    OnPropertyChanged(nameof(Artists));
                }
            });
        }
    }
}
