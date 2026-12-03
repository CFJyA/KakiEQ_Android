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
    public class AlbumDetailViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;

        public string AlbumTitle { get; }

        private string _artistName = string.Empty;
        public string ArtistName
        {
            get => _artistName;
            set { _artistName = value; OnPropertyChanged(); }
        }

        private string _yearText = string.Empty;
        public string YearText
        {
            get => _yearText;
            set { _yearText = value; OnPropertyChanged(); }
        }

        private string _releaseType = ReleaseTypeHelper.TypeAlbum;
        public string ReleaseType
        {
            get => _releaseType;
            set { _releaseType = value; OnPropertyChanged(); }
        }

        private string? _coverImagePath;
        public string? CoverImagePath
        {
            get => _coverImagePath;
            set
            {
                _coverImagePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CoverCardUrl));
            }
        }

        public string CoverCardUrl => CoverImageHelper.GetImageUrl(CoverImagePath, CoverImageSize.Hero);

        public int TotalSongs => Tracks.Count;
        public string TotalSongsText => $"PISTAS ({Tracks.Count})";

        private string _totalLength = string.Empty;
        public string TotalLength
        {
            get => _totalLength;
            set { _totalLength = value; OnPropertyChanged(); }
        }

        public bool HasMultipleDiscs { get; private set; }

        public ObservableCollection<Track> Tracks { get; } = new();
        public ObservableCollection<Track> DisplayTracks { get; } = new();
        public ObservableCollection<AlbumItem> OtherArtistAlbums { get; } = new();

        public ICommand GoBackCommand { get; }
        public ICommand PlayAllCommand { get; }

        public AlbumDetailViewModel(DatabaseService dbService, string albumTitle, string? artistName = null)
        {
            _dbService = dbService;
            AlbumTitle = albumTitle;
            ArtistName = artistName ?? string.Empty;

            GoBackCommand = new RelayCommand(() =>
            {
                MainViewModel.Instance?.NavigateToAlbums();
            });

            PlayAllCommand = new RelayCommand(async () =>
            {
                if (Tracks.Any())
                {
                    await MainViewModel.Instance!.PlayTrackAsync(Tracks.First(), Tracks.ToList());
                }
            });

            _ = LoadAlbumDetailsAsync();
        }

        public async Task LoadAlbumDetailsAsync()
        {
            var cachedAlbums = MainViewModel.Instance?.AlbumsVm.AllAlbums;
            System.Collections.Generic.IReadOnlyList<AlbumItem> builtAlbums;
            if (cachedAlbums != null && cachedAlbums.Count > 0)
            {
                builtAlbums = cachedAlbums;
            }
            else
            {
                var tracks = await _dbService.GetAllTracksAsync();
                builtAlbums = await Task.Run(() => AlbumHelper.BuildAlbumItems(tracks));
            }
            var targetAlbum = AlbumHelper.FindAlbumItem(builtAlbums, AlbumTitle, ArtistName);

            var albumTracks = targetAlbum?.Tracks ?? new System.Collections.Generic.List<Track>();
            var (flatOrdered, displayRows) = DiscMetadataHelper.BuildAlbumTrackLists(albumTracks);
            bool hasMultiDisc = displayRows.Any(r => r.IsDiscHeader);

            var primaryArtist = targetAlbum?.Artist ?? ArtistName;
            var otherAlbums = string.IsNullOrWhiteSpace(primaryArtist)
                ? new System.Collections.Generic.List<AlbumItem>()
                : builtAlbums.Where(a => !ReferenceEquals(a, targetAlbum) &&
                                         AlbumHelper.AlbumBelongsToArtist(a, primaryArtist))
                             .Take(10)
                             .ToList();

            RunOnUIThread(() =>
            {
                ArtistName = targetAlbum?.Artist ?? (string.IsNullOrWhiteSpace(ArtistName) ? "Artista" : ArtistName);
                YearText = targetAlbum != null && targetAlbum.Year > 0 ? targetAlbum.Year.ToString() : string.Empty;
                ReleaseType = targetAlbum?.ReleaseType ?? ReleaseTypeHelper.TypeAlbum;
                CoverImagePath = targetAlbum?.CoverImagePath;
                HasMultipleDiscs = hasMultiDisc;

                Tracks.Clear();
                foreach (var t in flatOrdered) Tracks.Add(t);

                DisplayTracks.Clear();
                foreach (var r in displayRows) DisplayTracks.Add(r);

                OtherArtistAlbums.Clear();
                foreach (var o in otherAlbums) OtherArtistAlbums.Add(o);

                var totalSec = flatOrdered.Sum(t => t.Duration.TotalSeconds);
                var ts = TimeSpan.FromSeconds(totalSec);
                TotalLength = ts.TotalHours >= 1
                    ? $"{(int)ts.TotalHours} h {ts.Minutes} m"
                    : $"{ts.Minutes} m {ts.Seconds} s";

                OnPropertyChanged(nameof(TotalSongs));
                OnPropertyChanged(nameof(TotalSongsText));
                OnPropertyChanged(nameof(HasMultipleDiscs));
            });
        }
    }
}
