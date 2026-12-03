using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;
using Microsoft.Maui.Storage;

#if ANDROID
using Android.Provider;
#endif

namespace KakiEQ_Android.Services.Data
{
    public class LibraryService
    {
        private readonly DatabaseService _dbService;
        private readonly string? _customCoversFolder;

        private static readonly HashSet<string> SupportedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".wma", ".opus"
        };

        public LibraryService(DatabaseService dbService, string? customCoversFolder = null)
        {
            _dbService = dbService;
            _customCoversFolder = customCoversFolder;
        }

        public async Task<int> ScanFolderAsync(string? folderPath = null, IProgress<(int current, int total, string file)>? progress = null)
        {
            var (count, _) = await ScanFolderWithStatusAsync(folderPath, progress);
            return count;
        }

        public async Task<(int totalCount, bool hasChanges)> ScanFolderWithStatusAsync(
            string? folderPath,
            IProgress<(int current, int total, string file)>? progress = null)
        {
            var scannedFiles = await Task.Run(() => CollectAudioFiles(folderPath));
            int total = scannedFiles.Count;

            if (total == 0)
            {
                var prevEmptyCheck = await _dbService.GetAllTracksAsync();
                if (prevEmptyCheck.Count > 0 && !string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath))
                {
                    await _dbService.InsertTracksAsync(Array.Empty<Track>());
                    return (0, true);
                }
                return (0, false);
            }

            string baseFolder = !string.IsNullOrWhiteSpace(_dbService.DataFolder)
                ? _dbService.DataFolder
                : FileSystem.AppDataDirectory;
            if (string.IsNullOrEmpty(baseFolder))
            {
                baseFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakiEQ");
            }

            var cacheFolder = !string.IsNullOrWhiteSpace(_customCoversFolder)
                ? _customCoversFolder
                : Path.Combine(baseFolder, "Covers");
            Directory.CreateDirectory(cacheFolder);

            var existingTracks = await _dbService.GetAllTracksAsync();
            var existingMap = new Dictionary<string, Track>(existingTracks.Count, StringComparer.OrdinalIgnoreCase);
            int maxExistingId = 0;
            foreach (var t in existingTracks)
            {
                if (t.Id > maxExistingId) maxExistingId = t.Id;
                if (!string.IsNullOrEmpty(t.FilePath) && !existingMap.ContainsKey(t.FilePath))
                {
                    existingMap[t.FilePath] = t;
                }
            }

            int nextAvailableId = maxExistingId + 1;
            var usedTrackIds = new HashSet<int>();
            var workItems = new (FileInfo info, string ext, int stableId, Track? existing)[total];

            for (int i = 0; i < total; i++)
            {
                var (fi, ext) = scannedFiles[i];
                string fullPath = fi.FullName;
                existingMap.TryGetValue(fullPath, out var existing);

                int stableTrackId;
                if (existing != null && existing.Id > 0 && usedTrackIds.Add(existing.Id))
                {
                    stableTrackId = existing.Id;
                }
                else
                {
                    while (!usedTrackIds.Add(nextAvailableId))
                    {
                        nextAvailableId++;
                    }
                    stableTrackId = nextAvailableId++;
                }

                workItems[i] = (fi, ext, stableTrackId, existing);
            }

