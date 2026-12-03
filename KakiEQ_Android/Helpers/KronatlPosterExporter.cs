using System;
using System.IO;
using System.Threading.Tasks;
using KakiEQ_Android.Models;

#if ANDROID
using Android.Graphics;
using Android.Media;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using ARectF = Android.Graphics.RectF;
#endif

namespace KakiEQ_Android.Helpers
{
    public static class KronatlPosterExporter
    {
        public static async Task<string?> ExportPosterAsync(KronatlSeason season)
        {
            if (season == null) return null;

#if ANDROID
            try
            {
                string? aztecPath = await AssetHelper.EnsureRawAssetExtractedAsync("NewWaveAztec.ttf");
                string? logoPath = await AssetHelper.EnsureRawAssetExtractedAsync("Kaki_Oficial_Blanco.png");
                string emblemFileName = season.Type switch
                {
                    KronatlSeasonType.Invierno => "kronatl_emblem_invierno.png",
                    KronatlSeasonType.Primavera => "kronatl_emblem_primavera.png",
                    KronatlSeasonType.Verano => "kronatl_emblem_verano.png",
                    KronatlSeasonType.Otoño => "kronatl_emblem_otono.png",
                    _ => "kronatl_emblem_anual.png"
                };
                string? emblemPath = await AssetHelper.EnsureRawAssetExtractedAsync(emblemFileName);

                return await Task.Run(() => RenderAndroidPoster(season, aztecPath, logoPath, emblemPath));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KronatlPosterExporter] Error: {ex.Message}");
                return null;
            }
#else
            await Task.CompletedTask;
            return null;
#endif
        }

#if ANDROID
        private static string? RenderAndroidPoster(KronatlSeason season, string? aztecPath, string? logoPath, string? emblemPath)
        {
            const int width = 1920;
            const int height = 1080;

            using var bmp = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!);
            using var canvas = new Canvas(bmp!);
            var stats = season.Stats;

            var bgCol = AColor.ParseColor("#0F0C16");
            canvas.DrawColor(bgCol);

            var primaryAccent = ParseColor(season.AccentColor, "#FF6E1A");
            var secondaryAccent = ParseColor(season.SecondaryAccentColor, "#00E676");
            var tertiaryAccent = ParseColor(season.TertiaryAccentColor, "#9C27B0");
            var textWhite = AColor.White;
            var textSubtle = AColor.ParseColor("#D0C8DE");
            var textMuted = AColor.ParseColor("#837B96");
            var cardBg = AColor.ParseColor("#161122");
            var cardBorder = AColor.ParseColor("#302042");

