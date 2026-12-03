#if ANDROID
using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using KakiEQ_Android.Models;
using KakiEQ_Android.ViewModels;

namespace KakiEQ_Android.Platforms.Android
{
    [Service(Exported = false, ForegroundServiceType = global::Android.Content.PM.ForegroundService.TypeMediaPlayback)]
    public class KakiAudioService : Service
    {
        public const string ChannelId = "kakieq_media_channel";
        public const int NotificationId = 1001;

        public const string ActionPlay = "com.codexyolpaki.kakieq.PLAY";
        public const string ActionPause = "com.codexyolpaki.kakieq.PAUSE";
        public const string ActionNext = "com.codexyolpaki.kakieq.NEXT";
        public const string ActionPrevious = "com.codexyolpaki.kakieq.PREVIOUS";
        public const string ActionStop = "com.codexyolpaki.kakieq.STOP";

        public static KakiAudioService? Instance { get; private set; }

        private MediaSession? _mediaSession;

        public override void OnCreate()
        {
            base.OnCreate();
            Instance = this;
            try
            {
                CreateNotificationChannel();
                _mediaSession = new MediaSession(this, "KakiEQ_MediaSession");
                _mediaSession.SetCallback(new KakiMediaSessionCallback(this));
                _mediaSession.Active = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KakiAudioService] OnCreate error: {ex.Message}");
            }
        }

