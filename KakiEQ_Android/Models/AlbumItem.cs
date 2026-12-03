using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace KakiEQ_Android.Models
{
    public class AlbumItem : INotifyPropertyChanged
    {
        private string _title = string.Empty;
        public string Title
        {
            get => _title;
            set
            {
                if (_title != value)
                {
                    _title = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _artist = string.Empty;
        public string Artist
        {
            get => _artist;
            set
            {
                if (_artist != value)
                {
                    _artist = value;
                    OnPropertyChanged();
                }
            }
        }

        private string? _coverImagePath;
        public string? CoverImagePath
        {
            get => Helpers.ImageHelper.EnsureDisplayableImage(_coverImagePath);
            set
            {
                if (_coverImagePath != value)
                {
                    _coverImagePath = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CoverCardUrl));
                    OnPropertyChanged(nameof(CoverThumbUrl));
                }
            }
        }

        [JsonIgnore]
        public string? CoverCardUrl => Helpers.CoverImageHelper.GetImageUrl(_coverImagePath, Helpers.CoverImageSize.Card);

        [JsonIgnore]
        public string? CoverThumbUrl => Helpers.CoverImageHelper.GetImageUrl(_coverImagePath, Helpers.CoverImageSize.Thumb);

        private string _dominantColorHex = "#BB86FC";
        public string DominantColorHex
        {
            get => _dominantColorHex;
            set
            {
                if (_dominantColorHex != value)
                {
                    _dominantColorHex = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _isSelected;
        [JsonIgnore]
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _releaseType = "Álbum";
        public string ReleaseType
        {
            get => _releaseType;
            set
            {
                string norm = Helpers.ReleaseTypeHelper.NormalizeReleaseType(value);
                if (string.IsNullOrEmpty(norm)) norm = Helpers.ReleaseTypeHelper.TypeAlbum;
                if (_releaseType != norm)
                {
                    _releaseType = norm;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(TrackCountFormatted));
                }
            }
        }

        private int _trackCount;
        public int TrackCount
        {
            get => _trackCount;
            set
            {
                if (_trackCount != value)
                {
                    _trackCount = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(TrackCountFormatted));
                }
            }
        }

        public int Year { get; set; }
        public string YearText => Year > 0 ? Year.ToString() : string.Empty;

        [JsonIgnore]
        public List<Track> Tracks { get; set; } = new();

        public string TrackCountFormatted => $"{TrackCount} {(TrackCount == 1 ? "canción" : "canciones")}";

        public event PropertyChangedEventHandler? PropertyChanged;
        public void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
