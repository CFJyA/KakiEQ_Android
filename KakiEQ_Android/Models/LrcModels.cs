using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace KakiEQ_Android.Models
{
    public class LrcLine : INotifyPropertyChanged
    {
        public TimeSpan Timestamp { get; set; }
        public string Text { get; set; } = string.Empty;

        public string TimestampFormatted
        {
            get
            {
                int min = (int)Timestamp.TotalMinutes;
                int sec = Timestamp.Seconds;
                int hundredths = Timestamp.Milliseconds / 10;
                return $"[{min:D2}:{sec:D2}.{hundredths:D2}]";
            }
        }

        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive != value)
                {
                    _isActive = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(FontWeightFormatted));
                    OnPropertyChanged(nameof(OpacityFormatted));
                    OnPropertyChanged(nameof(FontSizeFormatted));
                    OnPropertyChanged(nameof(ActiveForeground));
                    OnPropertyChanged(nameof(ActiveBackgroundBrush));
                    OnPropertyChanged(nameof(ActiveBorderBrush));
                }
            }
        }

        public string FontWeightFormatted => IsActive ? "700" : "500";
        public double OpacityFormatted => IsActive ? 1.0 : 0.40;
        public double FontSizeFormatted => IsActive ? 26 : 18;
        public string ActiveForeground => IsActive ? "#FFFFFF" : "#CCCCCC";
        public string ActiveBackgroundBrush => IsActive ? "rgba(187, 134, 252, 0.15)" : "transparent";
        public string ActiveBorderBrush => IsActive ? "rgba(187, 134, 252, 0.35)" : "transparent";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
