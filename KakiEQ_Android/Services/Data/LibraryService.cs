using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KakiEQ_Android.Helpers;
using KakiEQ_Android.Models;

#if ANDROID
using Android.Content;
using Android.Provider;
#endif

namespace KakiEQ_Android.Services.Data
{
    public class LibraryService
    {
        private readonly DatabaseService _dbService;

        public LibraryService(DatabaseService dbService)
        {
            _dbService = dbService;
        }

        public async Task<int> ScanFolderAsync(string? folderPath = null, IProgress<(int current, int total, string file)>? progress = null)
        {
            var files = new List<string>();
            var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".wma", ".opus"
            };

            // 1. If explicit folder specified and exists, enumerate files
            if (!string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath))
            {
                try
                {
                    await Task.Run(() =>
                    {
                        foreach (var file in Directory.EnumerateFiles(folderPath, "*.*", SearchOption.AllDirectories))
                        {
                            if (exts.Contains(Path.GetExtension(file)))
                            {
                                files.Add(file);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("[LibraryService] Folder scan warning: " + ex.Message);
                }
            }

#if ANDROID
            // 2. On Android, if no files found or empty folder, query MediaStore Audio
            if (files.Count == 0)
            {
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
                            do
                            {
                                string? path = cursor.GetString(dataCol);
                                if (!string.IsNullOrEmpty(path) && File.Exists(path) && exts.Contains(Path.GetExtension(path)))
                                {
                                    files.Add(path);
                                }
                            } while (cursor.MoveToNext());
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("[LibraryService] MediaStore query warning: " + ex.Message);
                }
            }
#endif

            // 3. Fallback: Check standard music folders
            if (files.Count == 0)
            {
                try
                {
                    string myMusic = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
                    if (Directory.Exists(myMusic))
                    {
                        foreach (var file in Directory.EnumerateFiles(myMusic, "*.*", SearchOption.AllDirectories))
                        {
                            if (exts.Contains(Path.GetExtension(file)))
                            {
                                files.Add(file);
                            }
                        }
                    }
                }
                catch { }
            }

            var tracks = new List<Track>();
            string baseFolder = FileSystem.AppDataDirectory;
            if (string.IsNullOrEmpty(baseFolder))
            {
                baseFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KakiEQ");
            }
            var cacheFolder = Path.Combine(baseFolder, "Covers");
            Directory.CreateDirectory(cacheFolder);

            int trackIdCounter = 1;
            int total = files.Count;

            var existingTracks = await _dbService.GetAllTracksAsync();
            var existingMap = existingTracks.Where(t => !string.IsNullOrEmpty(t.FilePath))
                                           .ToDictionary(t => t.FilePath, t => t, StringComparer.OrdinalIgnoreCase);

            await Task.Run(() =>
            {
                using var md5 = System.Security.Cryptography.MD5.Create();

                for (int i = 0; i < files.Count; i++)
                {
                    var file = files[i];
                    progress?.Report((i + 1, total, Path.GetFileName(file)));

                    try
                    {
                        using var tfile = TagLib.File.Create(file);
                        string albumName = string.IsNullOrWhiteSpace(tfile.Tag.Album) ? "Unknown Album" : tfile.Tag.Album;
                        string trackArtist = ArtistHelper.GetArtistsFromTag(tfile.Tag);
                        string artistNameForCover = string.IsNullOrWhiteSpace(tfile.Tag.FirstAlbumArtist)
                            ? trackArtist
                            : tfile.Tag.FirstAlbumArtist;

                        string safeKey = $"{artistNameForCover.Trim().ToLowerInvariant()}_{albumName.Trim().ToLowerInvariant()}";
                        byte[] hashBytes = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(safeKey));
                        string hashFileName = Convert.ToHexString(hashBytes).ToLowerInvariant();
                        string? coverPath = Path.Combine(cacheFolder, $"{hashFileName}.jpg");

                        if (!File.Exists(coverPath) && tfile.Tag.Pictures.Length > 0)
                        {
                            try
                            {
                                var pic = tfile.Tag.Pictures[0];
                                File.WriteAllBytes(coverPath, pic.Data.Data);
                            }
                            catch { }
                        }

#if ANDROID
                        if (!File.Exists(coverPath) && OperatingSystem.IsAndroidVersionAtLeast(21))
                        {
                            try
                            {
                                using var mmr = new Android.Media.MediaMetadataRetriever();
                                mmr.SetDataSource(file);
                                byte[]? art = mmr.GetEmbeddedPicture();
                                if (art != null && art.Length > 0)
                                {
                                    File.WriteAllBytes(coverPath, art);
                                }
                            }
                            catch { }
                        }
#endif

                        if (!File.Exists(coverPath)) coverPath = null;

                        int playCount = 0;
                        DateTime? lastPlayed = null;
                        DateTime dateAdded = DateTime.Now;
                        string? cachedFormat = null;
                        int cachedBits = 0;
                        int cachedBitrate = 0;
                        double? cachedBaseDb = null;

                        if (existingMap.TryGetValue(file, out var oldTrack))
                        {
                            playCount = oldTrack.PlayCount;
                            lastPlayed = oldTrack.LastPlayed;
                            dateAdded = oldTrack.DateAdded;
                            cachedFormat = oldTrack.AudioFormat;
                            cachedBits = oldTrack.BitsPerSample;
                            cachedBitrate = oldTrack.Bitrate;
                            cachedBaseDb = oldTrack.BaseDecibels;
                        }

                        string ext = string.IsNullOrEmpty(cachedFormat)
                            ? Path.GetExtension(file).TrimStart('.').ToUpperInvariant()
                            : cachedFormat;

                        int bitrate = cachedBitrate > 0 ? cachedBitrate : tfile.Properties.AudioBitrate;
                        if (bitrate <= 0 && tfile.Properties.Duration.TotalSeconds > 0)
                        {
                            try
                            {
                                long fileLen = new FileInfo(file).Length;
                                bitrate = (int)Math.Round((fileLen * 8.0) / (tfile.Properties.Duration.TotalSeconds * 1000.0));
                            }
                            catch { }
                        }

                        int bits = cachedBits > 0 ? cachedBits : (tfile.Properties.BitsPerSample > 0 ? tfile.Properties.BitsPerSample : 16);

                        double? baseDb = cachedBaseDb;
                        if (!baseDb.HasValue)
                        {
                            if (!double.IsNaN(tfile.Tag.ReplayGainTrackGain))
                            {
                                baseDb = tfile.Tag.ReplayGainTrackGain;
                            }
                            else if (!double.IsNaN(tfile.Tag.ReplayGainAlbumGain))
                            {
                                baseDb = tfile.Tag.ReplayGainAlbumGain;
                            }
                            else if (!double.IsNaN(tfile.Tag.ReplayGainTrackPeak) && tfile.Tag.ReplayGainTrackPeak > 0)
                            {
                                baseDb = 20.0 * Math.Log10(tfile.Tag.ReplayGainTrackPeak);
                            }
                            else
                            {
                                baseDb = 0.0;
                            }
                        }

                        var track = new Track
                        {
                            Id = trackIdCounter++,
                            FilePath = file,
                            Title = string.IsNullOrWhiteSpace(tfile.Tag.Title) ? Path.GetFileNameWithoutExtension(file) : tfile.Tag.Title,
                            Artist = trackArtist,
                            Album = albumName,
                            Genre = string.IsNullOrWhiteSpace(tfile.Tag.FirstGenre) ? "Unknown Genre" : tfile.Tag.FirstGenre,
                            Duration = tfile.Properties.Duration,
                            TrackNumber = (int)tfile.Tag.Track,
                            Year = (int)tfile.Tag.Year,
                            DateAdded = dateAdded,
                            CoverImagePath = coverPath,
                            PlayCount = playCount,
                            LastPlayed = lastPlayed,
                            AudioFormat = ext,
                            BitsPerSample = bits,
                            Bitrate = bitrate,
                            BaseDecibels = baseDb
                        };
                        tracks.Add(track);
                    }
                    catch
                    {
                        try
                        {
                            int playCount = 0;
                            DateTime? lastPlayed = null;
                            if (existingMap.TryGetValue(file, out var oldTrack))
                            {
                                playCount = oldTrack.PlayCount;
                                lastPlayed = oldTrack.LastPlayed;
                            }

                            string fbTitle = Path.GetFileNameWithoutExtension(file);
                            string fbArtist = "Unknown Artist";
                            string fbAlbum = "Unknown Album";
                            string fbGenre = "Unknown Genre";
                            TimeSpan fbDur = TimeSpan.Zero;
                            string? fbCover = null;

#if ANDROID
                            if (OperatingSystem.IsAndroidVersionAtLeast(21))
                            {
                                try
                                {
                                    using var mmr = new Android.Media.MediaMetadataRetriever();
                                    mmr.SetDataSource(file);
                                    string? mt = mmr.ExtractMetadata(Android.Media.MetadataKey.Title);
                                    string? ma = mmr.ExtractMetadata(Android.Media.MetadataKey.Artist);
                                    string? mal = mmr.ExtractMetadata(Android.Media.MetadataKey.Album);
                                    string? mg = mmr.ExtractMetadata(Android.Media.MetadataKey.Genre);
                                    string? md = mmr.ExtractMetadata(Android.Media.MetadataKey.Duration);

                                    if (!string.IsNullOrWhiteSpace(mt)) fbTitle = mt;
                                    if (!string.IsNullOrWhiteSpace(ma)) fbArtist = ma;
                                    if (!string.IsNullOrWhiteSpace(mal)) fbAlbum = mal;
                                    if (!string.IsNullOrWhiteSpace(mg)) fbGenre = mg;
                                    if (long.TryParse(md, out long durMs)) fbDur = TimeSpan.FromMilliseconds(durMs);

                                    byte[]? art = mmr.GetEmbeddedPicture();
                                    if (art != null && art.Length > 0)
                                    {
                                        string safeKey = $"{fbArtist.Trim().ToLowerInvariant()}_{fbAlbum.Trim().ToLowerInvariant()}";
                                        byte[] hashBytes = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(safeKey));
                                        string hashFileName = Convert.ToHexString(hashBytes).ToLowerInvariant();
                                        string cPath = Path.Combine(cacheFolder, $"{hashFileName}.jpg");
                                        File.WriteAllBytes(cPath, art);
                                        if (File.Exists(cPath)) fbCover = cPath;
                                    }
                                }
                                catch { }
                            }
#endif

                            tracks.Add(new Track
                            {
                                Id = trackIdCounter++,
                                FilePath = file,
                                Title = fbTitle,
                                Artist = fbArtist,
                                Album = fbAlbum,
                                Genre = fbGenre,
                                Duration = fbDur,
                                DateAdded = DateTime.Now,
                                CoverImagePath = fbCover,
                                PlayCount = playCount,
                                LastPlayed = lastPlayed
                            });
                        }
                        catch { }
                    }
                }
            });

            await _dbService.ClearLibraryAsync();
            await _dbService.InsertTracksAsync(tracks);
            return tracks.Count;
        }
    }
}
