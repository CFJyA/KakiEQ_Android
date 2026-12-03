using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace KakiEQ_Android.Models
{
    public class LrcLine : INotifyPropertyChanged
    {
        private TimeSpan _timestamp;
        public TimeSpan Timestamp
        {
            get => _timestamp;
            set
            {
                if (_timestamp != value)
                {
                    _timestamp = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(TimestampFormatted));
                }
            }
        }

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

        private int _distanceFromActive = 99;
        public int DistanceFromActive
        {
            get => _distanceFromActive;
            set
            {
                if (_distanceFromActive != value)
                {
                    _distanceFromActive = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(OpacityFormatted));
                }
            }
        }

        public string FontWeightFormatted => IsActive ? "700" : "600";
        public double OpacityFormatted => IsActive ? 1.0 : (_distanceFromActive == 1 ? 0.65 : (_distanceFromActive == 2 ? 0.44 : 0.28));
        public double FontSizeFormatted => IsActive ? 26 : 19;
        public string ActiveForeground => IsActive ? "#FFFFFF" : "#CCCCCC";
        public string ActiveBackgroundBrush => IsActive ? "rgba(187, 134, 252, 0.16)" : "transparent";
        public string ActiveBorderBrush => IsActive ? "rgba(187, 134, 252, 0.36)" : "transparent";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
