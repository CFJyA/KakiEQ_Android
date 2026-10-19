using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

#if ANDROID
using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
#endif

namespace KakiEQ_Android.Helpers
{
    public static class FolderPickerHelper
    {
        public const int FolderPickerRequestCode = 1002;
        public static TaskCompletionSource<string?>? FolderPickerTcs { get; set; }

        public static async Task<string?> PickFolderAsync()
        {
#if ANDROID
            try
            {
                var activity = Platform.CurrentActivity;
                if (activity == null) return null;

                var intent = new Intent(Intent.ActionOpenDocumentTree);
                intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);

                FolderPickerTcs = new TaskCompletionSource<string?>();
                activity.StartActivityForResult(intent, FolderPickerRequestCode);
                return await FolderPickerTcs.Task;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FolderPickerHelper] Android Pick error: {ex.Message}");
                return null;
            }
#elif WINDOWS
            try
            {
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.MusicLibrary;
                picker.FileTypeFilter.Add("*");

                var window = App.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
                if (window != null)
                {
                    var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                }

                var folder = await picker.PickSingleFolderAsync();
                return folder?.Path;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FolderPickerHelper] Windows Pick error: {ex.Message}");
                return null;
            }
#else
            await Task.CompletedTask;
            return null;
#endif
        }

#if ANDROID
        public static string? GetPathFromTreeUri(Context context, Android.Net.Uri treeUri)
        {
            if (treeUri == null) return null;
            try
            {
                string? docId = DocumentsContract.GetTreeDocumentId(treeUri);
                if (string.IsNullOrEmpty(docId)) return null;

                if (docId.StartsWith("primary:", StringComparison.OrdinalIgnoreCase))
                {
                    string relative = docId.Substring("primary:".Length).TrimStart('/', '\\');
                    string extStorage = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
                    string fullPath = Path.Combine(extStorage, relative);
                    return fullPath;
                }
                else if (docId.Contains(':'))
                {
                    var parts = docId.Split(':');
                    string volume = parts[0];
                    string relative = parts.Length > 1 ? parts[1].TrimStart('/', '\\') : "";
                    string sdPath = Path.Combine("/storage", volume, relative);
                    if (Directory.Exists(sdPath)) return sdPath;
                    return Path.Combine("/storage", volume);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FolderPickerHelper] Path parse error: {ex.Message}");
            }
            return null;
        }
#endif
    }
}
