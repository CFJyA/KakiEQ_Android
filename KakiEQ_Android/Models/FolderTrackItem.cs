using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace KakiEQ_Android.Models
{
    public class FolderTrackItem : INotifyPropertyChanged
    {
        private bool _isPlaying;
        private string _displayTitle = string.Empty;
        private string _displaySubTitle = string.Empty;

        public int Index { get; set; }
        public string FilePath { get; set; } = string.Empty;

        public string DisplayTitle
        {
            get => _displayTitle;
            set
            {
                if (_displayTitle != value)
                {
                    _displayTitle = value;
                    OnPropertyChanged();
                }
            }
        }

        public string DisplaySubTitle
        {
            get => _displaySubTitle;
            set
            {
                if (_displaySubTitle != value)
                {
                    _displaySubTitle = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                if (_isPlaying != value)
                {
                    _isPlaying = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
