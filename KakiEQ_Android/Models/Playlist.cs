using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace KakiEQ_Android.Models
{
    public class Playlist : INotifyPropertyChanged
    {
        private int _id;
        public int Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        private string _name = string.Empty;
        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); }
        }

        private DateTime _createdAt = DateTime.Now;
        public DateTime CreatedAt
        {
            get => _createdAt;
            set { _createdAt = value; OnPropertyChanged(); }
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
                    OnPropertyChanged(nameof(CoverHeroUrl));
                }
            }
        }

        [JsonIgnore]
        public string? CoverCardUrl => Helpers.CoverImageHelper.GetImageUrl(_coverImagePath, Helpers.CoverImageSize.Card);

        [JsonIgnore]
        public string? CoverThumbUrl => Helpers.CoverImageHelper.GetImageUrl(_coverImagePath, Helpers.CoverImageSize.Thumb);

        [JsonIgnore]
        public string? CoverHeroUrl => Helpers.CoverImageHelper.GetImageUrl(_coverImagePath, Helpers.CoverImageSize.Hero);

        [JsonIgnore]
        public bool IsKronatlPlaylist => Name?.StartsWith("Kronatl:", StringComparison.OrdinalIgnoreCase) == true;

        private string _description = string.Empty;
        public string Description
        {
            get => _description;
            set { _description = value; OnPropertyChanged(); }
        }

        private int _trackCount;
        public int TrackCount
        {
            get => _trackCount;
            set
            {
                _trackCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TrackCountFormatted));
            }
        }

        public List<int> TrackIds { get; set; } = new List<int>();
        public List<string> TrackFilePaths { get; set; } = new List<string>();

        [JsonIgnore]
        public bool IsCreateCard { get; set; }

        [JsonIgnore]
        public List<Track> Tracks { get; set; } = new();

        [JsonIgnore]
        public int EffectiveTrackCount => Math.Max(TrackCount, Math.Max(TrackIds?.Count ?? 0, Tracks?.Count ?? 0));

        public string TrackCountFormatted => EffectiveTrackCount == 1 ? "1 canción" : $"{EffectiveTrackCount} canciones";

        public event PropertyChangedEventHandler? PropertyChanged;
        public void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
