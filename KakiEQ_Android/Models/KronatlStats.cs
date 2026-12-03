using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace KakiEQ_Android.Models
{
    public class KronatlStats
    {
        // 1. Tiempo Total de Vibración
        public double TotalListeningHours { get; set; }
        public int TotalListeningMinutes { get; set; }
        public string TotalListeningFormatted => TotalListeningHours >= 1
            ? $"{(int)TotalListeningHours}h {TotalListeningMinutes % 60}m"
            : $"{TotalListeningMinutes} minutos";

        // 2. Pista del Alma (Top 1 Track)
        public Track? TopTrack { get; set; }
        public string TopTrackTitle => TopTrack?.Title ?? "Sin reproducciones";
        public string TopTrackArtist => TopTrack?.Artist ?? "—";
        public string? TopTrackCoverPath => TopTrack?.CoverImagePath;
        public string? TopTrackCoverUrl => Helpers.CoverImageHelper.GetImageUrl(TopTrackCoverPath, Helpers.CoverImageSize.Hero);
        public int TopTrackPlayCount { get; set; }
        public string TopTrackPeakTime { get; set; } = "—";
        public string TopTrackCamelotKey => TopTrack != null
            ? Helpers.CamelotColorConverter.NormalizeCamelotKey(TopTrack.CamelotKey)
            : string.Empty;
        public int TopTrackBpm => TopTrack != null && TopTrack.Bpm > 0
            ? (int)Math.Round(TopTrack.Bpm)
            : AverageBpm;

        // 3. Artista Refugio (Top Artist)
        public string TopArtist { get; set; } = "Artista";
        public double TopArtistHours { get; set; }
        public int TopArtistMinutes { get; set; }
        public string TopArtistTimeFormatted => TopArtistHours >= 1
            ? $"{(int)TopArtistHours}h {TopArtistMinutes % 60}m"
            : $"{TopArtistMinutes}m";
        public string? TopArtistPhotoPath { get; set; }
        public string? TopArtistPhotoUrl => Helpers.CoverImageHelper.GetImageUrl(TopArtistPhotoPath, Helpers.CoverImageSize.Card);
        public List<string> TopArtistTopSongs { get; set; } = new();

        // 4. Espectro Armónico Predominante
        public string DominantCamelotKey { get; set; } = "8A";
        public string SecondaryCamelotKey { get; set; } = "9A";
        public string CamelotSpectrumFormatted => !string.IsNullOrEmpty(SecondaryCamelotKey)
            ? $"{DominantCamelotKey} / {SecondaryCamelotKey}"
            : DominantCamelotKey;
        public string CamelotMoodDescription { get; set; } = "Energía melódica y contemplativa";

        // 5. Pulso Cardinal
        public int AverageBpm { get; set; } = 120;
        public string BpmRhythmDescription => AverageBpm switch
        {
            < 90 => "Tempo calmo, introspectivo y reflexivo",
            < 115 => "Pulso sereno, fluido y armónico",
            < 130 => "Ritmo enérgico, constante y dinámico",
            _ => "Cadencia veloz, vibrante y apasionada"
        };

        // 6. Pico de Obsidiana
        public DateTime ObsidianPeakDate { get; set; }
        public string ObsidianPeakDateFormatted => ObsidianPeakDate != default
            ? ObsidianPeakDate.ToString("d 'de' MMMM, yyyy", new CultureInfo("es-ES"))
            : "Día pico de escucha";
        public double ObsidianPeakHours { get; set; }
        public string ObsidianPeakHoursFormatted => $"{(int)ObsidianPeakHours}h {((int)(ObsidianPeakHours * 60)) % 60}m de flujo sonoro";

        // 7. Álbum de Escucha Pura
        public string PureAlbumTitle { get; set; } = "Álbum Completo";
        public string PureAlbumArtist { get; set; } = "Artista";
        public string? PureAlbumCoverPath { get; set; }
        public string? PureAlbumCoverUrl => Helpers.CoverImageHelper.GetImageUrl(PureAlbumCoverPath, Helpers.CoverImageSize.Card);
        public int PureAlbumPlaysCount { get; set; }

        // 8. Índice de Fidelidad Auditiva
        public int LosslessPercentage { get; set; } = 85;
        public int LossyPercentage => Math.Max(0, 100 - LosslessPercentage);
        public string FidelitySummary => $"{LosslessPercentage}% Lossless / Hi-Res (FLAC / 24-bit)";
        public string TechnicalFormatBreakdown { get; set; } = "FLAC 24-bit · WAV · PCM 32-bit";

        public List<TopArtistItem> Top5Artists { get; set; } = new();
        public List<TopTrackItem> Top5Tracks { get; set; } = new();
    }

    public class TopArtistItem
    {
        public int Rank { get; set; }
        public string Name { get; set; } = string.Empty;
        public string TimeFormatted { get; set; } = string.Empty;
        public string? PhotoPath { get; set; }
        public string? PhotoUrl => Helpers.CoverImageHelper.GetImageUrl(PhotoPath, Helpers.CoverImageSize.Thumb);
        public bool HasPhoto => !string.IsNullOrEmpty(PhotoPath) && File.Exists(PhotoPath);
    }

    public class TopTrackItem
    {
        public int Rank { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string? CoverPath { get; set; }
        public string? CoverUrl => Helpers.CoverImageHelper.GetImageUrl(CoverPath, Helpers.CoverImageSize.Thumb);
        public bool HasCover => !string.IsNullOrEmpty(CoverPath) && File.Exists(CoverPath);
        public int PlayCount { get; set; }
        public string PlayCountFormatted => $"{PlayCount} plays";
        public string PlayCountShort => $"{PlayCount}p";
    }
}
