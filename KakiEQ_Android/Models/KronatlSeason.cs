using System;
using System.Collections.Generic;
using System.Globalization;

namespace KakiEQ_Android.Models
{
    public enum KronatlSeasonType
    {
        Invierno,
        Primavera,
        Verano,
        Otoño,
        Anual
    }

    public class KronatlSeason
    {
        public string Id { get; set; } = string.Empty;
        public KronatlSeasonType Type { get; set; }
        public int Year { get; set; }
        public string Title { get; set; } = string.Empty;
        public string SeasonName { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string LoreDescription { get; set; } = string.Empty;
        public DateTime PeriodStart { get; set; }
        public DateTime PeriodEnd { get; set; }
        public DateTime ReleaseDate { get; set; }
        public bool IsReleased => DateTime.Now >= ReleaseDate;

        public string StatusBadgeText
        {
            get
            {
                if (IsReleased) return "LIBERADO";
                int weeksLeft = Math.Max(1, (int)Math.Ceiling((ReleaseDate - DateTime.Now).TotalDays / 7.0));
                return $"EN CURSO · SE LIBERA EN {weeksLeft} SEMANAS ({ReleaseDate.ToString("d 'de' MMMM", new CultureInfo("es-ES"))})";
            }
        }

        public string EmblemImagePath { get; set; } = string.Empty;
        public string ParticlesImagePath { get; set; } = string.Empty;
        public string EmblemAssetName { get; set; } = string.Empty;
        public string SeasonalBadgeText { get; set; } = "DÍA DE MUERTOS · OTOÑO";
        public string LoreBadgeText { get; set; } = "Cempasúchil y Ceniza";
        public string SubtitleQuote { get; set; } = string.Empty;
        public string OpenCodexBackground { get; set; } = "#FF6E1A";
        public string OpenCodexForeground { get; set; } = "#000000";
        public string CardBorderBrush { get; set; } = "#4A261C";
        public string CardBackground { get; set; } = "#17151A";

        public string AccentColor { get; set; } = "#FF7043";
        public string SecondaryAccentColor { get; set; } = "#00C853";
        public string TertiaryAccentColor { get; set; } = "#BB86FC";
        public string BackgroundGradientStart { get; set; } = "#34161C";
        public string BackgroundGradientEnd { get; set; } = "#120E18";
        public string PaletteDescription { get; set; } = "Naranjas, Verdes y Morados";

        public string PlaylistName => Type == KronatlSeasonType.Anual
            ? $"Kronatl: Anual {Year}"
            : $"Kronatl: {SeasonName} {Year}";

        public KronatlStats Stats { get; set; } = new();
        public List<Track> TopTracks { get; set; } = new();
        public int PlaylistId { get; set; }
        public bool IsPlaylistSavedInLibrary { get; set; }
    }
}
