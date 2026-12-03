using System;
using System.Collections.Generic;

namespace KakiEQ_Android.Helpers
{
    /// <summary>
    /// Mapea códigos de la Rueda Camelot (1A-12A y 1B-12B) a sus colores Hexadecimales oficiales
    /// y calcula automáticamente el color de texto de contraste (#FFFFFF o #000000) según luminosidad.
    /// </summary>
    public static class CamelotColorConverter
    {
        private static readonly Dictionary<string, (byte R, byte G, byte B, string Hex)> CamelotColors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1A"] = (0x00, 0xB0, 0x74, "#00B074"),
            ["1B"] = (0x00, 0xB0, 0x74, "#00B074"),
            ["2A"] = (0x00, 0xB8, 0x94, "#00B894"),
            ["2B"] = (0x00, 0xB8, 0x94, "#00B894"),
            ["3A"] = (0x00, 0xCE, 0xC9, "#00CEC9"),
            ["3B"] = (0x00, 0xCE, 0xC9, "#00CEC9"),
            ["4A"] = (0x09, 0x84, 0xE3, "#0984E3"),
            ["4B"] = (0x09, 0x84, 0xE3, "#0984E3"),
            ["5A"] = (0x48, 0x34, 0xD4, "#4834D4"),
            ["5B"] = (0x48, 0x34, 0xD4, "#4834D4"),
            ["6A"] = (0x6C, 0x5C, 0xE7, "#6C5CE7"),
            ["6B"] = (0x6C, 0x5C, 0xE7, "#6C5CE7"),
            ["7A"] = (0xE8, 0x43, 0x93, "#E84393"),
            ["7B"] = (0xE8, 0x43, 0x93, "#E84393"),
            ["8A"] = (0xD6, 0x30, 0x31, "#D63031"),
            ["8B"] = (0xD6, 0x30, 0x31, "#D63031"),
            ["9A"] = (0xE1, 0x70, 0x55, "#E17055"),
            ["9B"] = (0xE1, 0x70, 0x55, "#E17055"),
            ["10A"] = (0xF0, 0x93, 0x2B, "#F0932B"),
            ["10B"] = (0xF0, 0x93, 0x2B, "#F0932B"),
            ["11A"] = (0xFD, 0xCB, 0x6E, "#FDCB6E"),
            ["11B"] = (0xFD, 0xCB, 0x6E, "#FDCB6E"),
            ["12A"] = (0x6A, 0xB0, 0x4C, "#6AB04C"),
            ["12B"] = (0x6A, 0xB0, 0x4C, "#6AB04C")
        };

        public static string NormalizeCamelotKey(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return string.Empty;

            string trimmed = key.Trim().ToUpperInvariant();
            if (CamelotColors.ContainsKey(trimmed))
                return trimmed;

            if (trimmed.Length == 3 && trimmed[0] == '0')
            {
                string withoutZero = trimmed.Substring(1);
                if (CamelotColors.ContainsKey(withoutZero))
                    return withoutZero;
            }

            string mapped = HarmonicAnalysisHelper.MapKeyToCamelot(trimmed);
            if (!string.IsNullOrEmpty(mapped) && CamelotColors.ContainsKey(mapped))
                return mapped;

            return string.Empty;
        }

        public static (byte R, byte G, byte B) GetRgb(string? camelotKey)
        {
            string normalized = NormalizeCamelotKey(camelotKey);
            if (!string.IsNullOrEmpty(normalized) && CamelotColors.TryGetValue(normalized, out var c))
            {
                return (c.R, c.G, c.B);
            }
            return (0x6C, 0x5C, 0xE7);
        }

        public static string GetHexColor(string? camelotKey)
        {
            string normalized = NormalizeCamelotKey(camelotKey);
            if (!string.IsNullOrEmpty(normalized) && CamelotColors.TryGetValue(normalized, out var c))
            {
                return c.Hex;
            }
            return "#6C5CE7";
        }

        public static string GetForegroundHex(string? camelotKey)
        {
            string normalized = NormalizeCamelotKey(camelotKey);
            if (string.IsNullOrEmpty(normalized))
                return "#FFFFFF";

            var (r, g, b) = GetRgb(normalized);
            double luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
            return luminance >= 0.64 ? "#000000" : "#FFFFFF";
        }
    }
}
