#if ANDROID
using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Graphics;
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

        private MediaSession? _mediaSession;

        public override void OnCreate()
        {
            base.OnCreate();
            try
            {
                CreateNotificationChannel();
                _mediaSession = new MediaSession(this, "KakiEQ_MediaSession");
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
                    var channel = new NotificationChannel(ChannelId, "Reproducción Kaki EQ", NotificationImportance.Low);
                    channel.Description = "Controles de reproducción de audio de Kaki EQ";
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

                if (track == null || !isPlaying)
                {
                    // Do not hold foreground if nothing is actively playing
                    StopForeground(StopForegroundFlags.Remove);
                    return;
                }

                string title = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : "Kaki EQ";
                string artist = !string.IsNullOrWhiteSpace(track.Artist) ? track.Artist : "Reproductor de música";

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

                Notification.Builder builder;
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    builder = new Notification.Builder(this, ChannelId);
                }
                else
                {
#pragma warning disable CA1416
                    builder = new Notification.Builder(this);
#pragma warning restore CA1416
                }

                builder
                    .SetContentTitle(title)
                    .SetContentText(artist)
                    .SetSubText("Kaki EQ")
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

                if (!string.IsNullOrEmpty(track.CoverImagePath) && File.Exists(track.CoverImagePath))
                {
                    try
                    {
                        var bitmap = BitmapFactory.DecodeFile(track.CoverImagePath);
                        if (bitmap != null)
                        {
                            builder.SetLargeIcon(bitmap);
                        }
                    }
                    catch { }
                }

                var notification = builder.Build();
                if (notification != null)
                {
                    if (OperatingSystem.IsAndroidVersionAtLeast(29))
                    {
                        StartForeground(NotificationId, notification, global::Android.Content.PM.ForegroundService.TypeMediaPlayback);
                    }
                    else
                    {
                        StartForeground(NotificationId, notification);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KakiAudioService] UpdateNotification error: {ex.Message}");
            }
        }

        public override IBinder? OnBind(Intent? intent) => null;

        public override void OnDestroy()
        {
            try
            {
                _mediaSession?.Release();
            }
            catch { }
            base.OnDestroy();
        }
    }
}
#endif
