#if ANDROID
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using KakiEQ_Android.Platforms.Android;
using KakiEQ_Android.ViewModels;

namespace KakiEQ_Android
{
    [Activity(
        Theme = "@style/Maui.SplashTheme", 
        MainLauncher = true, 
        Icon = "@mipmap/appicon",
        RoundIcon = "@mipmap/appicon_round",
        LaunchMode = LaunchMode.SingleTop,
        ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    [IntentFilter(new[] { Intent.ActionView },
        Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
        DataMimeTypes = new[] { "audio/*", "application/ogg" })]
    public class MainActivity : MauiAppCompatActivity
    {
        private const int PermissionRequestCode = 101;

        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            RequestStoragePermissions();
            HandleIntent(Intent);
        }

        protected override void OnNewIntent(Intent? intent)
        {
            base.OnNewIntent(intent);
            HandleIntent(intent);
        }

        private void RequestStoragePermissions()
        {
            var permissions = new System.Collections.Generic.List<string>();

            if (OperatingSystem.IsAndroidVersionAtLeast(33)) // API 33+
            {
                if (ContextCompat.CheckSelfPermission(this, Manifest.Permission.ReadMediaAudio) != Permission.Granted)
                {
                    permissions.Add(Manifest.Permission.ReadMediaAudio);
                }
                if (ContextCompat.CheckSelfPermission(this, Manifest.Permission.ReadMediaImages) != Permission.Granted)
                {
                    permissions.Add(Manifest.Permission.ReadMediaImages);
                }
                if (ContextCompat.CheckSelfPermission(this, Manifest.Permission.PostNotifications) != Permission.Granted)
                {
                    permissions.Add(Manifest.Permission.PostNotifications);
                }
            }
            else // Android 10, 11, 12
            {
                if (ContextCompat.CheckSelfPermission(this, Manifest.Permission.ReadExternalStorage) != Permission.Granted)
                {
                    permissions.Add(Manifest.Permission.ReadExternalStorage);
                }
            }

            if (permissions.Count > 0)
            {
                ActivityCompat.RequestPermissions(this, permissions.ToArray(), PermissionRequestCode);
            }
        }

        public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            if (requestCode == PermissionRequestCode)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var vm = MainViewModel.Instance;
                        if (vm != null)
                        {
                            var tracks = await vm.DbService.GetAllTracksAsync();
                            if (tracks.Count == 0)
                            {
                                var folder = vm.SettingsService.LoadSettings().MusicFolderPath;
                                await vm.ScanLibraryFolderAsync(string.IsNullOrWhiteSpace(folder) ? null : folder);
                            }
                        }
                    }
                    catch { }
                });
            }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            if (requestCode == Helpers.FolderPickerHelper.FolderPickerRequestCode)
            {
                if (resultCode == Result.Ok && data?.Data != null)
                {
                    var uri = data.Data;
                    try
                    {
                        var flags = data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
                        ContentResolver?.TakePersistableUriPermission(uri, flags);
                    }
                    catch { }

                    string? resolved = Helpers.FolderPickerHelper.GetPathFromTreeUri(this, uri);
                    Helpers.FolderPickerHelper.FolderPickerTcs?.TrySetResult(resolved);
                }
                else
                {
                    Helpers.FolderPickerHelper.FolderPickerTcs?.TrySetResult(null);
                }
            }
        }

        private void HandleIntent(Intent? intent)
        {
            if (intent?.Action == Intent.ActionView && intent.Data != null)
            {
                string? path = intent.Data.Path;
                if (!string.IsNullOrEmpty(path))
                {
                    // Open in MiniPlayer / Play immediately
                    _ = MainViewModel.Instance?.HandleExternalAudioFileAsync(path);
                }
            }
        }
    }
}
#endif
