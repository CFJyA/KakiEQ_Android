using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace KakiEQ_Android.Models
{
    public class ArtistItem : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        public string Name
        {
            get => _name;
            set
            {
                if (_name != value)
                {
                    _name = value;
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
                }
            }
        }

        [JsonIgnore]
        public string? CoverCardUrl => Helpers.CoverImageHelper.GetImageUrl(_coverImagePath, Helpers.CoverImageSize.Card);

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

        private int _albumCount;
        public int AlbumCount
        {
            get => _albumCount;
            set
            {
                if (_albumCount != value)
                {
                    _albumCount = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatsSummary));
                }
            }
        }

        public string TrackCountFormatted => TrackCount == 1 ? "1 canción" : $"{TrackCount} canciones";
        public string StatsSummary => $"{AlbumCount} {(AlbumCount == 1 ? "álbum" : "álbumes")} · {TrackCountFormatted}";

        public event PropertyChangedEventHandler? PropertyChanged;
        public void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
