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
            CreateNotificationChannel();
            _mediaSession = new MediaSession(this, "KakiEQ_MediaSession");
            _mediaSession.Active = true;
        }

        private void CreateNotificationChannel()
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                var channel = new NotificationChannel(ChannelId, "Reproducción Kaki EQ", NotificationImportance.Low);
                channel.Description = "Controles de reproducción de audio de Kaki EQ";
                channel.SetShowBadge(false);
                var manager = (NotificationManager?)GetSystemService(NotificationService);
                manager?.CreateNotificationChannel(channel);
            }
        }

        public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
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
            return StartCommandResult.Sticky;
        }

        public void UpdateNotification()
        {
            var vm = MainViewModel.Instance;
            var track = vm?.CurrentTrack;
            bool isPlaying = vm?.IsPlaying ?? false;

            string title = track != null && !string.IsNullOrWhiteSpace(track.Title) ? track.Title : "Kaki EQ";
            string artist = track != null && !string.IsNullOrWhiteSpace(track.Artist) ? track.Artist : "Reproductor de música";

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

            if (track != null && !string.IsNullOrEmpty(track.CoverImagePath) && File.Exists(track.CoverImagePath))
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
                StartForeground(NotificationId, notification);
            }
        }

        public override IBinder? OnBind(Intent? intent) => null;

        public override void OnDestroy()
        {
            _mediaSession?.Release();
            base.OnDestroy();
        }
    }
}
#endif
