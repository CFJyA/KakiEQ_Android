using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Audio;
using KakiEQ_Android.Services.Data;

namespace KakiEQ_Android.ViewModels
{
    public class MetadataViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;
        private List<Track> _allTracks = new();

        public ObservableCollection<Track> FilteredTracks { get; } = new();

        private Track? _selectedTrack;
        public Track? SelectedTrack
        {
            get => _selectedTrack;
            set
            {
                _selectedTrack = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedTrack));
                LoadSelectedTrackDetails();
            }
        }

        public bool HasSelectedTrack => SelectedTrack != null;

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
                    FilterTracks();
                }
            }
        }

        // Editable Tag Properties
        private string _editTitle = string.Empty;
        public string EditTitle { get => _editTitle; set { _editTitle = value; OnPropertyChanged(); } }

        private string _editArtist = string.Empty;
        public string EditArtist { get => _editArtist; set { _editArtist = value; OnPropertyChanged(); } }

        private string _editAlbum = string.Empty;
        public string EditAlbum { get => _editAlbum; set { _editAlbum = value; OnPropertyChanged(); } }

        private string _editGenre = string.Empty;
        public string EditGenre { get => _editGenre; set { _editGenre = value; OnPropertyChanged(); } }

        private int _editYear;
        public int EditYear { get => _editYear; set { _editYear = value; OnPropertyChanged(); } }

        private int _editTrackNumber;
        public int EditTrackNumber { get => _editTrackNumber; set { _editTrackNumber = value; OnPropertyChanged(); } }

        private string? _editCoverPath;
        public string? EditCoverPath { get => _editCoverPath; set { _editCoverPath = value; OnPropertyChanged(); } }

        // LRC Lyrics Properties
        private string _editLrcRaw = string.Empty;
        public string EditLrcRaw { get => _editLrcRaw; set { _editLrcRaw = value; OnPropertyChanged(); } }

        public ObservableCollection<LrcLine> LrcLines { get; } = new();

        private string _statusMessage = string.Empty;
        public string StatusMessage { get => _statusMessage; set { _statusMessage = value; OnPropertyChanged(); } }

        public ICommand SaveMetadataCommand { get; }
        public ICommand SaveLrcCommand { get; }
        public ICommand AdjustAllLyricsTimeCommand { get; }

        public MetadataViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            SaveMetadataCommand = new RelayCommand(async () => await SaveMetadataAsync());
            SaveLrcCommand = new RelayCommand(async () => await SaveLrcAsync());
            AdjustAllLyricsTimeCommand = new RelayCommand(param =>
            {
                if (param is double secondsOffset)
                {
                    AdjustAllLyrics(secondsOffset);
                }
            });
            _ = LoadTracksAsync();
        }

        public async Task LoadTracksAsync(Track? initial = null)
        {
            _allTracks = await _dbService.GetAllTracksAsync();
            for (int i = 0; i < _allTracks.Count; i++)
            {
                _allTracks[i].DisplayIndex = i + 1;
            }
            FilterTracks();

            if (initial != null)
            {
                SelectedTrack = _allTracks.FirstOrDefault(t => t.Id == initial.Id || t.FilePath == initial.FilePath);
            }
            else if (_allTracks.Count > 0 && SelectedTrack == null)
            {
                SelectedTrack = _allTracks.First();
            }
        }

        private void FilterTracks()
        {
            string q = (_searchQuery ?? string.Empty).Trim().ToLowerInvariant();
            var list = string.IsNullOrEmpty(q)
                ? _allTracks
                : _allTracks.Where(t =>
                    t.Title.ToLowerInvariant().Contains(q) ||
                    t.Artist.ToLowerInvariant().Contains(q) ||
                    t.Album.ToLowerInvariant().Contains(q)).ToList();

            FilteredTracks.Clear();
            foreach (var t in list) FilteredTracks.Add(t);
        }

        private async void LoadSelectedTrackDetails()
        {
            if (SelectedTrack == null)
            {
                EditTitle = string.Empty;
                EditArtist = string.Empty;
                EditAlbum = string.Empty;
                EditGenre = string.Empty;
                EditYear = 0;
                EditTrackNumber = 0;
                EditCoverPath = null;
                EditLrcRaw = string.Empty;
                LrcLines.Clear();
                return;
            }

            EditTitle = SelectedTrack.Title;
            EditArtist = SelectedTrack.Artist;
            EditAlbum = SelectedTrack.Album;
            EditGenre = SelectedTrack.Genre;
            EditYear = SelectedTrack.Year;
            EditTrackNumber = SelectedTrack.TrackNumber;
            EditCoverPath = SelectedTrack.CoverImagePath;

            string? lrc = await LrcService.LoadRawLrcForTrackAsync(SelectedTrack);
            EditLrcRaw = lrc ?? string.Empty;

            var parsed = LrcService.Parse(lrc);
            LrcLines.Clear();
            foreach (var line in parsed) LrcLines.Add(line);
        }

        public async Task PickCoverImageAsync()
        {
            try
            {
                var result = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = "Selecciona portada de la canción",
                    FileTypes = FilePickerFileType.Images
                });

                if (result != null)
                {
                    string ext = Path.GetExtension(result.FullPath);
                    if (string.IsNullOrEmpty(ext)) ext = ".jpg";
                    string tempCover = Path.Combine(FileSystem.CacheDirectory, $"cover_edit_{Guid.NewGuid():N}{ext}");
                    using (var stream = await result.OpenReadAsync())
                    using (var fs = File.Create(tempCover))
                    {
                        await stream.CopyToAsync(fs);
                    }

                    EditCoverPath = tempCover;
                    OnPropertyChanged(nameof(EditCoverPath));
                }
            }
            catch (Exception ex)
            {
                StatusMessage = "Error al seleccionar imagen: " + ex.Message;
            }
        }

        public async Task SaveMetadataAsync()
        {
            if (SelectedTrack == null || string.IsNullOrEmpty(SelectedTrack.FilePath) || !File.Exists(SelectedTrack.FilePath))
            {
                StatusMessage = "No se puede guardar: archivo no encontrado.";
                return;
            }

            try
            {
                await Task.Run(() =>
                {
                    using var tfile = TagLib.File.Create(SelectedTrack.FilePath);
                    tfile.Tag.Title = EditTitle;
                    tfile.Tag.Album = EditAlbum;
                    tfile.Tag.Genres = string.IsNullOrWhiteSpace(EditGenre) ? Array.Empty<string>() : new[] { EditGenre };
                    tfile.Tag.Year = (uint)Math.Max(0, EditYear);
                    tfile.Tag.Track = (uint)Math.Max(0, EditTrackNumber);

                    var artists = ArtistHelper.SplitArtists(EditArtist);
                    tfile.Tag.Performers = artists.ToArray();

                    if (!string.IsNullOrEmpty(EditCoverPath) && File.Exists(EditCoverPath))
                    {
                        var pic = new TagLib.Picture(EditCoverPath);
                        tfile.Tag.Pictures = new TagLib.IPicture[] { pic };
                    }
                    else if (string.IsNullOrEmpty(EditCoverPath))
                    {
                        tfile.Tag.Pictures = Array.Empty<TagLib.IPicture>();
                    }

                    tfile.Save();
                });

                string? finalCoverPath = EditCoverPath;
                if (!string.IsNullOrEmpty(EditCoverPath) && File.Exists(EditCoverPath))
                {
                    try
                    {
                        string baseFolder = FileSystem.AppDataDirectory;
                        var cacheFolder = Path.Combine(baseFolder, "Covers");
                        Directory.CreateDirectory(cacheFolder);
                        using var md5 = System.Security.Cryptography.MD5.Create();
                        string safeKey = $"{EditArtist.Trim().ToLowerInvariant()}_{EditAlbum.Trim().ToLowerInvariant()}";
                        byte[] hashBytes = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(safeKey));
                        string hashFileName = Convert.ToHexString(hashBytes).ToLowerInvariant();
                        string destCover = Path.Combine(cacheFolder, $"{hashFileName}.jpg");
                        File.Copy(EditCoverPath, destCover, true);
                        finalCoverPath = destCover;
                    }
                    catch { }
                }

                CoverImageHelper.Invalidate(SelectedTrack.CoverImagePath);
                CoverImageHelper.Invalidate(finalCoverPath);

                SelectedTrack.Title = EditTitle;
                SelectedTrack.Artist = EditArtist;
                SelectedTrack.Album = EditAlbum;
                SelectedTrack.Genre = EditGenre;
                SelectedTrack.Year = EditYear;
                SelectedTrack.TrackNumber = EditTrackNumber;
                SelectedTrack.CoverImagePath = finalCoverPath;
                EditCoverPath = finalCoverPath;

                var allTracks = await _dbService.GetAllTracksAsync();
                var match = allTracks.FirstOrDefault(t => t.Id == SelectedTrack.Id || t.FilePath == SelectedTrack.FilePath);
                if (match != null)
                {
                    match.Title = EditTitle;
                    match.Artist = EditArtist;
                    match.Album = EditAlbum;
                    match.Genre = EditGenre;
                    match.Year = EditYear;
                    match.TrackNumber = EditTrackNumber;
                    match.CoverImagePath = finalCoverPath;
                    await _dbService.InsertTracksAsync(allTracks);
                }

                MainViewModel.Instance?.NotifyTrackMetadataChanged(SelectedTrack);
                StatusMessage = "Metadatos y portada guardados correctamente.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error al guardar: {ex.Message}";
            }
        }

        public async Task SaveLrcAsync()
        {
            if (SelectedTrack == null) return;

            try
            {
                string content = EditLrcRaw;
                if (LrcLines.Count > 0 && string.IsNullOrWhiteSpace(content))
                {
                    content = LrcService.Format(LrcLines, EditTitle, EditArtist, EditAlbum);
                }

                await LrcService.SaveLrcForTrackAsync(SelectedTrack, content);
                var parsed = LrcService.Parse(content);
                LrcLines.Clear();
                foreach (var line in parsed) LrcLines.Add(line);

                MainViewModel.Instance?.NotifyLyricsChanged(SelectedTrack);
                StatusMessage = "Letras sincronizadas guardadas correctamente.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error al guardar letras: {ex.Message}";
            }
        }

        public void AdjustAllLyrics(double secondsOffset)
        {
            if (LrcLines.Count == 0) return;
            var offset = TimeSpan.FromSeconds(secondsOffset);
            foreach (var line in LrcLines)
            {
                var newTime = line.Timestamp + offset;
                line.Timestamp = newTime < TimeSpan.Zero ? TimeSpan.Zero : newTime;
            }
            EditLrcRaw = LrcService.Format(LrcLines, EditTitle, EditArtist, EditAlbum);
        }

        public void AdjustSingleLine(LrcLine line, double secondsOffset)
        {
            var newTime = line.Timestamp + TimeSpan.FromSeconds(secondsOffset);
            line.Timestamp = newTime < TimeSpan.Zero ? TimeSpan.Zero : newTime;
            EditLrcRaw = LrcService.Format(LrcLines, EditTitle, EditArtist, EditAlbum);
        }

        public string LrcRawText
        {
            get => EditLrcRaw;
            set => EditLrcRaw = value;
        }

        public void AdjustOffset(double secondsOffset) => AdjustAllLyrics(secondsOffset);
    }
}
