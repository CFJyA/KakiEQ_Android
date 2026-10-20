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

        // --- Editable Tag Properties (Desktop Parity) ---
        private string _editTitle = string.Empty;
        public string EditTitle { get => _editTitle; set { _editTitle = value; OnPropertyChanged(); } }

        private string _editArtist = string.Empty;
        public string EditArtist { get => _editArtist; set { _editArtist = value; OnPropertyChanged(); } }

        private string _editAlbum = string.Empty;
        public string EditAlbum { get => _editAlbum; set { _editAlbum = value; OnPropertyChanged(); } }

        private string _editAlbumArtist = string.Empty;
        public string EditAlbumArtist { get => _editAlbumArtist; set { _editAlbumArtist = value; OnPropertyChanged(); } }

        private string _editComposer = string.Empty;
        public string EditComposer { get => _editComposer; set { _editComposer = value; OnPropertyChanged(); } }

        private string _editGenre = string.Empty;
        public string EditGenre { get => _editGenre; set { _editGenre = value; OnPropertyChanged(); } }

        private int _editYear;
        public int EditYear { get => _editYear; set { _editYear = value; OnPropertyChanged(); } }

        private int _editTrackNumber;
        public int EditTrackNumber { get => _editTrackNumber; set { _editTrackNumber = value; OnPropertyChanged(); } }

        private int _editDiscNumber;
        public int EditDiscNumber { get => _editDiscNumber; set { _editDiscNumber = value; OnPropertyChanged(); } }

        private string? _editCoverPath;
        public string? EditCoverPath { get => _editCoverPath; set { _editCoverPath = value; OnPropertyChanged(); } }

        // --- Format & Technical Info Badges ---
        private string _formatBadge = "AUDIO";
        public string FormatBadge { get => _formatBadge; set { _formatBadge = value; OnPropertyChanged(); } }

        private string _tagTypeText = "ID3 / Metadatos";
        public string TagTypeText { get => _tagTypeText; set { _tagTypeText = value; OnPropertyChanged(); } }

        private string _lyricsStatusText = "Sin letra sincronizada";
        public string LyricsStatusText { get => _lyricsStatusText; set { _lyricsStatusText = value; OnPropertyChanged(); } }

        // --- Interactive LRC Synchronizer Properties ---
        private bool _isLrcSyncMode;
        public bool IsLrcSyncMode { get => _isLrcSyncMode; set { _isLrcSyncMode = value; OnPropertyChanged(); } }

        private int _lrcSyncSelectedIndex = 0;
        public int LrcSyncSelectedIndex { get => _lrcSyncSelectedIndex; set { _lrcSyncSelectedIndex = value; OnPropertyChanged(); } }

        private string _editLrcRaw = string.Empty;
        public string EditLrcRaw { get => _editLrcRaw; set { _editLrcRaw = value; OnPropertyChanged(); } }

        public string LrcRawText
        {
            get => EditLrcRaw;
            set => EditLrcRaw = value;
        }

        public ObservableCollection<LrcLine> LrcSyncLines { get; } = new();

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
                SelectedTrack = _allTracks.FirstOrDefault(t => t.Id == initial.Id || t.FilePath == initial.FilePath) ?? initial;
            }
            else if (_allTracks.Count > 0 && SelectedTrack == null)
            {
                SelectedTrack = _allTracks.First();
            }
        }

        public void SelectTrack(Track track)
        {
            SelectedTrack = track;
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
                EditAlbumArtist = string.Empty;
                EditComposer = string.Empty;
                EditGenre = string.Empty;
                EditYear = 0;
                EditTrackNumber = 0;
                EditDiscNumber = 0;
                EditCoverPath = null;
                EditLrcRaw = string.Empty;
                FormatBadge = "AUDIO";
                TagTypeText = "ID3 / Metadatos";
                LyricsStatusText = "Sin letra sincronizada";
                LrcSyncLines.Clear();
                IsLrcSyncMode = false;
                StatusMessage = string.Empty;
                return;
            }

            EditTitle = SelectedTrack.Title ?? string.Empty;
            EditArtist = SelectedTrack.Artist ?? string.Empty;
            EditAlbum = SelectedTrack.Album ?? string.Empty;
            EditGenre = SelectedTrack.Genre ?? string.Empty;
            EditYear = SelectedTrack.Year;
            EditTrackNumber = SelectedTrack.TrackNumber;
            EditCoverPath = SelectedTrack.CoverImagePath;
            StatusMessage = string.Empty;

            // Determine format badge from extension
            if (!string.IsNullOrEmpty(SelectedTrack.FilePath))
            {
                string ext = Path.GetExtension(SelectedTrack.FilePath).TrimStart('.').ToUpperInvariant();
                FormatBadge = string.IsNullOrEmpty(ext) ? "AUDIO" : ext;
            }
            else
            {
                FormatBadge = "AUDIO";
            }

            // Inspect TagLib metadata tags
            try
            {
                if (!string.IsNullOrEmpty(SelectedTrack.FilePath) && File.Exists(SelectedTrack.FilePath))
                {
                    using var tfile = TagLib.File.Create(SelectedTrack.FilePath);
                    EditAlbumArtist = tfile.Tag.FirstAlbumArtist ?? string.Empty;
                    EditComposer = tfile.Tag.FirstComposer ?? string.Empty;
                    EditDiscNumber = (int)tfile.Tag.Disc;

                    string tagTypes = tfile.TagTypes.ToString();
                    TagTypeText = string.IsNullOrEmpty(tagTypes) ? "Metadatos" : tagTypes.Replace(", ", " • ");
                }
            }
            catch
            {
                EditAlbumArtist = string.Empty;
                EditComposer = string.Empty;
                EditDiscNumber = 0;
                TagTypeText = "Metadatos";
            }

            // Load LRC lyrics
            string? lrc = await LrcService.LoadRawLrcForTrackAsync(SelectedTrack);
            EditLrcRaw = lrc ?? string.Empty;

            LrcSyncLines.Clear();
            if (!string.IsNullOrWhiteSpace(lrc))
            {
                if (lrc.Contains("[") && lrc.Contains("]"))
                {
                    LyricsStatusText = "Letra sincronizada (.LRC)";
                    var parsed = LrcService.Parse(lrc);
                    foreach (var line in parsed) LrcSyncLines.Add(line);
                    IsLrcSyncMode = LrcSyncLines.Count > 0;
                }
                else
                {
                    LyricsStatusText = "Letra disponible (Texto plano)";
                    IsLrcSyncMode = false;
                }
            }
            else
            {
                LyricsStatusText = "Sin letra sincronizada";
                IsLrcSyncMode = false;
            }
            LrcSyncSelectedIndex = 0;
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
            if (SelectedTrack == null || string.IsNullOrEmpty(SelectedTrack.FilePath))
            {
                StatusMessage = "No se puede guardar: archivo no seleccionado.";
                return;
            }

            try
            {
                // 1. Attempt TagLib physical file write
                try
                {
                    if (File.Exists(SelectedTrack.FilePath))
                    {
                        await Task.Run(() =>
                        {
                            using var tfile = TagLib.File.Create(SelectedTrack.FilePath);
                            tfile.Tag.Title = EditTitle.Trim();
                            tfile.Tag.Album = EditAlbum.Trim();
                            tfile.Tag.Genres = string.IsNullOrWhiteSpace(EditGenre) ? Array.Empty<string>() : new[] { EditGenre.Trim() };
                            tfile.Tag.Year = (uint)Math.Max(0, EditYear);
                            tfile.Tag.Track = (uint)Math.Max(0, EditTrackNumber);
                            tfile.Tag.Disc = (uint)Math.Max(0, EditDiscNumber);

                            var artists = ArtistHelper.SplitArtists(EditArtist.Trim());
                            tfile.Tag.Performers = artists.ToArray();

                            if (!string.IsNullOrWhiteSpace(EditAlbumArtist))
                            {
                                var albumArtists = ArtistHelper.SplitArtists(EditAlbumArtist.Trim());
                                tfile.Tag.AlbumArtists = albumArtists.ToArray();
                            }

                            if (!string.IsNullOrWhiteSpace(EditComposer))
                            {
                                tfile.Tag.Composers = new[] { EditComposer.Trim() };
                            }

                            if (!string.IsNullOrWhiteSpace(EditLrcRaw))
                            {
                                tfile.Tag.Lyrics = EditLrcRaw.Trim();
                            }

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
                    }
                }
                catch (Exception tagEx)
                {
                    System.Diagnostics.Debug.WriteLine($"[MetadataViewModel] TagLib file write warning: {tagEx.Message}");
                }

                // 2. Cache new cover image if updated
                string? finalCoverPath = EditCoverPath;
                if (!string.IsNullOrEmpty(EditCoverPath) && File.Exists(EditCoverPath))
                {
                    try
                    {
                        string baseFolder = FileSystem.AppDataDirectory;
                        var cacheFolder = Path.Combine(baseFolder, "Covers");
                        Directory.CreateDirectory(cacheFolder);
                        using var md5 = System.Security.Cryptography.MD5.Create();
                        string safeKey = $"{EditArtist.Trim().ToLowerInvariant()}_{EditAlbum.Trim().ToLowerInvariant()}_{DateTime.Now.Ticks}";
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

                // 3. Update in-memory track object
                SelectedTrack.Title = EditTitle.Trim();
                SelectedTrack.Artist = EditArtist.Trim();
                SelectedTrack.Album = EditAlbum.Trim();
                SelectedTrack.Genre = EditGenre.Trim();
                SelectedTrack.Year = EditYear;
                SelectedTrack.TrackNumber = EditTrackNumber;
                SelectedTrack.CoverImagePath = finalCoverPath;
                EditCoverPath = finalCoverPath;

                // 4. Save lyrics if provided
                if (!string.IsNullOrWhiteSpace(EditLrcRaw))
                {
                    await LrcService.SaveLrcForTrackAsync(SelectedTrack, EditLrcRaw.Trim());
                }

                // 5. Update database & notify all views
                var allTracks = await _dbService.GetAllTracksAsync();
                var match = allTracks.FirstOrDefault(t => t.Id == SelectedTrack.Id || t.FilePath == SelectedTrack.FilePath);
                if (match != null)
                {
                    match.Title = EditTitle.Trim();
                    match.Artist = EditArtist.Trim();
                    match.Album = EditAlbum.Trim();
                    match.Genre = EditGenre.Trim();
                    match.Year = EditYear;
                    match.TrackNumber = EditTrackNumber;
                    match.CoverImagePath = finalCoverPath;
                    await _dbService.InsertTracksAsync(allTracks);
                }

                MainViewModel.Instance?.NotifyTrackMetadataChanged(SelectedTrack, lyricsUpdated: !string.IsNullOrWhiteSpace(EditLrcRaw));
                StatusMessage = "¡Metadatos y portada guardados correctamente!";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error al guardar: {ex.Message}";
            }
        }

        // --- Interactive LRC Sync Methods ---
        public void StartLrcSync()
        {
            string raw = EditLrcRaw ?? string.Empty;
            var lines = raw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None)
                           .Select(l => l.Trim())
                           .Where(l => !string.IsNullOrEmpty(l))
                           .ToList();

            if (lines.Count == 0)
            {
                StatusMessage = "Pega la letra antes de comenzar a marcar tiempos.";
                return;
            }

            LrcSyncLines.Clear();
            foreach (var lineText in lines)
            {
                var parsedList = LrcService.Parse(lineText);
                if (parsedList.Count > 0)
                {
                    LrcSyncLines.Add(parsedList[0]);
                }
                else
                {
                    LrcSyncLines.Add(new LrcLine
                    {
                        Timestamp = TimeSpan.Zero,
                        Text = lineText
                    });
                }
            }

            LrcSyncSelectedIndex = 0;
            IsLrcSyncMode = true;
            StatusMessage = "Modo interactivo iniciado. Presiona 'Marcar Tiempo' en cada verso.";
        }

        public void BackToLrcRaw()
        {
            if (LrcSyncLines.Count > 0)
            {
                EditLrcRaw = LrcService.Format(LrcSyncLines, EditTitle, EditArtist, EditAlbum);
            }
            IsLrcSyncMode = false;
        }

        public void StampCurrentLine(TimeSpan currentPlaybackTime)
        {
            if (LrcSyncLines.Count == 0) return;

            if (LrcSyncSelectedIndex < 0) LrcSyncSelectedIndex = 0;

            if (LrcSyncSelectedIndex >= 0 && LrcSyncSelectedIndex < LrcSyncLines.Count)
            {
                LrcSyncLines[LrcSyncSelectedIndex].Timestamp = currentPlaybackTime;

                int next = LrcSyncSelectedIndex + 1;
                if (next < LrcSyncLines.Count)
                {
                    LrcSyncSelectedIndex = next;
                }
                OnPropertyChanged(nameof(LrcSyncSelectedIndex));
            }
        }

        public void StampSingleLine(LrcLine line, TimeSpan currentPlaybackTime)
        {
            if (line != null)
            {
                line.Timestamp = currentPlaybackTime;
            }
        }

        public void AdjustAllLyrics(double secondsOffset)
        {
            if (LrcSyncLines.Count == 0) return;
            var offset = TimeSpan.FromSeconds(secondsOffset);
            foreach (var line in LrcSyncLines)
            {
                var newTime = line.Timestamp + offset;
                line.Timestamp = newTime < TimeSpan.Zero ? TimeSpan.Zero : newTime;
            }
            EditLrcRaw = LrcService.Format(LrcSyncLines, EditTitle, EditArtist, EditAlbum);
        }

        public void AdjustOffset(double secondsOffset) => AdjustAllLyrics(secondsOffset);

        public async Task SaveLrcAsync()
        {
            if (SelectedTrack == null) return;

            try
            {
                string content = string.Empty;
                if (IsLrcSyncMode && LrcSyncLines.Count > 0)
                {
                    content = LrcService.Format(LrcSyncLines, EditTitle, EditArtist, EditAlbum);
                }
                else
                {
                    content = EditLrcRaw;
                }

                if (!string.IsNullOrWhiteSpace(content))
                {
                    await LrcService.SaveLrcForTrackAsync(SelectedTrack, content);
                    EditLrcRaw = content;

                    var parsed = LrcService.Parse(content);
                    LrcSyncLines.Clear();
                    foreach (var line in parsed) LrcSyncLines.Add(line);

                    LyricsStatusText = "Letra sincronizada (.LRC)";
                    MainViewModel.Instance?.NotifyLyricsChanged(SelectedTrack);
                    StatusMessage = "Letra sincronizada (.LRC) guardada exitosamente.";
                }
                else
                {
                    StatusMessage = "La letra está vacía.";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error al guardar letra: {ex.Message}";
            }
        }
    }
}
