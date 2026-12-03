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
using Microsoft.Maui.Media;
using Microsoft.Maui.Storage;

namespace KakiEQ_Android.ViewModels
{
    public class ArtistDetailViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;

        public string ArtistName { get; }

        private string _genre = string.Empty;
        public string Genre
        {
            get => _genre;
            set { _genre = value; OnPropertyChanged(); }
        }

        private string? _bannerImagePath;
        public string? BannerImagePath
        {
            get => _bannerImagePath;
            set
            {
                _bannerImagePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CoverImagePath));
                OnPropertyChanged(nameof(BannerCardUrl));
            }
        }

        public string? CoverImagePath => BannerImagePath;
        public string BannerCardUrl => CoverImageHelper.GetImageUrl(BannerImagePath, CoverImageSize.Hero);

        public int TotalAlbums => Albums.Count;
        public string TotalAlbumsText => $"ÁLBUMES ({Albums.Count})";
        public int TotalSongs => Tracks.Count;

        private string _totalLength = string.Empty;
        public string TotalLength
        {
            get => _totalLength;
            set { _totalLength = value; OnPropertyChanged(); }
        }

        public ObservableCollection<AlbumItem> Albums { get; } = new();
        public ObservableCollection<Track> SelectedAlbumTracks { get; } = new();
        public ObservableCollection<Track> SelectedAlbumDisplayTracks { get; } = new();
        public ObservableCollection<Track> Tracks { get; } = new();

        private AlbumItem? _selectedAlbum;
        public AlbumItem? SelectedAlbum
        {
            get => _selectedAlbum;
            set
            {
                if (_selectedAlbum != value)
                {
                    if (_selectedAlbum != null) _selectedAlbum.IsSelected = false;
                    _selectedAlbum = value;
                    if (_selectedAlbum != null) _selectedAlbum.IsSelected = true;
                    OnPropertyChanged();
                    LoadAlbumTracks(value);
                }
            }
        }

        public ICommand GoBackCommand { get; }
        public ICommand PlayAlbumCommand { get; }
        public ICommand PlayAllArtistCommand { get; }

        public ArtistDetailViewModel(DatabaseService dbService, string artistName)
        {
            _dbService = dbService;
            ArtistName = artistName;

            GoBackCommand = new RelayCommand(() =>
            {
                MainViewModel.Instance?.NavigateToArtists();
            });

            PlayAlbumCommand = new RelayCommand(async () =>
            {
                if (SelectedAlbumTracks.Any())
                {
                    await MainViewModel.Instance!.PlayTrackAsync(SelectedAlbumTracks.First(), SelectedAlbumTracks.ToList());
                }
            });

            PlayAllArtistCommand = new RelayCommand(async () =>
            {
                if (Tracks.Any())
                {
                    await MainViewModel.Instance!.PlayTrackAsync(Tracks.First(), Tracks.ToList());
                }
            });

            _ = LoadArtistDetailsAsync();
        }

        public async Task LoadArtistDetailsAsync()
        {
            var tracks = await _dbService.GetAllTracksAsync();
            var artistTracks = tracks.Where(t => ArtistHelper.TrackHasArtist(t, ArtistName)).ToList();

            var builtAllAlbums = await Task.Run(() => AlbumHelper.BuildAlbumItems(tracks));
            var artistAlbums = builtAllAlbums
                .Where(a => AlbumHelper.AlbumBelongsToArtist(a, ArtistName))
                .ToList();

            string? customPhoto = _dbService.GetArtistPhotoPath(ArtistName);
            string? cover = !string.IsNullOrEmpty(customPhoto)
                ? customPhoto
                : artistTracks.FirstOrDefault(t => !string.IsNullOrEmpty(t.CoverImagePath))?.CoverImagePath;

            var topGenre = artistTracks
                .Where(t => !string.IsNullOrEmpty(t.Genre) && t.Genre != "Unknown Genre")
                .GroupBy(t => t.Genre)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault()?.Key ?? "Música";

            RunOnUIThread(() =>
            {
                BannerImagePath = cover;
                Genre = topGenre;

                Tracks.Clear();
                foreach (var t in artistTracks) Tracks.Add(t);

                Albums.Clear();
                foreach (var alb in artistAlbums) Albums.Add(alb);

                SelectedAlbum = Albums.FirstOrDefault();

                var totalSec = artistTracks.Sum(t => t.Duration.TotalSeconds);
                var ts = TimeSpan.FromSeconds(totalSec);
                TotalLength = ts.TotalHours >= 1
                    ? $"{(int)ts.TotalHours} h {ts.Minutes} m"
                    : $"{ts.Minutes} m {ts.Seconds} s";

                OnPropertyChanged(nameof(TotalAlbums));
                OnPropertyChanged(nameof(TotalAlbumsText));
                OnPropertyChanged(nameof(TotalSongs));
            });
        }

        private void LoadAlbumTracks(AlbumItem? album)
        {
            SelectedAlbumTracks.Clear();
            SelectedAlbumDisplayTracks.Clear();
            if (album == null) return;

            var (flatOrdered, displayRows) = DiscMetadataHelper.BuildAlbumTrackLists(album.Tracks);
            foreach (var t in flatOrdered) SelectedAlbumTracks.Add(t);
            foreach (var r in displayRows) SelectedAlbumDisplayTracks.Add(r);
        }

        public async Task SetCustomArtistPhotoAsync(string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return;
            try
            {
                string savedPath = await Task.Run(() => _dbService.SaveArtistPhoto(ArtistName, imagePath));
                CoverImageHelper.Invalidate(savedPath);
                BannerImagePath = savedPath;
                MainViewModel.Instance?.NotifyArtistPhotoChanged(ArtistName, savedPath);
                MainViewModel.Instance?.ShowToast($"Foto de perfil de \"{ArtistName}\" actualizada");
            }
            catch { }
        }

        public async Task PickAndSaveArtistPhotoAsync()
        {
            try
            {
                var photo = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = $"Elegir foto para {ArtistName}",
                    FileTypes = FilePickerFileType.Images
                });

                if (photo == null) return;

                string ext = Path.GetExtension(photo.FileName);
                if (string.IsNullOrEmpty(ext)) ext = ".jpg";
                string tmp = Path.Combine(FileSystem.CacheDirectory, $"artist_pick_{Guid.NewGuid():N}{ext}");
                await using (var src = await photo.OpenReadAsync())
                await using (var dst = File.Create(tmp))
                {
                    await src.CopyToAsync(dst);
                }

                await SetCustomArtistPhotoAsync(tmp);
                try { File.Delete(tmp); } catch { }
            }
            catch { }
        }
    }
}
