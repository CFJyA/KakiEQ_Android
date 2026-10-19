using System;

namespace KakiEQ_Android.Helpers
{
    public static class ColorHelper
    {
        public const string DefaultAccent = "#BB86FC";
        public const string DefaultDarkBg = "#121212";

        public static string GetDefaultColor() => "#1E1E1E";

        public static string DarkenHex(string hex, double factor = 0.5)
        {
            try
            {
                hex = hex.Replace("#", "");
                if (hex.Length == 6)
                {
                    int r = (int)(Convert.ToByte(hex.Substring(0, 2), 16) * factor);
                    int g = (int)(Convert.ToByte(hex.Substring(2, 2), 16) * factor);
                    int b = (int)(Convert.ToByte(hex.Substring(4, 2), 16) * factor);
                    return $"#{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}";
                }
            }
            catch { }
            return "#1E1E1E";
        }
    }
}