        private void CreateNotificationChannel()
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                try
                {
                    var channel = new NotificationChannel(ChannelId, "Reproducción Kaki EQ", NotificationImportance.Low)
                    {
                        Description = "Controles de reproducción y pantalla de bloqueo de Kaki EQ"
                    };
                    channel.SetShowBadge(false);
                    var manager = (NotificationManager?)GetSystemService(NotificationService);
                    manager?.CreateNotificationChannel(channel);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[KakiAudioService] CreateNotificationChannel error: {ex.Message}");
                }
            }
        }

        public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
        {
            try
            {
                string? action = intent?.Action;
                var vm = MainViewModel.Instance;

                if (action == ActionPlay || action == ActionPause)
                {
                    vm?.PlayPauseCommand.Execute(null);
                }
                else if (action == ActionNext)
                {
                    vm?.NextCommand.Execute(null);
                }
                else if (action == ActionPrevious)
                {
                    vm?.PreviousCommand.Execute(null);
                }
                else if (action == ActionStop)
                {
                    _ = vm?.StopAsync();
                    StopForeground(StopForegroundFlags.Remove);
                    StopSelf();
                    return StartCommandResult.NotSticky;
                }

                UpdateNotification();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KakiAudioService] OnStartCommand error: {ex.Message}");
            }
            return StartCommandResult.Sticky;
        }

        public void UpdateNotification()
        {
            try
            {
                var vm = MainViewModel.Instance;
                var track = vm?.CurrentTrack;
                bool isPlaying = vm?.IsPlaying ?? false;

                if (track == null)
                {
                    StopForeground(StopForegroundFlags.Remove);
                    return;
                }

                string title = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : "Kaki EQ";
                string artist = !string.IsNullOrWhiteSpace(track.Artist) ? track.Artist : "Reproductor de música";
                Bitmap? coverBitmap = null;

                if (!string.IsNullOrEmpty(track.CoverImagePath) && File.Exists(track.CoverImagePath))
                {
                    try
                    {
                        var opts = new BitmapFactory.Options { InSampleSize = 2 };
                        coverBitmap = BitmapFactory.DecodeFile(track.CoverImagePath, opts) ?? BitmapFactory.DecodeFile(track.CoverImagePath);
                    }
                    catch { }
                }

                UpdateMediaSession(track, isPlaying, vm, coverBitmap);

                var openIntent = new Intent(this, typeof(MainActivity));
                openIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
                var pendingOpen = PendingIntent.GetActivity(this, 0, openIntent,
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                var prevIntent = new Intent(this, typeof(KakiAudioService)).SetAction(ActionPrevious);
                var pendingPrev = PendingIntent.GetService(this, 1, prevIntent,
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                var playPauseIntent = new Intent(this, typeof(KakiAudioService)).SetAction(isPlaying ? ActionPause : ActionPlay);
                var pendingPlayPause = PendingIntent.GetService(this, 2, playPauseIntent,
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                var nextIntent = new Intent(this, typeof(KakiAudioService)).SetAction(ActionNext);
                var pendingNext = PendingIntent.GetService(this, 3, nextIntent,
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                Notification.Builder builder = OperatingSystem.IsAndroidVersionAtLeast(26)
                    ? new Notification.Builder(this, ChannelId)
                    : new Notification.Builder(this);

                builder
                    .SetContentTitle(title)
                    .SetContentText(artist)
                    .SetSubText(string.IsNullOrWhiteSpace(track.Album) ? "Kaki EQ" : track.Album)
                    .SetSmallIcon(global::Android.Resource.Drawable.IcMediaPlay)
                    .SetContentIntent(pendingOpen)
                    .SetVisibility(NotificationVisibility.Public)
                    .SetOngoing(isPlaying);

                var prevIcon = global::Android.Graphics.Drawables.Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcMediaPrevious);
                var playPauseIcon = global::Android.Graphics.Drawables.Icon.CreateWithResource(this, isPlaying ? global::Android.Resource.Drawable.IcMediaPause : global::Android.Resource.Drawable.IcMediaPlay);
                var nextIcon = global::Android.Graphics.Drawables.Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcMediaNext);

                var prevAction = new Notification.Action.Builder(prevIcon, new Java.Lang.String("Anterior"), pendingPrev).Build();
                var playPauseAction = new Notification.Action.Builder(playPauseIcon, new Java.Lang.String(isPlaying ? "Pausa" : "Reproducir"), pendingPlayPause).Build();
                var nextAction = new Notification.Action.Builder(nextIcon, new Java.Lang.String("Siguiente"), pendingNext).Build();

                if (prevAction != null) builder.AddAction(prevAction);
                if (playPauseAction != null) builder.AddAction(playPauseAction);
                if (nextAction != null) builder.AddAction(nextAction);

                if (_mediaSession != null)
                {
                    var mediaStyle = new Notification.MediaStyle();
                    if (_mediaSession.SessionToken != null)
                    {
                        mediaStyle.SetMediaSession(_mediaSession.SessionToken);
                    }
                    mediaStyle.SetShowActionsInCompactView(0, 1, 2);
                    builder.SetStyle(mediaStyle);
                }

                if (coverBitmap != null)
                {
                    builder.SetLargeIcon(coverBitmap);
                }

                var notification = builder.Build();
                if (notification != null)
                {
                    if (isPlaying)
                    {
                        if (OperatingSystem.IsAndroidVersionAtLeast(29))
                            StartForeground(NotificationId, notification, global::Android.Content.PM.ForegroundService.TypeMediaPlayback);
                        else
                            StartForeground(NotificationId, notification);
                    }
                    else
                    {
                        StopForeground(StopForegroundFlags.Detach);
                        var mgr = (NotificationManager?)GetSystemService(NotificationService);
                        mgr?.Notify(NotificationId, notification);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KakiAudioService] UpdateNotification error: {ex.Message}");
            }
        }

        private void UpdateMediaSession(Track track, bool isPlaying, MainViewModel? vm, Bitmap? coverBitmap)
        {
            if (_mediaSession == null) return;
            try
            {
                long durationMs = (long)Math.Max(0, track.Duration.TotalMilliseconds);
                long posMs = vm != null ? (long)Math.Max(0, vm.CurrentPositionSeconds * 1000.0) : 0L;

                var metaBuilder = new MediaMetadata.Builder()!
                    .PutString(MediaMetadata.MetadataKeyTitle, track.Title ?? "Kaki EQ")!
                    .PutString(MediaMetadata.MetadataKeyArtist, track.Artist ?? "Desconocido")!
                    .PutString(MediaMetadata.MetadataKeyAlbum, track.Album ?? string.Empty)!
                    .PutLong(MediaMetadata.MetadataKeyDuration, durationMs)!;

                if (coverBitmap != null)
                {
                    metaBuilder.PutBitmap(MediaMetadata.MetadataKeyAlbumArt, coverBitmap);
                    metaBuilder.PutBitmap(MediaMetadata.MetadataKeyArt, coverBitmap);
                }

                _mediaSession.SetMetadata(metaBuilder.Build());

                long actions = PlaybackState.ActionPlay |
                               PlaybackState.ActionPause |
                               PlaybackState.ActionPlayPause |
                               PlaybackState.ActionSkipToNext |
                               PlaybackState.ActionSkipToPrevious |
                               PlaybackState.ActionSeekTo |
                               PlaybackState.ActionStop;

                var stateBuilder = new PlaybackState.Builder()!
                    .SetActions(actions)!
                    .SetState(isPlaying ? PlaybackStateCode.Playing : PlaybackStateCode.Paused, posMs, isPlaying ? 1.0f : 0.0f)!;

                _mediaSession.SetPlaybackState(stateBuilder.Build());
            }
            catch { }
        }

        private sealed class KakiMediaSessionCallback : MediaSession.Callback
        {
            private readonly KakiAudioService _service;
            public KakiMediaSessionCallback(KakiAudioService service) => _service = service;

            public override void OnPlay()
            {
                MainViewModel.Instance?.PlayPauseCommand.Execute(null);
                _service.UpdateNotification();
            }

            public override void OnPause()
            {
                MainViewModel.Instance?.PlayPauseCommand.Execute(null);
                _service.UpdateNotification();
            }

            public override void OnSkipToNext()
            {
                MainViewModel.Instance?.NextCommand.Execute(null);
                _service.UpdateNotification();
            }

            public override void OnSkipToPrevious()
            {
                MainViewModel.Instance?.PreviousCommand.Execute(null);
                _service.UpdateNotification();
            }

            public override void OnSeekTo(long pos)
            {
                MainViewModel.Instance?.SeekToSeconds(pos / 1000.0);
                _service.UpdateNotification();
            }

            public override void OnStop()
            {
                _ = MainViewModel.Instance?.StopAsync();
                _service.StopForeground(StopForegroundFlags.Remove);
                _service.StopSelf();
            }
        }

        public override IBinder? OnBind(Intent? intent) => null;

        public override void OnDestroy()
        {
            Instance = null;
            try { _mediaSession?.Release(); } catch { }
            base.OnDestroy();
        }
    }
}
#endif