            Typeface? aztecTf = null;
            if (!string.IsNullOrEmpty(aztecPath) && File.Exists(aztecPath))
            {
                try { aztecTf = Typeface.CreateFromFile(aztecPath); } catch { }
            }
            var sansBold = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold)!;
            var sansReg = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Normal)!;
            var titleTf = aztecTf ?? sansBold;

            using var fillPaint = new APaint(PaintFlags.AntiAlias);
            fillPaint.SetStyle(APaint.Style.Fill);

            using var strokePaint = new APaint(PaintFlags.AntiAlias);
            strokePaint.SetStyle(APaint.Style.Stroke);

            using var textPaint = new APaint(PaintFlags.AntiAlias);

            // 1. Ambient glow orbs
            DrawGlowOrb(canvas, 360, 280, 260, AColor.Argb(45, primaryAccent.R, primaryAccent.G, primaryAccent.B));
            DrawGlowOrb(canvas, 1550, 380, 250, AColor.Argb(38, tertiaryAccent.R, tertiaryAccent.G, tertiaryAccent.B));
            DrawGlowOrb(canvas, 1050, 780, 240, AColor.Argb(30, secondaryAccent.R, secondaryAccent.G, secondaryAccent.B));

            // 2. Top header bar
            int logoX = 80, logoY = 46, logoSize = 64;
            DrawScaledBitmap(canvas, logoPath, logoX, logoY, logoSize, logoSize);

            textPaint.SetTypeface(titleTf);
            textPaint.Color = textWhite;
            textPaint.TextSize = 36f;
            textPaint.TextAlign = APaint.Align.Left;
            canvas.DrawText("KAKI EQ", logoX + logoSize + 18, logoY + 34, textPaint);

            textPaint.SetTypeface(sansReg);
            textPaint.Color = textMuted;
            textPaint.TextSize = 16f;
            canvas.DrawText("RECAP TEMPORAL · ALTA FIDELIDAD", logoX + logoSize + 20, logoY + 58, textPaint);

            int emblemX = 510, emblemY = logoY + 2, emblemSize = 58;
            DrawScaledBitmap(canvas, emblemPath, emblemX, emblemY, emblemSize, emblemSize);

            int pillX = emblemX + emblemSize + 16, pillY = logoY + 6, pillW = 380, pillH = 48;
            DrawRoundedRect(canvas, fillPaint, strokePaint, pillX, pillY, pillW, pillH, 16, cardBg, primaryAccent, 2f);
            textPaint.SetTypeface(titleTf);
            textPaint.Color = primaryAccent;
            textPaint.TextSize = 22f;
            textPaint.TextAlign = APaint.Align.Center;
            canvas.DrawText(season.Title.ToUpperInvariant(), pillX + pillW / 2f, pillY + 32, textPaint);

            int b1X = pillX + pillW + 18, b1W = 215;
            DrawRoundedRect(canvas, fillPaint, strokePaint, b1X, pillY, b1W, pillH, 14, primaryAccent, primaryAccent, 0f);
            textPaint.SetTypeface(sansBold);
            textPaint.Color = AColor.Black;
            textPaint.TextSize = 15f;
            canvas.DrawText(Truncate(season.SeasonalBadgeText, 24), b1X + b1W / 2f, pillY + 30, textPaint);

            int b2X = b1X + b1W + 14, b2W = 195;
            DrawRoundedRect(canvas, fillPaint, strokePaint, b2X, pillY, b2W, pillH, 14, AColor.ParseColor("#2D163D"), AColor.ParseColor("#4F2368"), 1.2f);
            textPaint.SetTypeface(sansReg);
            textPaint.Color = AColor.ParseColor("#D8B4FE");
            textPaint.TextSize = 15f;
            canvas.DrawText(Truncate(season.LoreBadgeText, 22), b2X + b2W / 2f, pillY + 30, textPaint);

            // 3. Left column: Hero Top Track card
            int leftCardX = 80, leftCardY = 145, leftCardW = 550, leftCardH = 875;
            DrawRoundedRect(canvas, fillPaint, strokePaint, leftCardX, leftCardY, leftCardW, leftCardH, 24, cardBg, cardBorder, 1.5f);

            textPaint.SetTypeface(titleTf);
            textPaint.Color = primaryAccent;
            textPaint.TextSize = 20f;
            textPaint.TextAlign = APaint.Align.Center;
            canvas.DrawText("PISTA DEL ALMA DE LA ESTACIÓN", leftCardX + leftCardW / 2f, leftCardY + 46, textPaint);

            int coverSize = 370;
            int coverX = leftCardX + (leftCardW - coverSize) / 2;
            int coverY = leftCardY + 72;

            if (!string.IsNullOrEmpty(stats.TopTrackCoverPath) && File.Exists(stats.TopTrackCoverPath))
            {
                DrawRoundedCover(canvas, stats.TopTrackCoverPath, coverX, coverY, coverSize, 20f);
            }
            else
            {
                DrawRoundedRect(canvas, fillPaint, strokePaint, coverX, coverY, coverSize, coverSize, 20, AColor.ParseColor("#1E172A"), primaryAccent, 2f);
                textPaint.Color = primaryAccent;
                textPaint.TextSize = 84f;
                canvas.DrawText("♫", coverX + coverSize / 2f, coverY + coverSize / 2f + 26, textPaint);
            }
            DrawRoundedRect(canvas, null, strokePaint, coverX, coverY, coverSize, coverSize, 20, AColor.Transparent, AColor.Argb(180, primaryAccent.R, primaryAccent.G, primaryAccent.B), 2.5f);

            int textCenterY = coverY + coverSize + 56;
            textPaint.SetTypeface(sansBold);
            textPaint.Color = textWhite;
            textPaint.TextSize = 40f;
            canvas.DrawText(Truncate(stats.TopTrackTitle, 24), leftCardX + leftCardW / 2f, textCenterY, textPaint);

            textPaint.SetTypeface(sansReg);
            textPaint.Color = AColor.ParseColor("#D0BCFF");
            textPaint.TextSize = 24f;
            canvas.DrawText(Truncate(stats.TopTrackArtist, 30), leftCardX + leftCardW / 2f, textCenterY + 44, textPaint);

            textPaint.Color = textMuted;
            textPaint.TextSize = 17f;
            canvas.DrawText($"Pico de escucha: {stats.TopTrackPeakTime}", leftCardX + leftCardW / 2f, textCenterY + 78, textPaint);

            int badgesY = leftCardY + leftCardH - 74, badgeH = 48;
            int p1X = leftCardX + 35, p1W = 145;
            DrawRoundedRect(canvas, fillPaint, strokePaint, p1X, badgesY, p1W, badgeH, 14, AColor.ParseColor("#201630"), cardBorder, 1.2f);
            textPaint.SetTypeface(sansBold);
            textPaint.Color = textWhite;
            textPaint.TextSize = 18f;
            canvas.DrawText($"{stats.TopTrackPlayCount} Plays", p1X + p1W / 2f, badgesY + 30, textPaint);

            int p2X = p1X + p1W + 16, p2W = 160;
            string trackKey = !string.IsNullOrEmpty(stats.TopTrackCamelotKey) ? stats.TopTrackCamelotKey : stats.DominantCamelotKey;
            var (cr, cg, cb) = CamelotColorConverter.GetRgb(trackKey);
            var camelotCol = AColor.Rgb(cr, cg, cb);
            var camelotTxt = (cr * 0.299 + cg * 0.587 + cb * 0.114) > 135 ? AColor.Black : AColor.White;
            DrawRoundedRect(canvas, fillPaint, strokePaint, p2X, badgesY, p2W, badgeH, 14, camelotCol, cardBorder, 1f);
            textPaint.Color = camelotTxt;
            textPaint.TextSize = 19f;
            canvas.DrawText(string.IsNullOrEmpty(trackKey) ? "8A" : trackKey, p2X + p2W / 2f, badgesY + 31, textPaint);

            int p3X = p2X + p2W + 16, p3W = 125;
            DrawRoundedRect(canvas, fillPaint, strokePaint, p3X, badgesY, p3W, badgeH, 14, AColor.ParseColor("#201630"), cardBorder, 1.2f);
            textPaint.Color = textWhite;
            textPaint.TextSize = 18f;
            canvas.DrawText($"{stats.TopTrackBpm} BPM", p3X + p3W / 2f, badgesY + 30, textPaint);

            // 4. Right side: 2x2 Bento cards + Bottom Waveform panel
            int col0X = 660, col1X = 1260, bentoW = 580, bentoH = 260, row0Y = 145, row1Y = 430;
            DrawBentoCard(canvas, fillPaint, strokePaint, textPaint, col0X, row0Y, bentoW, bentoH, cardBg, cardBorder,
                "TIEMPO TOTAL DE VIBRACIÓN", stats.TotalListeningFormatted, primaryAccent,
                "Horas inmersivas en la estación",
                "El flujo continuo de música que acompañó tus días sin interrupción.", textWhite, textSubtle, textMuted, titleTf, sansBold, sansReg);

            string artistLore = stats.TopArtistTopSongs != null && stats.TopArtistTopSongs.Count > 0
                ? $"Pistas clave: {string.Join(" · ", stats.TopArtistTopSongs)}"
                : "Tu compañía sonora más leal este ciclo.";
            DrawBentoCard(canvas, fillPaint, strokePaint, textPaint, col1X, row0Y, bentoW, bentoH, cardBg, cardBorder,
                "ARTISTA REFUGIO", Truncate(stats.TopArtist, 22), AColor.ParseColor("#BB86FC"),
                $"{stats.TopArtistTimeFormatted} escuchadas en total",
                artistLore, textWhite, textSubtle, textMuted, titleTf, sansBold, sansReg);

            DrawBentoCard(canvas, fillPaint, strokePaint, textPaint, col0X, row1Y, bentoW, bentoH, cardBg, cardBorder,
                "PICO DE OBSIDIANA", stats.ObsidianPeakDateFormatted, primaryAccent,
                $"{stats.ObsidianPeakHoursFormatted}",
                "El día exacto en que la música tomó el control total de tu jornada.", textWhite, textSubtle, textMuted, titleTf, sansBold, sansReg);

            string pureAlbumName = string.IsNullOrEmpty(stats.PureAlbumTitle) || stats.PureAlbumTitle == "—" ? "Todo el catálogo" : stats.PureAlbumTitle;
            DrawBentoCard(canvas, fillPaint, strokePaint, textPaint, col1X, row1Y, bentoW, bentoH, cardBg, cardBorder,
                "ÍNDICE DE FIDELIDAD AUDITIVA", $"{stats.LosslessPercentage}% Lossless / Hi-Res", secondaryAccent,
                "Audio sin pérdidas (FLAC / WAV / 24-bit)",
                $"Álbum Puro: {pureAlbumName} (reproducido íntegramente sin saltos).", textWhite, textSubtle, textMuted, titleTf, sansBold, sansReg);

            // 5. Bottom Spectrum panel
            int row2Y = 715, row2H = 305, wideW = col1X + bentoW - col0X;
            DrawRoundedRect(canvas, fillPaint, strokePaint, col0X, row2Y, wideW, row2H, 20, cardBg, cardBorder, 1.5f);

            textPaint.SetTypeface(titleTf);
            textPaint.Color = secondaryAccent;
            textPaint.TextSize = 20f;
            textPaint.TextAlign = APaint.Align.Left;
            canvas.DrawText("ESPECTRO ARMÓNICO & PULSO CARDINAL", col0X + 28, row2Y + 42, textPaint);

            int spY = row2Y + 66, spH = 38;
            int sp1X = col0X + 28, sp1W = 330;
            DrawRoundedRect(canvas, fillPaint, strokePaint, sp1X, spY, sp1W, spH, 12, AColor.ParseColor("#201630"), cardBorder, 1f);
            textPaint.SetTypeface(sansReg);
            textPaint.Color = secondaryAccent;
            textPaint.TextSize = 15.5f;
            textPaint.TextAlign = APaint.Align.Center;
            string moodLabel = stats.DominantCamelotKey.EndsWith("B", StringComparison.OrdinalIgnoreCase)
                ? "Armonía Mayor Luminosa" : "Armonía Introspectiva";
            canvas.DrawText($"{stats.CamelotSpectrumFormatted} · {moodLabel}", sp1X + sp1W / 2f, spY + 24, textPaint);

            int sp2X = sp1X + sp1W + 16, sp2W = 320;
            DrawRoundedRect(canvas, fillPaint, strokePaint, sp2X, spY, sp2W, spH, 12, AColor.ParseColor("#201630"), cardBorder, 1f);
            textPaint.Color = primaryAccent;
            canvas.DrawText(Truncate($"{stats.AverageBpm} BPM · {stats.BpmRhythmDescription}", 38), sp2X + sp2W / 2f, spY + 24, textPaint);

            int sp3X = sp2X + sp2W + 16, sp3W = wideW - (sp3X - col0X) - 28;
            DrawRoundedRect(canvas, fillPaint, strokePaint, sp3X, spY, sp3W, spH, 12, AColor.ParseColor("#201630"), cardBorder, 1f);
            textPaint.Color = AColor.ParseColor("#D0BCFF");
            canvas.DrawText(Truncate(stats.TechnicalFormatBreakdown, 44), sp3X + sp3W / 2f, spY + 24, textPaint);

            // 76-bar symmetric waveform
            int waveY = row2Y + 205, waveBars = 76, barW = 10, barGap = 5;
            int totalWaveW = waveBars * (barW + barGap) - barGap;
            int waveStartX = col0X + (wideW - totalWaveW) / 2;
            var waveRnd = new Random(season.Title.GetHashCode());

            for (int b = 0; b < waveBars; b++)
            {
                double norm = Math.Sin((double)b / waveBars * Math.PI);
                int barH = (int)(norm * (28 + waveRnd.Next(10, 52)));
                int bx = waveStartX + b * (barW + barGap);
                var baseCol = b < waveBars / 3 ? primaryAccent : (b < (waveBars * 2) / 3 ? tertiaryAccent : secondaryAccent);
                fillPaint.Color = AColor.Argb((byte)(150 + norm * 105), baseCol.R, baseCol.G, baseCol.B);
                canvas.DrawRoundRect(new ARectF(bx, waveY - barH, bx + barW, waveY + barH), 4f, 4f, fillPaint);
            }

            // Save to Android Pictures/KakiEQ/Kronatl
            string? picturesRoot = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryPictures)?.AbsolutePath;
            string outputDir = !string.IsNullOrEmpty(picturesRoot)
                ? System.IO.Path.Combine(picturesRoot, "KakiEQ", "Kronatl")
                : System.IO.Path.Combine(FileSystem.AppDataDirectory, "Pictures", "KakiEQ", "Kronatl");

            string fileName = $"Kronatl_{season.Id}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            string fullPath;
            try
            {
                Directory.CreateDirectory(outputDir);
                fullPath = System.IO.Path.Combine(outputDir, fileName);
                using var fs = File.Create(fullPath);
                bmp.Compress(Bitmap.CompressFormat.Png!, 100, fs);
            }
            catch
            {
                outputDir = System.IO.Path.Combine(FileSystem.AppDataDirectory, "KronatlPosters");
                Directory.CreateDirectory(outputDir);
                fullPath = System.IO.Path.Combine(outputDir, fileName);
                using var fs = File.Create(fullPath);
                bmp.Compress(Bitmap.CompressFormat.Png!, 100, fs);
            }

            try
            {
                var ctx = Android.App.Application.Context;
                MediaScannerConnection.ScanFile(ctx, new[] { fullPath }, new[] { "image/png" }, null);
            }
            catch { }

            return fullPath;
        }

        private static void DrawGlowOrb(Canvas canvas, float cx, float cy, float radius, AColor color)
        {
            using var shader = new RadialGradient(cx, cy, radius, new int[] { color.ToArgb(), AColor.Transparent.ToArgb() }, null, Shader.TileMode.Clamp!);
            using var p = new APaint(PaintFlags.AntiAlias);
            p.SetShader(shader);
            canvas.DrawCircle(cx, cy, radius, p);
        }

        private static void DrawScaledBitmap(Canvas canvas, string? path, int x, int y, int w, int h)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                using var raw = BitmapFactory.DecodeFile(path);
                if (raw == null) return;
                using var scaled = Bitmap.CreateScaledBitmap(raw, w, h, true);
                if (scaled != null) canvas.DrawBitmap(scaled, x, y, null);
            }
            catch { }
        }

        private static void DrawRoundedCover(Canvas canvas, string path, int x, int y, int size, float radius)
        {
            try
            {
                using var raw = BitmapFactory.DecodeFile(path);
                if (raw == null) return;
                using var scaled = Bitmap.CreateScaledBitmap(raw, size, size, true);
                if (scaled == null) return;
                int save = canvas.Save();
                using var clip = new Android.Graphics.Path();
                clip.AddRoundRect(new ARectF(x, y, x + size, y + size), radius, radius, Android.Graphics.Path.Direction.Cw!);
                canvas.ClipPath(clip);
                canvas.DrawBitmap(scaled, x, y, null);
                canvas.RestoreToCount(save);
            }
            catch { }
        }

        private static void DrawRoundedRect(Canvas canvas, APaint? fill, APaint stroke, float x, float y, float w, float h, float r, AColor bg, AColor border, float strokeW)
        {
            var rect = new ARectF(x, y, x + w, y + h);
            if (fill != null)
            {
                fill.Color = bg;
                canvas.DrawRoundRect(rect, r, r, fill);
            }
            if (strokeW > 0f)
            {
                stroke.Color = border;
                stroke.StrokeWidth = strokeW;
                canvas.DrawRoundRect(rect, r, r, stroke);
            }
        }

        private static void DrawBentoCard(Canvas canvas, APaint fill, APaint stroke, APaint text,
            int x, int y, int w, int h, AColor bg, AColor border,
            string label, string value, AColor accent, string subtitle, string lore,
            AColor textWhite, AColor textSubtle, AColor textMuted, Typeface titleTf, Typeface boldTf, Typeface regTf)
        {
            DrawRoundedRect(canvas, fill, stroke, x, y, w, h, 20, bg, border, 1.5f);
            text.TextAlign = APaint.Align.Left;

            text.SetTypeface(titleTf);
            text.Color = accent;
            text.TextSize = 20f;
            canvas.DrawText(label, x + 28, y + 46, text);

            text.SetTypeface(boldTf);
            text.Color = textWhite;
            text.TextSize = value.Length > 20 ? 32f : (value.Length > 14 ? 35f : 39f);
            canvas.DrawText(value, x + 28, y + 104, text);

            text.SetTypeface(regTf);
            text.Color = textSubtle;
            text.TextSize = 18.5f;
            canvas.DrawText(subtitle, x + 28, y + 158, text);

            text.Color = textMuted;
            text.TextSize = 15.5f;
            canvas.DrawText(Truncate(lore, 68), x + 28, y + 204, text);
        }

        private static AColor ParseColor(string? hex, string fallback)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(hex))
                    return AColor.ParseColor(hex.Trim());
            }
            catch { }
            return AColor.ParseColor(fallback);
        }

        private static string Truncate(string? value, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(value)) return "—";
            return value.Length <= maxChars ? value : value.Substring(0, maxChars - 1) + "…";
        }
#endif
    }
}