            var knownCoverFiles = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var coverFile in Directory.EnumerateFiles(cacheFolder))
                {
                    knownCoverFiles.TryAdd(Path.GetFileName(coverFile), 0);
                }
            }
            catch { }

            var coverWriteLocks = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var folderExternalCoverCache = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var results = new Track[total];

            int parsedOrUpdatedCount = 0;
            int processedCount = 0;
            long lastReportTicks = 0;
            long reportIntervalTicks = Stopwatch.Frequency / 14;
            int maxParallelism = Math.Clamp(Environment.ProcessorCount, 4, 8);

            await Task.Run(() =>
            {
                Parallel.For(
                    0,
                    total,
                    new ParallelOptions { MaxDegreeOfParallelism = maxParallelism },
                    () => MD5.Create(),
                    (idx, state, md5) =>
                    {
                        var (fi, extDot, stableTrackId, existing) = workItems[idx];
                        string file = fi.FullName;
                        long fileLen = fi.Length;
                        long lastWriteTicks = fi.LastWriteTimeUtc.Ticks;

                        if (existing != null &&
                            existing.FileSize > 0 &&
                            existing.FileSize == fileLen &&
                            existing.LastWriteTimeUtcTicks == lastWriteTicks)
                        {
                            bool coverStillOk = string.IsNullOrEmpty(existing.CoverImagePath);
                            if (!coverStillOk)
                            {
                                string covFileName = Path.GetFileName(existing.CoverImagePath!);
                                coverStillOk = knownCoverFiles.ContainsKey(covFileName) || File.Exists(existing.CoverImagePath);
                            }

                            if (coverStillOk)
                            {
                                results[idx] = existing;
                                Interlocked.Increment(ref processedCount);
                                return md5;
                            }
                        }

                        Interlocked.Increment(ref parsedOrUpdatedCount);
                        int curDone = Interlocked.Increment(ref processedCount);
                        if (progress != null)
                        {
                            long nowTicks = Stopwatch.GetTimestamp();
                            long prevTicks = Volatile.Read(ref lastReportTicks);
                            if (nowTicks - prevTicks >= reportIntervalTicks &&
                                Interlocked.CompareExchange(ref lastReportTicks, nowTicks, prevTicks) == prevTicks)
                            {
                                progress.Report((curDone, total, fi.Name));
                            }
                        }

                        try
                        {
                            using var tfile = TagLib.File.Create(file);
                            string albumName = string.IsNullOrWhiteSpace(tfile.Tag.Album) ? "Unknown Album" : tfile.Tag.Album.Trim();
                            string trackArtist = ArtistHelper.GetArtistsFromTag(tfile.Tag);
                            string albumArtist = ArtistHelper.GetAlbumArtistsFromFile(tfile);

                            string artistNameForCover = !string.IsNullOrWhiteSpace(albumArtist)
                                ? albumArtist
                                : trackArtist;

                            string safeKey = $"{artistNameForCover.Trim()}_{albumName}";
                            byte[] hashBytes = md5.ComputeHash(Encoding.UTF8.GetBytes(safeKey));
                            string hashFileName = Convert.ToHexString(hashBytes).ToLowerInvariant();
                            string jpgName = $"{hashFileName}.jpg";
                            string coverPath = Path.Combine(cacheFolder, jpgName);
                            bool hasCover = knownCoverFiles.ContainsKey(jpgName);

                            if (!hasCover)
                            {
                                byte[]? rawArt = tfile.Tag.Pictures.Length > 0 ? tfile.Tag.Pictures[0].Data?.Data : null;
#if ANDROID
                                if ((rawArt == null || rawArt.Length == 0) && OperatingSystem.IsAndroidVersionAtLeast(21))
                                {
                                    try
                                    {
                                        using var mmr = new Android.Media.MediaMetadataRetriever();
                                        mmr.SetDataSource(file);
                                        rawArt = mmr.GetEmbeddedPicture();
                                    }
                                    catch { }
                                }
#endif
                                if (rawArt != null && rawArt.Length > 0)
                                {
                                    var covLock = coverWriteLocks.GetOrAdd(jpgName, static _ => new object());
                                    lock (covLock)
                                    {
                                        if (!knownCoverFiles.ContainsKey(jpgName))
                                        {
                                            try
                                            {
                                                byte[] dispBytes = ImageHelper.EnsureDisplayableBytes(rawArt);
                                                if (dispBytes != null && dispBytes.Length > 0)
                                                {
                                                    File.WriteAllBytes(coverPath, dispBytes);
                                                    knownCoverFiles.TryAdd(jpgName, 0);
                                                    hasCover = true;
                                                }
                                            }
                                            catch { }
                                        }
                                        else
                                        {
                                            hasCover = true;
                                        }
                                    }
                                }
                            }

                            string? resolvedCoverPath = hasCover ? coverPath : null;
                            if (resolvedCoverPath == null)
                            {
                                string dir = fi.DirectoryName ?? string.Empty;
                                resolvedCoverPath = folderExternalCoverCache.GetOrAdd(dir, _ => ImageHelper.FindCoverInDirectory(file));
                            }

                            int playCount = existing?.PlayCount ?? 0;
                            DateTime? lastPlayed = existing?.LastPlayed;
                            DateTime dateAdded = existing?.DateAdded ?? DateTime.Now;
                            string? cachedFormat = existing?.AudioFormat;
                            int cachedBits = existing?.BitsPerSample ?? 0;
                            int cachedBitrate = existing?.Bitrate ?? 0;
                            double? cachedBaseDb = existing?.BaseDecibels;
                            double cachedBpm = existing?.Bpm ?? 0;
                            string cachedCamelotKey = existing?.CamelotKey ?? string.Empty;
                            string? cachedReleaseType = existing?.RawReleaseType;

                            var (tagBpm, tagCamelot) = HarmonicAnalysisHelper.ExtractHarmonicMetadataFromTag(tfile);
                            double finalBpm = tagBpm > 0 ? tagBpm : cachedBpm;
                            string finalCamelot = !string.IsNullOrEmpty(tagCamelot) ? tagCamelot : cachedCamelotKey;
                            bool hasUnembedded = (finalBpm > 0 && tagBpm <= 0) || (!string.IsNullOrEmpty(finalCamelot) && string.IsNullOrEmpty(tagCamelot));

                            string tagReleaseType = ReleaseTypeHelper.GetReleaseTypeFromTag(tfile);
                            string? hintedReleaseType = null;
                            if (string.IsNullOrEmpty(tagReleaseType) && string.IsNullOrEmpty(cachedReleaseType))
                            {
                                string detectedHint = ReleaseTypeHelper.DetectReleaseType(albumName, 0, null);
                                if (detectedHint == ReleaseTypeHelper.TypeEp || detectedHint == ReleaseTypeHelper.TypeSingle)
                                {
                                    hintedReleaseType = detectedHint;
                                }
                            }
                            string finalReleaseType = !string.IsNullOrEmpty(tagReleaseType)
                                ? tagReleaseType
                                : (!string.IsNullOrEmpty(cachedReleaseType)
                                    ? cachedReleaseType
                                    : (hintedReleaseType ?? string.Empty));

                            string ext = string.IsNullOrEmpty(cachedFormat)
                                ? extDot.TrimStart('.').ToUpperInvariant()
                                : cachedFormat;

                            int bitrate = cachedBitrate > 0 ? cachedBitrate : tfile.Properties.AudioBitrate;
                            if (bitrate <= 0 && tfile.Properties.Duration.TotalSeconds > 0)
                            {
                                bitrate = (int)Math.Round((fileLen * 8.0) / (tfile.Properties.Duration.TotalSeconds * 1000.0));
                            }

                            int bits = cachedBits > 0 ? cachedBits : (tfile.Properties.BitsPerSample > 0 ? tfile.Properties.BitsPerSample : 16);

                            double? baseDb = cachedBaseDb;
                            if (!baseDb.HasValue)
                            {
                                if (!double.IsNaN(tfile.Tag.ReplayGainTrackGain))
                                    baseDb = tfile.Tag.ReplayGainTrackGain;
                                else if (!double.IsNaN(tfile.Tag.ReplayGainAlbumGain))
                                    baseDb = tfile.Tag.ReplayGainAlbumGain;
                                else if (!double.IsNaN(tfile.Tag.ReplayGainTrackPeak) && tfile.Tag.ReplayGainTrackPeak > 0)
                                    baseDb = 20.0 * Math.Log10(tfile.Tag.ReplayGainTrackPeak);
                                else
                                    baseDb = 0.0;
                            }

                            results[idx] = new Track
                            {
                                Id = stableTrackId,
                                FilePath = file,
                                Title = string.IsNullOrWhiteSpace(tfile.Tag.Title) ? Path.GetFileNameWithoutExtension(file) : tfile.Tag.Title,
                                Artist = trackArtist,
                                AlbumArtist = albumArtist,
                                Album = albumName,
                                Genre = string.IsNullOrWhiteSpace(tfile.Tag.FirstGenre) ? "Unknown Genre" : tfile.Tag.FirstGenre,
                                Duration = tfile.Properties.Duration,
                                TrackNumber = (int)tfile.Tag.Track,
                                Disc = DiscMetadataHelper.GetDiscFromTag(tfile),
                                Year = (int)tfile.Tag.Year,
                                DateAdded = dateAdded,
                                CoverImagePath = resolvedCoverPath,
                                PlayCount = playCount,
                                LastPlayed = lastPlayed,
                                AudioFormat = ext,
                                BitsPerSample = bits,
                                Bitrate = bitrate,
                                BaseDecibels = baseDb,
                                FileSize = fileLen,
                                LastWriteTimeUtcTicks = lastWriteTicks,
                                Bpm = finalBpm,
                                CamelotKey = finalCamelot,
                                ReleaseType = finalReleaseType,
                                HasUnembeddedMetadata = hasUnembedded
                            };
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[LibraryService] Metadata parse failed for '{fi.Name}': {ex.Message}");
                            results[idx] = new Track
                            {
                                Id = stableTrackId,
                                FilePath = file,
                                Title = Path.GetFileNameWithoutExtension(file),
                                Artist = "Unknown Artist",
                                AlbumArtist = string.Empty,
                                Album = "Unknown Album",
                                Genre = "Unknown Genre",
                                ReleaseType = ReleaseTypeHelper.TypeAlbum,
                                Duration = TimeSpan.Zero,
                                DateAdded = existing?.DateAdded ?? DateTime.Now,
                                CoverImagePath = null,
                                PlayCount = existing?.PlayCount ?? 0,
                                LastPlayed = existing?.LastPlayed,
                                FileSize = fileLen,
                                LastWriteTimeUtcTicks = lastWriteTicks
                            };
                        }

                        return md5;
                    },
                    md5 => md5.Dispose());
            });

            bool countChanged = results.Length != existingTracks.Count;
            bool hasChanges = parsedOrUpdatedCount > 0 || countChanged;

            if (hasChanges)
            {
                if (parsedOrUpdatedCount > 0)
                {
                    progress?.Report((total, total, "Guardando biblioteca..."));
                }
                await _dbService.InsertTracksAsync(results);
            }

            return (results.Length, hasChanges);
        }

        private static List<(FileInfo info, string ext)> CollectAudioFiles(string? folderPath)
        {
            var result = new List<(FileInfo info, string ext)>(512);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void EnumerateDirectorySafe(string dir)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    var enumOpts = new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true,
                        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
                    };

                    foreach (var fi in dirInfo.EnumerateFiles("*", enumOpts))
                    {
                        string ext = fi.Extension;
                        if (!string.IsNullOrEmpty(ext) && SupportedAudioExtensions.Contains(ext) && seen.Add(fi.FullName))
                        {
                            result.Add((fi, ext));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[LibraryService] Error enumerating files: " + ex.Message);
                }
            }

            if (!string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath))
            {
                EnumerateDirectorySafe(folderPath);
                return result;
            }

