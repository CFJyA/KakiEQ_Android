using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using KakiEQ_Android.Services.Audio;
using KakiEQ_Android.Services.Data;
using Microsoft.Maui.Storage;

#if ANDROID
using Android.Media;
#endif

namespace KakiEQ_Android.ViewModels
{
    public class MetadataViewModel : ViewModelBase
    {
        private readonly DatabaseService _dbService;
        private List<Track> _allTracks = new();
        private List<AlbumItem> _allAlbums = new();

        public ObservableCollection<Track> FilteredTracks { get; } = new();
        public ObservableCollection<AlbumItem> FilteredAlbums { get; } = new();

        private bool _isAlbumMode;
        public bool IsAlbumMode
        {
            get => _isAlbumMode;
            set
            {
                if (_isAlbumMode != value)
                {
                    _isAlbumMode = value;
                    OnPropertyChanged();
                    FilterItems();
                }
            }
        }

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

        private AlbumItem? _selectedAlbum;
        public AlbumItem? SelectedAlbum
        {
            get => _selectedAlbum;
            set
            {
                _selectedAlbum = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedAlbum));
                LoadSelectedAlbumDetails();
            }
        }

        public bool HasSelectedTrack => SelectedTrack != null;
        public bool HasSelectedAlbum => SelectedAlbum != null;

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
                    FilterItems();
                }
            }
        }

        // --- Single Track Editable Fields ---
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

        private string _editDisc = string.Empty;
        public string EditDisc { get => _editDisc; set { _editDisc = value; OnPropertyChanged(); } }

        public int EditDiscNumber
        {
            get => int.TryParse(DiscMetadataHelper.NormalizeSavedDiscValue(EditDisc), out int d) ? d : 0;
            set => EditDisc = value > 0 ? value.ToString() : string.Empty;
        }

        private string _editReleaseType = string.Empty;
        public string EditReleaseType { get => _editReleaseType; set { _editReleaseType = value; OnPropertyChanged(); } }

        private string _editBpm = string.Empty;
        public string EditBpm { get => _editBpm; set { _editBpm = value; OnPropertyChanged(); } }

        private string _editCamelotKey = string.Empty;
        public string EditCamelotKey { get => _editCamelotKey; set { _editCamelotKey = value; OnPropertyChanged(); } }

        private string? _editCoverPath;
        public string? EditCoverPath
        {
            get => _editCoverPath;
            set
            {
                _editCoverPath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EditCoverDisplayUrl));
            }
        }

        public string EditCoverDisplayUrl => BuildPreviewUrl(EditCoverPath);

        // --- Batch Album Editable Fields ---
        private string _editAlbumTitle = string.Empty;
        public string EditAlbumTitle { get => _editAlbumTitle; set { _editAlbumTitle = value; OnPropertyChanged(); } }

        private string _editAlbumArtists = string.Empty;
        public string EditAlbumArtists { get => _editAlbumArtists; set { _editAlbumArtists = value; OnPropertyChanged(); } }

        private string _editAlbumGenre = string.Empty;
        public string EditAlbumGenre { get => _editAlbumGenre; set { _editAlbumGenre = value; OnPropertyChanged(); } }

        private int _editAlbumYear;
        public int EditAlbumYear { get => _editAlbumYear; set { _editAlbumYear = value; OnPropertyChanged(); } }

        private string _editAlbumDisc = string.Empty;
        public string EditAlbumDisc { get => _editAlbumDisc; set { _editAlbumDisc = value; OnPropertyChanged(); } }

        private string _editAlbumReleaseType = string.Empty;
        public string EditAlbumReleaseType { get => _editAlbumReleaseType; set { _editAlbumReleaseType = value; OnPropertyChanged(); } }

        private string? _editAlbumCoverPath;
        public string? EditAlbumCoverPath
        {
            get => _editAlbumCoverPath;
            set
            {
                _editAlbumCoverPath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EditAlbumCoverDisplayUrl));
            }
        }

        public string EditAlbumCoverDisplayUrl => BuildPreviewUrl(EditAlbumCoverPath);

        private static string BuildPreviewUrl(string? path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            if (path.Contains(FileSystem.CacheDirectory, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            {
                try
                {
                    return "data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(path));
                }
                catch { }
            }
            return CoverImageHelper.GetImageUrl(path, CoverImageSize.Hero) ?? string.Empty;
        }

        // --- Bulk Operations & Status ---
        private bool _isBulkBusy = false;
        public bool IsBulkBusy { get => _isBulkBusy; set { _isBulkBusy = value; OnPropertyChanged(); } }

        private string _formatBadge = "AUDIO";
        public string FormatBadge { get => _formatBadge; set { _formatBadge = value; OnPropertyChanged(); } }

        private string _tagTypeText = "ID3 / Metadatos";
        public string TagTypeText { get => _tagTypeText; set { _tagTypeText = value; OnPropertyChanged(); } }

        private string _lyricsStatusText = "Sin letra sincronizada";
        public string LyricsStatusText { get => _lyricsStatusText; set { _lyricsStatusText = value; OnPropertyChanged(); } }

        private string _statusMessage = string.Empty;
        public string StatusMessage { get => _statusMessage; set { _statusMessage = value; OnPropertyChanged(); } }

        public int UnembeddedCount => _allTracks.Count(t => t.HasUnembeddedMetadata || t.Bpm <= 0 || string.IsNullOrEmpty(t.CamelotKey));
        public string BulkEmbedButtonText => UnembeddedCount > 0
            ? $"Incrustar Metadatos Faltantes ({UnembeddedCount})"
            : "Todos los Metadatos Incrustados";

        // --- LRC Interactive Synchronizer ---
        private bool _isLrcSyncMode;
        public bool IsLrcSyncMode { get => _isLrcSyncMode; set { _isLrcSyncMode = value; OnPropertyChanged(); } }

        private int _lrcSyncSelectedIndex = 0;
        public int LrcSyncSelectedIndex { get => _lrcSyncSelectedIndex; set { _lrcSyncSelectedIndex = value; OnPropertyChanged(); } }

        private string _editLrcRaw = string.Empty;
        public string EditLrcRaw { get => _editLrcRaw; set { _editLrcRaw = value; OnPropertyChanged(); } }

        public ObservableCollection<LrcLine> LrcSyncLines { get; } = new();

        // Preview player state for independent LRC stamping
        private volatile bool _isLrcPreviewPlaying = false;
        private double _lrcPreviewPositionSec = 0;
        private double _lrcPreviewDurationSec = 0;
        private Thread? _lrcPreviewThread;
        private volatile bool _lrcPreviewStopReq = false;
        private readonly object _lrcPreviewLock = new();
        private IPcmReader? _lrcPreviewReader;

        public bool IsLrcPreviewPlaying { get => _isLrcPreviewPlaying; private set { _isLrcPreviewPlaying = value; OnPropertyChanged(); } }
        public double LrcPreviewPositionSec { get => _lrcPreviewPositionSec; set { _lrcPreviewPositionSec = value; OnPropertyChanged(); OnPropertyChanged(nameof(LrcPreviewPositionFormatted)); } }
        public double LrcPreviewDurationSec { get => _lrcPreviewDurationSec; private set { _lrcPreviewDurationSec = value; OnPropertyChanged(); OnPropertyChanged(nameof(LrcPreviewDurationFormatted)); } }
        public string LrcPreviewPositionFormatted => TimeSpan.FromSeconds(LrcPreviewPositionSec).ToString(@"mm\:ss");
        public string LrcPreviewDurationFormatted => TimeSpan.FromSeconds(LrcPreviewDurationSec).ToString(@"mm\:ss");

        public ICommand SaveMetadataCommand { get; }
        public ICommand SaveAlbumMetadataCommand { get; }
        public ICommand PickCoverCommand { get; }
        public ICommand ClearCoverCommand { get; }
        public ICommand PickAlbumCoverCommand { get; }
        public ICommand ReanalyzeDspSingleCommand { get; }
        public ICommand ReanalyzeDspBulkCommand { get; }
        public ICommand EmbedMissingBulkCommand { get; }

        public MetadataViewModel(DatabaseService dbService)
        {
            _dbService = dbService;
            SaveMetadataCommand = new RelayCommand(async () => await SaveMetadataAsync());
            SaveAlbumMetadataCommand = new RelayCommand(async () => await SaveAlbumMetadataAsync());
            PickCoverCommand = new RelayCommand(async () => await PickCoverImageAsync());
            ClearCoverCommand = new RelayCommand(() => { EditCoverPath = null; StatusMessage = "Portada marcada para eliminar al guardar."; });
            PickAlbumCoverCommand = new RelayCommand(async () => await PickAlbumCoverImageAsync());
            ReanalyzeDspSingleCommand = new RelayCommand(async () => await ReanalyzeSingleTrackDspAsync());
            ReanalyzeDspBulkCommand = new RelayCommand(async () => await ReanalyzeBulkMissingDspAsync());
            EmbedMissingBulkCommand = new RelayCommand(async () => await EmbedMissingMetadataBulkAsync());
        }

        public async Task LoadLibraryAsync(Track? preselectTrack = null)
        {
            _allTracks = (await _dbService.GetAllTracksAsync()).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();
            _allAlbums = AlbumHelper.BuildAlbumItems(_allTracks);

            FilterItems();
            OnPropertyChanged(nameof(UnembeddedCount));
            OnPropertyChanged(nameof(BulkEmbedButtonText));

            if (preselectTrack != null)
            {
                var match = _allTracks.FirstOrDefault(t =>
                    (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(preselectTrack.FilePath, StringComparison.OrdinalIgnoreCase)) ||
                    t.Id == preselectTrack.Id);
                SelectedTrack = match ?? FilteredTracks.FirstOrDefault();
            }
            else if (SelectedTrack == null && FilteredTracks.Count > 0)
            {
                SelectedTrack = FilteredTracks.FirstOrDefault();
            }

            if (SelectedAlbum == null && FilteredAlbums.Count > 0)
            {
                SelectedAlbum = FilteredAlbums.FirstOrDefault();
            }
        }

        private void FilterItems()
        {
            if (IsAlbumMode)
            {
                FilteredAlbums.Clear();
                var q = string.IsNullOrWhiteSpace(SearchQuery)
                    ? _allAlbums
                    : _allAlbums.Where(a =>
                        a.Title.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                        a.Artist.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase));
                foreach (var alb in q) FilteredAlbums.Add(alb);
            }
            else
            {
                FilteredTracks.Clear();
                var q = string.IsNullOrWhiteSpace(SearchQuery)
                    ? _allTracks
                    : _allTracks.Where(t =>
                        t.Title.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                        t.Artist.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                        t.Album.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                        t.AlbumArtist.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase));
                foreach (var item in q) FilteredTracks.Add(item);
            }
        }

        private void LoadSelectedTrackDetails()
        {
            StopLrcPreview();
            StatusMessage = string.Empty;
            if (SelectedTrack == null) return;

            EditTitle = SelectedTrack.Title;
            EditArtist = SelectedTrack.Artist;
            EditAlbum = SelectedTrack.Album;
            EditAlbumArtist = SelectedTrack.AlbumArtist;
            EditGenre = SelectedTrack.Genre;
            EditYear = SelectedTrack.Year;
            EditTrackNumber = SelectedTrack.TrackNumber;
            EditDisc = SelectedTrack.Disc;
            EditReleaseType = SelectedTrack.RawReleaseType;
            EditBpm = SelectedTrack.Bpm > 0 ? Math.Round(SelectedTrack.Bpm).ToString(CultureInfo.InvariantCulture) : string.Empty;
            EditCamelotKey = SelectedTrack.CamelotKeyFormatted;
            EditCoverPath = SelectedTrack.CoverImagePath;
            FormatBadge = string.IsNullOrWhiteSpace(SelectedTrack.AudioFormat) ? "AUDIO" : SelectedTrack.AudioFormat;

            EditComposer = string.Empty;
            TagTypeText = "ID3 / Vorbis / MP4 Tags";

            if (!string.IsNullOrEmpty(SelectedTrack.FilePath) && File.Exists(SelectedTrack.FilePath))
            {
                try
                {
                    using var tfile = TagLib.File.Create(SelectedTrack.FilePath);
                    EditComposer = tfile.Tag.FirstComposer ?? string.Empty;
                    EditAlbumArtist = ArtistHelper.GetAlbumArtistsFromFile(tfile);
                    string fileDisc = DiscMetadataHelper.GetDiscFromTag(tfile);
                    if (!string.IsNullOrEmpty(fileDisc)) EditDisc = fileDisc;
                    string rel = ReleaseTypeHelper.GetReleaseTypeFromTag(tfile);
                    if (!string.IsNullOrEmpty(rel)) EditReleaseType = rel;
                    TagTypeText = tfile.TagTypes.ToString();
                }
                catch { }
            }

            _ = LoadTrackLyricsAsync();
        }

        private void LoadSelectedAlbumDetails()
        {
            StatusMessage = string.Empty;
            if (SelectedAlbum == null) return;

            EditAlbumTitle = SelectedAlbum.Title;
            EditAlbumArtists = SelectedAlbum.Artist;
            EditAlbumYear = SelectedAlbum.Year;
            EditAlbumReleaseType = SelectedAlbum.ReleaseType;
            EditAlbumCoverPath = SelectedAlbum.CoverImagePath;

            var first = SelectedAlbum.Tracks.FirstOrDefault();
            EditAlbumGenre = first?.Genre ?? string.Empty;
            EditAlbumDisc = first?.Disc ?? string.Empty;
        }

        private async Task LoadTrackLyricsAsync()
        {
            if (SelectedTrack == null) return;
            string? lrc = await LrcService.LoadRawLrcForTrackAsync(SelectedTrack);
            EditLrcRaw = lrc ?? string.Empty;
            LrcSyncLines.Clear();

            if (!string.IsNullOrWhiteSpace(lrc))
            {
                var parsed = LrcService.Parse(lrc);
                if (parsed.Count > 0)
                {
                    foreach (var line in parsed) LrcSyncLines.Add(line);
                    LyricsStatusText = "Letra sincronizada (.LRC)";
                }
                else
                {
                    LyricsStatusText = "Letra disponible (Texto plano)";
                }
            }
            else
            {
                LyricsStatusText = "Sin letra sincronizada";
            }
            IsLrcSyncMode = false;
            LrcSyncSelectedIndex = 0;
        }

        public async Task PickCoverImageAsync()
        {
            string? picked = await PickTempImageAsync("Selecciona portada de la canción");
            if (picked != null) EditCoverPath = picked;
        }

        public async Task PickAlbumCoverImageAsync()
        {
            string? picked = await PickTempImageAsync("Selecciona portada para todo el álbum");
            if (picked != null) EditAlbumCoverPath = picked;
        }

        private async Task<string?> PickTempImageAsync(string title)
        {
            try
            {
                var result = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = title,
                    FileTypes = FilePickerFileType.Images
                });
                if (result == null) return null;

                string ext = Path.GetExtension(result.FileName);
                if (string.IsNullOrEmpty(ext)) ext = ".jpg";
                string tempCover = Path.Combine(FileSystem.CacheDirectory, $"cover_edit_{Guid.NewGuid():N}{ext}");
                await using (var stream = await result.OpenReadAsync())
                await using (var fs = File.Create(tempCover))
                {
                    await stream.CopyToAsync(fs);
                }
                return tempCover;
            }
            catch (Exception ex)
            {
                StatusMessage = "Error al seleccionar imagen: " + ex.Message;
                return null;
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
                StopLrcPreview();

                string filePath = SelectedTrack.FilePath;
                string editTitle = EditTitle.Trim();
                var splitPerformers = ArtistHelper.SplitArtists(EditArtist.Trim());
                string dbPerformers = splitPerformers.Count > 0 ? string.Join("; ", splitPerformers) : "Unknown Artist";
                var splitAlbumArtists = ArtistHelper.SplitArtists(EditAlbumArtist.Trim());
                string normAlbumArtist = string.Join("; ", splitAlbumArtists);
                string dbAlbumTitle = string.IsNullOrWhiteSpace(EditAlbum) ? "Unknown Album" : EditAlbum.Trim();
                string normTagAlbum = dbAlbumTitle == "Unknown Album" ? string.Empty : dbAlbumTitle;
                string parsedReleaseType = ReleaseTypeHelper.NormalizeReleaseType(EditReleaseType);

                double finalBpm = SelectedTrack.Bpm;
                if (string.IsNullOrWhiteSpace(EditBpm)) finalBpm = 0;
                else if (double.TryParse(EditBpm.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double b) && b > 0)
                    finalBpm = Math.Round(b);

                string finalCamelot = string.IsNullOrWhiteSpace(EditCamelotKey)
                    ? string.Empty
                    : HarmonicAnalysisHelper.MapKeyToCamelot(EditCamelotKey);
                if (!string.IsNullOrWhiteSpace(EditCamelotKey) && string.IsNullOrEmpty(finalCamelot))
                    finalCamelot = SelectedTrack.CamelotKey;

                string? finalCoverPath = EditCoverPath;
                string trimmedLrc = EditLrcRaw?.Trim() ?? string.Empty;

                if (File.Exists(filePath))
                {
                    await Task.Run(() =>
                    {
                        using var tfile = TagLib.File.Create(filePath);
                        bool isFlac = filePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) || tfile is TagLib.Flac.File;

                        byte[]? preservedPic = null;
                        string preservedMime = "image/jpeg";
                        if (isFlac && string.IsNullOrEmpty(EditCoverPath) && tfile.Tag.Pictures.Length > 0)
                        {
                            preservedPic = tfile.Tag.Pictures[0].Data.Data;
                            preservedMime = tfile.Tag.Pictures[0].MimeType ?? "image/jpeg";
                        }

                        if (isFlac)
                        {
                            tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                            if (tfile.GetTag(TagLib.TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
                            {
                                xiph.SetField("ALBUM", normTagAlbum);
                                if (splitAlbumArtists.Count > 0)
                                {
                                    xiph.SetField("ALBUMARTIST", normAlbumArtist);
                                    xiph.SetField("ALBUM ARTIST", normAlbumArtist);
                                }
                                else
                                {
                                    xiph.RemoveField("ALBUMARTIST");
                                    xiph.RemoveField("ALBUM ARTIST");
                                }
                            }

                            if (tfile.Tag.Pictures.Length == 0 && preservedPic != null && preservedPic.Length > 0)
                            {
                                tfile.Tag.Pictures = new TagLib.IPicture[] { new TagLib.Picture(new TagLib.ByteVector(preservedPic)) { MimeType = preservedMime } };
                            }
                        }

                        ReleaseTypeHelper.SetReleaseTypeInTag(tfile, parsedReleaseType);
                        tfile.Tag.Title = editTitle;
                        tfile.Tag.Performers = splitPerformers.ToArray();
                        tfile.Tag.Album = normTagAlbum;
                        tfile.Tag.AlbumArtists = splitAlbumArtists.ToArray();
                        tfile.Tag.Genres = string.IsNullOrWhiteSpace(EditGenre) ? Array.Empty<string>() : new[] { EditGenre.Trim() };
                        tfile.Tag.Composers = string.IsNullOrWhiteSpace(EditComposer) ? Array.Empty<string>() : new[] { EditComposer.Trim() };
                        tfile.Tag.Year = (uint)Math.Max(0, EditYear);
                        tfile.Tag.Track = (uint)Math.Max(0, EditTrackNumber);

                        DiscMetadataHelper.SetDiscInTag(tfile, EditDisc);
                        HarmonicAnalysisHelper.WriteHarmonicMetadataToTag(tfile, finalBpm, finalCamelot);

                        if (!string.IsNullOrEmpty(trimmedLrc)) tfile.Tag.Lyrics = trimmedLrc;

                        if (!string.IsNullOrEmpty(EditCoverPath) && File.Exists(EditCoverPath))
                        {
                            byte[] imgBytes = ImageHelper.EnsureDisplayableBytes(File.ReadAllBytes(EditCoverPath));
                            if (imgBytes.Length > 0)
                            {
                                tfile.Tag.Pictures = new TagLib.IPicture[] { new TagLib.Picture(new TagLib.ByteVector(imgBytes)) { MimeType = "image/jpeg" } };
                            }
                        }
                        else if (string.IsNullOrEmpty(EditCoverPath))
                        {
                            tfile.Tag.Pictures = Array.Empty<TagLib.IPicture>();
                        }

                        if (isFlac) tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                        tfile.Save();
                    });
                }

                if (!string.IsNullOrEmpty(EditCoverPath) && File.Exists(EditCoverPath) &&
                    EditCoverPath.Contains(FileSystem.CacheDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    finalCoverPath = PersistCoverIntoLibraryCache(EditCoverPath, !string.IsNullOrWhiteSpace(normAlbumArtist) ? normAlbumArtist : dbPerformers, dbAlbumTitle);
                }

                CoverImageHelper.Invalidate(SelectedTrack.CoverImagePath);
                CoverImageHelper.Invalidate(finalCoverPath);

                SelectedTrack.Title = string.IsNullOrEmpty(editTitle) ? Path.GetFileNameWithoutExtension(filePath) : editTitle;
                SelectedTrack.Artist = dbPerformers;
                SelectedTrack.AlbumArtist = normAlbumArtist;
                SelectedTrack.Album = dbAlbumTitle;
                SelectedTrack.Genre = EditGenre.Trim();
                SelectedTrack.Year = EditYear;
                SelectedTrack.TrackNumber = EditTrackNumber;
                SelectedTrack.Disc = DiscMetadataHelper.NormalizeSavedDiscValue(EditDisc);
                SelectedTrack.ReleaseType = parsedReleaseType;
                SelectedTrack.Bpm = finalBpm;
                SelectedTrack.CamelotKey = finalCamelot;
                SelectedTrack.HasUnembeddedMetadata = false;
                SelectedTrack.CoverImagePath = finalCoverPath;
                EditCoverPath = finalCoverPath;

                var fi = new FileInfo(filePath);
                if (fi.Exists)
                {
                    SelectedTrack.FileSize = fi.Length;
                    SelectedTrack.LastWriteTimeUtcTicks = fi.LastWriteTimeUtc.Ticks;
                }

                if (!string.IsNullOrEmpty(trimmedLrc))
                    await LrcService.SaveLrcForTrackAsync(SelectedTrack, trimmedLrc, embedIntoFile: false);

                await PersistTracksToDbAsync(new[] { SelectedTrack });
                MainViewModel.Instance?.NotifyTrackMetadataChanged(SelectedTrack, lyricsUpdated: !string.IsNullOrEmpty(trimmedLrc));
                OnPropertyChanged(nameof(UnembeddedCount));
                OnPropertyChanged(nameof(BulkEmbedButtonText));
                StatusMessage = "¡Metadatos y portada guardados dentro del archivo!";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error al guardar: {ex.Message}";
            }
        }

        public async Task SaveAlbumMetadataAsync()
        {
            if (SelectedAlbum == null || SelectedAlbum.Tracks.Count == 0)
            {
                StatusMessage = "Selecciona un álbum primero.";
                return;
            }

            IsBulkBusy = true;
            try
            {
                var tracksToUpdate = SelectedAlbum.Tracks.ToList();
                var splitAlbumArtists = ArtistHelper.SplitArtists(EditAlbumArtists.Trim());
                string normAlbumArtist = string.Join("; ", splitAlbumArtists);
                string albumTitle = string.IsNullOrWhiteSpace(EditAlbumTitle) ? SelectedAlbum.Title : EditAlbumTitle.Trim();
                string relType = ReleaseTypeHelper.NormalizeReleaseType(EditAlbumReleaseType);

                string? persistedCover = EditAlbumCoverPath;
                if (!string.IsNullOrEmpty(EditAlbumCoverPath) && File.Exists(EditAlbumCoverPath) &&
                    EditAlbumCoverPath.Contains(FileSystem.CacheDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    persistedCover = PersistCoverIntoLibraryCache(EditAlbumCoverPath, normAlbumArtist, albumTitle);
                }

                byte[]? newCoverBytes = (!string.IsNullOrEmpty(persistedCover) && File.Exists(persistedCover))
                    ? ImageHelper.EnsureDisplayableBytes(File.ReadAllBytes(persistedCover))
                    : null;

                await Task.Run(() =>
                {
                    foreach (var t in tracksToUpdate)
                    {
                        if (string.IsNullOrEmpty(t.FilePath) || !File.Exists(t.FilePath)) continue;
                        try
                        {
                            using var tfile = TagLib.File.Create(t.FilePath);
                            bool isFlac = t.FilePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) || tfile is TagLib.Flac.File;
                            if (isFlac)
                            {
                                tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                                if (tfile.GetTag(TagLib.TagTypes.Xiph, true) is TagLib.Ogg.XiphComment xiph)
                                {
                                    xiph.SetField("ALBUM", albumTitle);
                                    if (splitAlbumArtists.Count > 0)
                                    {
                                        xiph.SetField("ALBUMARTIST", normAlbumArtist);
                                        xiph.SetField("ALBUM ARTIST", normAlbumArtist);
                                    }
                                }
                            }

                            ReleaseTypeHelper.SetReleaseTypeInTag(tfile, relType);
                            tfile.Tag.Album = albumTitle;
                            tfile.Tag.AlbumArtists = splitAlbumArtists.ToArray();
                            if (!string.IsNullOrWhiteSpace(EditAlbumGenre)) tfile.Tag.Genres = new[] { EditAlbumGenre.Trim() };
                            if (EditAlbumYear > 0) tfile.Tag.Year = (uint)EditAlbumYear;
                            if (!string.IsNullOrWhiteSpace(EditAlbumDisc)) DiscMetadataHelper.SetDiscInTag(tfile, EditAlbumDisc);

                            if (newCoverBytes != null && newCoverBytes.Length > 0)
                            {
                                tfile.Tag.Pictures = new TagLib.IPicture[] { new TagLib.Picture(new TagLib.ByteVector(newCoverBytes)) { MimeType = "image/jpeg" } };
                            }

                            if (isFlac) tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                            tfile.Save();

                            var fi = new FileInfo(t.FilePath);
                            if (fi.Exists)
                            {
                                t.FileSize = fi.Length;
                                t.LastWriteTimeUtcTicks = fi.LastWriteTimeUtc.Ticks;
                            }
                        }
                        catch { }

                        CoverImageHelper.Invalidate(t.CoverImagePath);
                        t.Album = albumTitle;
                        t.AlbumArtist = normAlbumArtist;
                        if (!string.IsNullOrWhiteSpace(EditAlbumGenre)) t.Genre = EditAlbumGenre.Trim();
                        if (EditAlbumYear > 0) t.Year = EditAlbumYear;
                        if (!string.IsNullOrWhiteSpace(EditAlbumDisc)) t.Disc = DiscMetadataHelper.NormalizeSavedDiscValue(EditAlbumDisc);
                        t.ReleaseType = relType;
                        if (!string.IsNullOrEmpty(persistedCover)) t.CoverImagePath = persistedCover;
                    }
                });

                await PersistTracksToDbAsync(tracksToUpdate);
                MainViewModel.Instance?.NotifyTracksMetadataChanged(tracksToUpdate);
                _allAlbums = AlbumHelper.BuildAlbumItems(_allTracks);
                FilterItems();
                StatusMessage = $"¡Álbum \"{albumTitle}\" ({tracksToUpdate.Count} pistas) actualizado en disco!";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error en lote de álbum: {ex.Message}";
            }
            finally
            {
                IsBulkBusy = false;
            }
        }

        public async Task ReanalyzeSingleTrackDspAsync()
        {
            if (SelectedTrack == null || string.IsNullOrEmpty(SelectedTrack.FilePath)) return;
            IsBulkBusy = true;
            StatusMessage = $"Analizando BPM y Clave Camelot con DSP para \"{SelectedTrack.Title}\"...";
            try
            {
                var result = await Task.Run(() =>
                {
                    var (bpm, camelot) = HarmonicAnalysisHelper.AnalyzeFileDsp(SelectedTrack.FilePath, needBpm: true, needKey: true);
                    if (bpm > 0 && !string.IsNullOrEmpty(camelot))
                    {
                        using var tfile = TagLib.File.Create(SelectedTrack.FilePath);
                        bool isFlac = SelectedTrack.FilePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase);
                        if (isFlac) tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                        HarmonicAnalysisHelper.WriteHarmonicMetadataToTag(tfile, bpm, camelot);
                        tfile.Save();
                    }
                    return (bpm, camelot);
                });

                if (result.bpm > 0)
                {
                    SelectedTrack.Bpm = result.bpm;
                    EditBpm = Math.Round(result.bpm).ToString(CultureInfo.InvariantCulture);
                }
                if (!string.IsNullOrEmpty(result.camelot))
                {
                    SelectedTrack.CamelotKey = result.camelot;
                    EditCamelotKey = result.camelot;
                }
                SelectedTrack.HasUnembeddedMetadata = false;
                await _dbService.SaveHarmonicDataBatchAsync(new[] { SelectedTrack });
                MainViewModel.Instance?.NotifyTrackMetadataChanged(SelectedTrack);
                StatusMessage = $"DSP completado: {EditBpm} BPM · {EditCamelotKey}";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error DSP: {ex.Message}";
            }
            finally
            {
                IsBulkBusy = false;
            }
        }

        public async Task ReanalyzeBulkMissingDspAsync()
        {
            IsBulkBusy = true;
            try
            {
                var targets = _allTracks.Where(t => t.Bpm <= 0 || string.IsNullOrEmpty(t.CamelotKey)).ToList();
                if (targets.Count == 0) targets = _allTracks.ToList();

                int done = 0;
                int total = targets.Count;
                var updated = new List<Track>();

                await Task.Run(() =>
                {
                    foreach (var t in targets)
                    {
                        done++;
                        if (done % 5 == 1 || done == total)
                        {
                            RunOnUIThread(() => StatusMessage = $"Analizando DSP ({done}/{total}): {t.Title}...");
                        }

                        var (bpm, key) = HarmonicAnalysisHelper.EnsureTrackHarmonicSync(t);
                        if (bpm > 0 || !string.IsNullOrEmpty(key))
                        {
                            updated.Add(t);
                        }
                    }
                });

                if (updated.Count > 0)
                {
                    await _dbService.SaveHarmonicDataBatchAsync(updated);
                    MainViewModel.Instance?.NotifyTracksMetadataChanged(updated);
                }
                OnPropertyChanged(nameof(UnembeddedCount));
                OnPropertyChanged(nameof(BulkEmbedButtonText));
                StatusMessage = $"Análisis masivo completado: {updated.Count} pistas actualizadas.";
            }
            finally
            {
                IsBulkBusy = false;
            }
        }

        public async Task EmbedMissingMetadataBulkAsync()
        {
            IsBulkBusy = true;
            try
            {
                var targets = _allTracks.Where(t => t.HasUnembeddedMetadata || t.Bpm <= 0 || string.IsNullOrEmpty(t.CamelotKey)).ToList();
                if (targets.Count == 0)
                {
                    StatusMessage = "Todas las pistas ya tienen BPM y Camelot incrustados.";
                    return;
                }

                int done = 0;
                int total = targets.Count;
                var updated = new List<Track>();

                await Task.Run(() =>
                {
                    foreach (var t in targets)
                    {
                        done++;
                        if (done % 4 == 1 || done == total)
                        {
                            RunOnUIThread(() => StatusMessage = $"Incrustando tags ({done}/{total}): {t.Title}...");
                        }
                        var (bpm, key) = HarmonicAnalysisHelper.EnsureTrackHarmonicSync(t);
                        if ((bpm > 0 || !string.IsNullOrEmpty(key)) && !string.IsNullOrEmpty(t.FilePath) && File.Exists(t.FilePath))
                        {
                            try
                            {
                                using var tfile = TagLib.File.Create(t.FilePath);
                                bool isFlac = t.FilePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase);
                                if (isFlac) tfile.RemoveTags(TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Id3v2);
                                HarmonicAnalysisHelper.WriteHarmonicMetadataToTag(tfile, bpm, key);
                                tfile.Save();
                                t.HasUnembeddedMetadata = false;
                                updated.Add(t);
                            }
                            catch { }
                        }
                    }
                });

                await _dbService.SaveHarmonicDataBatchAsync(updated);
                OnPropertyChanged(nameof(UnembeddedCount));
                OnPropertyChanged(nameof(BulkEmbedButtonText));
                StatusMessage = $"Se incrustaron metadatos armónicos en {updated.Count} archivos.";
            }
            finally
            {
                IsBulkBusy = false;
            }
        }

        private string PersistCoverIntoLibraryCache(string sourceTempPath, string artist, string album)
        {
            var cacheFolder = Path.Combine(_dbService.DataFolder, "Covers");
            Directory.CreateDirectory(cacheFolder);
            string safeKey = $"{artist.Trim()}_{album.Trim()}_{DateTime.Now.Ticks}";
            byte[] hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(safeKey));
            string destCover = Path.Combine(cacheFolder, $"{Convert.ToHexString(hash).ToLowerInvariant()}.jpg");
            byte[] clean = ImageHelper.EnsureDisplayableBytes(File.ReadAllBytes(sourceTempPath));
            if (clean.Length > 0) File.WriteAllBytes(destCover, clean);
            else File.Copy(sourceTempPath, destCover, true);
            return destCover;
        }

        private async Task PersistTracksToDbAsync(IEnumerable<Track> modified)
        {
            var allDb = await _dbService.GetAllTracksAsync();
            foreach (var src in modified)
            {
                var match = allDb.FirstOrDefault(t => t.Id == src.Id || (!string.IsNullOrEmpty(t.FilePath) && t.FilePath.Equals(src.FilePath, StringComparison.OrdinalIgnoreCase)));
                if (match != null)
                {
                    match.Title = src.Title;
                    match.Artist = src.Artist;
                    match.AlbumArtist = src.AlbumArtist;
                    match.Album = src.Album;
                    match.Genre = src.Genre;
                    match.Year = src.Year;
                    match.TrackNumber = src.TrackNumber;
                    match.Disc = src.Disc;
                    match.ReleaseType = src.RawReleaseType;
                    match.Bpm = src.Bpm;
                    match.CamelotKey = src.CamelotKey;
                    match.HasUnembeddedMetadata = src.HasUnembeddedMetadata;
                    match.CoverImagePath = src.CoverImagePath;
                    match.FileSize = src.FileSize;
                    match.LastWriteTimeUtcTicks = src.LastWriteTimeUtcTicks;
                }
            }
            await _dbService.InsertTracksAsync(allDb);
        }

        // --- Interactive LRC Sync Methods & Dedicated Audio Preview ---
        public void StartLrcSync()
        {
            string raw = EditLrcRaw ?? string.Empty;
            var lines = raw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None)
                           .Select(l => l.Trim())
                           .Where(l => !string.IsNullOrEmpty(l) && !Regex.IsMatch(l, @"^\[(ti|ar|al|by|au|length|offset|re|ve):.*\]$", RegexOptions.IgnoreCase))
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
                    foreach (var p in parsedList) LrcSyncLines.Add(p);
                }
                else
                {
                    LrcSyncLines.Add(new LrcLine { Timestamp = TimeSpan.Zero, Text = lineText });
                }
            }

            LrcSyncSelectedIndex = 0;
            IsLrcSyncMode = true;
            StartLrcPreview();
            StatusMessage = "Modo interactivo iniciado. Toca 'Marcar Tiempo' en cada verso.";
        }

        public void BackToLrcRaw()
        {
            if (LrcSyncLines.Count > 0)
            {
                EditLrcRaw = LrcService.Format(LrcSyncLines, EditTitle, EditArtist, EditAlbum);
            }
            StopLrcPreview();
            IsLrcSyncMode = false;
        }

        public void StampCurrentLine(TimeSpan currentPlaybackTime)
        {
            if (LrcSyncLines.Count == 0) return;
            if (LrcSyncSelectedIndex < 0) LrcSyncSelectedIndex = 0;

            var stamp = _isLrcPreviewPlaying || LrcPreviewPositionSec > 0.05
                ? TimeSpan.FromSeconds(LrcPreviewPositionSec)
                : currentPlaybackTime;

            if (LrcSyncSelectedIndex < LrcSyncLines.Count)
            {
                LrcSyncLines[LrcSyncSelectedIndex].Timestamp = stamp;
                if (LrcSyncSelectedIndex + 1 < LrcSyncLines.Count)
                {
                    LrcSyncSelectedIndex++;
                }
                OnPropertyChanged(nameof(LrcSyncSelectedIndex));
            }
        }

        public void StampSingleLine(LrcLine line, TimeSpan currentPlaybackTime)
        {
            if (line == null) return;
            line.Timestamp = (_isLrcPreviewPlaying || LrcPreviewPositionSec > 0.05)
                ? TimeSpan.FromSeconds(LrcPreviewPositionSec)
                : currentPlaybackTime;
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
                string content = (IsLrcSyncMode && LrcSyncLines.Count > 0)
                    ? LrcService.Format(LrcSyncLines, EditTitle, EditArtist, EditAlbum)
                    : EditLrcRaw;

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
                    await LrcService.DeleteLrcForTrackAsync(SelectedTrack, clearEmbeddedTag: true);
                    LyricsStatusText = "Sin letra sincronizada";
                    MainViewModel.Instance?.NotifyLyricsChanged(SelectedTrack);
                    StatusMessage = "Letra eliminada.";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error al guardar letra: {ex.Message}";
            }
        }

        public void ToggleLrcPreviewPlayPause()
        {
            if (IsLrcPreviewPlaying) PauseLrcPreview();
            else StartLrcPreview();
        }

        public void SeekLrcPreview(double seconds)
        {
            lock (_lrcPreviewLock)
            {
                if (_lrcPreviewReader != null)
                {
                    double clamped = Math.Clamp(seconds, 0, Math.Max(0, LrcPreviewDurationSec - 0.1));
                    _lrcPreviewReader.Seek(clamped);
                    LrcPreviewPositionSec = clamped;
                }
            }
        }

        public void StartLrcPreview()
        {
            if (SelectedTrack == null || string.IsNullOrEmpty(SelectedTrack.FilePath) || !File.Exists(SelectedTrack.FilePath))
                return;

            // Pause main engine so the two songs don't clash
            if (MainViewModel.Instance?.IsPlaying == true)
            {
                _ = MainViewModel.Instance.PauseAsync();
            }

            if (_lrcPreviewThread != null && _lrcPreviewThread.IsAlive)
            {
                IsLrcPreviewPlaying = true;
                return;
            }

            _lrcPreviewStopReq = false;
            IsLrcPreviewPlaying = true;
            _lrcPreviewThread = new Thread(() =>
            {
                try
                {
                    using var reader = AudioPcmDecoder.OpenReader(SelectedTrack.FilePath);
                    if (reader == null) return;
                    lock (_lrcPreviewLock) _lrcPreviewReader = reader;

                    int sr = Math.Max(8000, reader.SampleRate);
                    int ch = Math.Clamp(reader.Channels, 1, 2);
                    double dur = reader.TotalDurationSeconds;
                    RunOnUIThread(() => LrcPreviewDurationSec = dur);

#if ANDROID
                    var mask = ch == 1 ? ChannelOut.Mono : ChannelOut.Stereo;
                    int minBuf = AudioTrack.GetMinBufferSize(sr, mask, Encoding.PcmFloat);
                    using var track = new AudioTrack.Builder()
                        .SetAudioAttributes(new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!)
                        .SetAudioFormat(new AudioFormat.Builder()!.SetSampleRate(sr)!.SetChannelMask(mask)!.SetEncoding(Encoding.PcmFloat)!.Build()!)
                        .SetBufferSizeInBytes(Math.Max(minBuf * 2, 8192))
                        .SetTransferMode(AudioTrackMode.Stream)
                        .Build()!;
                    track.Play();
#endif

                    float[] buf = new float[1024 * ch];
                    double pos = 0;
                    while (!_lrcPreviewStopReq)
                    {
                        if (!_isLrcPreviewPlaying)
                        {
                            Thread.Sleep(40);
                            continue;
                        }

                        int frames;
                        lock (_lrcPreviewLock)
                        {
                            frames = reader.ReadInterleavedFloats(buf, 1024);
                        }
                        if (frames <= 0) break;

                        pos += (double)frames / sr;
#if ANDROID
                        track.Write(buf, 0, frames * ch, WriteMode.Blocking);
#else
                        Thread.Sleep(20);
#endif
                        double snapPos = pos;
                        RunOnUIThread(() => LrcPreviewPositionSec = snapPos);
                    }
#if ANDROID
                    track.Stop();
#endif
                }
                catch { }
                finally
                {
                    lock (_lrcPreviewLock) _lrcPreviewReader = null;
                    RunOnUIThread(() => IsLrcPreviewPlaying = false);
                }
            })
            {
                IsBackground = true,
                Name = "KakiLrcPreview"
            };
            _lrcPreviewThread.Start();
        }

        public void PauseLrcPreview() => IsLrcPreviewPlaying = false;

        public void StopLrcPreview()
        {
            _lrcPreviewStopReq = true;
            IsLrcPreviewPlaying = false;
            try { _lrcPreviewThread?.Join(250); } catch { }
            _lrcPreviewThread = null;
            LrcPreviewPositionSec = 0;
        }
    }
}