#if ANDROID
            // Query MediaStore Audio when no custom folder is selected
            try
            {
                var context = Android.App.Application.Context;
                var uri = MediaStore.Audio.Media.ExternalContentUri;
                string[] projection = { MediaStore.Audio.Media.InterfaceConsts.Data };
                string selection = $"{MediaStore.Audio.Media.InterfaceConsts.IsMusic} != 0";
                if (uri != null && context.ContentResolver != null)
                {
                    using var cursor = context.ContentResolver.Query(uri, projection, selection, null, null);
                    if (cursor != null && cursor.MoveToFirst())
                    {
                        int dataCol = cursor.GetColumnIndex(MediaStore.Audio.Media.InterfaceConsts.Data);
                        if (dataCol >= 0)
                        {
                            do
                            {
                                string? path = cursor.GetString(dataCol);
                                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                                {
                                    string ext = Path.GetExtension(path);
                                    if (SupportedAudioExtensions.Contains(ext) && seen.Add(path))
                                    {
                                        result.Add((new FileInfo(path), ext));
                                    }
                                }
                            } while (cursor.MoveToNext());
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LibraryService] MediaStore query warning: " + ex.Message);
            }

            if (result.Count == 0)
            {
                EnumerateDirectorySafe("/storage/emulated/0/Music");
                EnumerateDirectorySafe("/storage/emulated/0/Download");
            }
#else
            EnumerateDirectorySafe(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
#endif

            return result;
        }
    }
}
