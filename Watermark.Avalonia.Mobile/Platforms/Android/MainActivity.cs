using Android.App;
using Android;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Window;
using AndroidX.Core.View;
using AndroidUri = global::Android.Net.Uri;
using Avalonia.Android;
using Avalonia.Threading;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Mobile;

[Activity(Name = "com.top.thankful.watermark.nativeui.MainActivity", Theme = "@style/Theme.Litograph", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Density)]
public sealed class MainActivity : AvaloniaMainActivity
{
    // Reading Application.Current before the first base.OnCreate can initialize a dispatcher
    // before Android's platform services exist. Only detach a lifetime that has been set up.
    private static bool frameworkInitialized;
    private readonly MobileActivityRequests<IReadOnlyList<global::Android.Net.Uri>> photos = new();
    private readonly MobileActivityRequests<global::Android.Net.Uri?> documents = new();
    private readonly MobileActivityRequests<AndroidUri?> trees = new();
    private readonly MobileActivityRequests<bool> permissions = new();
    private readonly MobileActivityRequests<bool> mediaDeletes = new();
    private readonly MobileNativeOperationScope pickerRequests = new();
    private readonly MediaReceiver mediaReceiver = new();
    private HighRefreshSurfaceCallback? surfaceRefreshCallback;
    private global::Android.Views.ISurfaceHolder? boundSurfaceHolder;
    private float targetRefreshRate;
    public static MainActivity? Instance { get; private set; }
    public static MainActivity Require() => Instance is { IsDestroyed: false } activity ? activity : throw new InvalidOperationException("Android 主界面尚未就绪。");

    protected override void OnCreate(Bundle? state)
    {
        if (frameworkInitialized) MobileApp.PrepareActivity();
        Instance = this;
        base.OnCreate(state); frameworkInitialized = true;
        // The Avalonia startup splash uses the same logo and background as the native one.
        // Skip the system zoom/fade so the two splashes read as a single, still startup screen.
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            SplashScreen?.SetOnExitAnimationListener(new ImmediateSplashExit());
        // Avalonia 11.3 treats Android 15 edge-to-edge as already configured and
        // returns before configuring the decor. Apply AndroidX's window setup so
        // system-bar drawing and the insets observed by Avalonia agree.
        if (OperatingSystem.IsAndroidVersionAtLeast(35)) AndroidX.Activity.EdgeToEdge.Enable(this);
        EnableHighRefreshRate();
        MobileApp.AttachActivity();
        using var media = new IntentFilter();
        media.AddAction(Intent.ActionMediaMounted);
        media.AddAction(Intent.ActionMediaUnmounted);
        media.AddAction(Intent.ActionMediaEject);
        media.AddAction(Intent.ActionMediaRemoved);
        media.AddDataScheme("file");
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) RegisterReceiver(mediaReceiver, media, ReceiverFlags.Exported);
        else
        {
#pragma warning disable CA1422
            RegisterReceiver(mediaReceiver, media);
#pragma warning restore CA1422
        }
    }
    public Task<IReadOnlyList<AndroidUri>> PickImagesAsync(CancellationToken token = default,
        WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker, bool allowMultiple = true)
        => LaunchAsync(photos, () => PhotoIntent(presentation, allowMultiple), token);

    public Task<IReadOnlyList<AndroidUri>> PickOpenDocumentsAsync(bool allowMultiple, CancellationToken ct)
        => LaunchAsync(photos, () =>
        {
            var intent = OpenDocumentIntent(allowMultiple);
            intent.SetType("*/*");
            intent.PutExtra(Intent.ExtraMimeTypes, new[]
            {
                "image/*", "application/octet-stream", "application/x-dcraw", "application/x-raw-image"
            });
            return intent;
        }, ct);

    public Task<AndroidUri?> PickDocumentTreeAsync(AndroidUri? initialUri, CancellationToken ct)
        => LaunchAsync(trees, () =>
        {
            var intent = new Intent(Intent.ActionOpenDocumentTree);
            intent.PutExtra("android.content.extra.SHOW_ADVANCED", true);
            if (initialUri is not null && OperatingSystem.IsAndroidVersionAtLeast(26))
                intent.PutExtra(DocumentsContract.ExtraInitialUri, initialUri);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission |
                ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);
            return intent;
        }, ct);

    public Task<bool> RequestMediaLibraryPermissionAsync(CancellationToken ct = default)
        => RunPickerAsync(token => permissions.RequestAsync(id =>
        {
            var required = RequiredMediaPermissions();
            var missing = required.Where(permission => CheckSelfPermission(permission) != Permission.Granted).ToArray();
            if (missing.Length == 0) { permissions.Complete(id, true); return; }
            RequestPermissions(missing, id);
        }, token), ct);

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    public Task<bool> RequestMediaDeleteAsync(IReadOnlyList<AndroidUri> uris, CancellationToken ct = default)
        => RunPickerAsync(token => mediaDeletes.RequestAsync(id =>
        {
            using var pendingIntent = MediaStore.CreateDeleteRequest(ContentResolver!, uris.ToArray());
            StartIntentSenderForResult(pendingIntent.IntentSender, id, null, 0, 0, 0);
        }, token), ct);

    private static string[] RequiredMediaPermissions()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            return [Manifest.Permission.ReadMediaImages, Manifest.Permission.ReadMediaVisualUserSelected];
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) return [Manifest.Permission.ReadMediaImages];
        return [Manifest.Permission.ReadExternalStorage];
    }

    private async Task<T> RunPickerAsync<T>(Func<CancellationToken, Task<T>> request, CancellationToken ct)
        => await Dispatcher.UIThread.InvokeAsync(() => pickerRequests.RunAsync(request, ct));

    private Task<T> LaunchAsync<T>(MobileActivityRequests<T> requests, Func<Intent> create, CancellationToken ct)
        => RunPickerAsync(token => requests.RequestAsync(id =>
        {
            using var intent = create();
            StartActivityForResult(intent, id);
        }, token), ct);

    public Task<AndroidUri?> CreateDocumentAsync(string name, string mimeType, CancellationToken token = default)
        => LaunchAsync(documents, () =>
        {
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType(mimeType);
            intent.PutExtra(Intent.ExtraTitle, Path.GetFileName(name));
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            return intent;
        }, token);

    private Intent PhotoIntent(WMPhotoPickerPresentation presentation, bool allowMultiple)
    {
        var gallery = new Intent(Intent.ActionPick); gallery.SetDataAndType(MediaStore.Images.Media.ExternalContentUri, "image/*");
        gallery.PutExtra(Intent.ExtraAllowMultiple, allowMultiple); gallery.AddFlags(ActivityFlags.GrantReadUriPermission);
        if (presentation == WMPhotoPickerPresentation.FullScreenGallery && gallery.ResolveActivity(PackageManager!) is not null) return gallery;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var picker = new Intent("android.provider.action.PICK_IMAGES"); picker.SetType("image/*");
            if (allowMultiple) picker.PutExtra("android.provider.extra.PICK_IMAGES_MAX", 100);
            picker.AddFlags(ActivityFlags.GrantReadUriPermission);
            if (picker.ResolveActivity(PackageManager!) is not null) { gallery.Dispose(); return picker; }
            picker.Dispose();
        }
        if (gallery.ResolveActivity(PackageManager!) is not null) return gallery;
        gallery.Dispose();
        return OpenDocumentIntent(allowMultiple);
    }

    private static Intent OpenDocumentIntent(bool allowMultiple)
    {
        var document = new Intent(Intent.ActionOpenDocument);
        document.AddCategory(Intent.CategoryOpenable);
        document.SetType("image/*");
        document.PutExtra(Intent.ExtraAllowMultiple, allowMultiple);
        document.AddFlags(ActivityFlags.GrantReadUriPermission);
        return document;
    }
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (trees.IsPending(requestCode))
        {
            try
            {
                var tree = resultCode == Result.Ok ? data?.Data : null;
                if (tree is not null)
                {
                    var access = data!.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
                    if (!access.HasFlag(ActivityFlags.GrantReadUriPermission))
                        throw new UnauthorizedAccessException("系统未授予所选目录的读权限。");
                    ContentResolver!.TakePersistableUriPermission(tree, access);
                }
                trees.Complete(requestCode, tree);
            }
            catch (Exception ex) { trees.Fail(requestCode, ex); }
        }
        else if (photos.IsPending(requestCode))
        {
            var selected = new List<global::Android.Net.Uri>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(global::Android.Net.Uri? uri) { if (uri is not null && seen.Add(uri.ToString()!)) selected.Add(uri); }
            if (resultCode == Result.Ok) { if (data?.ClipData is { } clip) for (var i = 0; i < clip.ItemCount; i++) Add(clip.GetItemAt(i)?.Uri); Add(data?.Data); }
            photos.Complete(requestCode, selected);
        }
        else if (mediaDeletes.IsPending(requestCode))
        {
            mediaDeletes.Complete(requestCode, resultCode == Result.Ok);
        }
        else documents.Complete(requestCode, resultCode == Result.Ok ? data?.Data : null);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (!this.permissions.IsPending(requestCode)) return;
        var granted = true;
        for (var i = 0; i < permissions.Length; i++)
        {
            if (grantResults.ElementAtOrDefault(i) == Permission.Granted) continue;
            // Partial photo access on Android 14 is a usable limited library.
            if (permissions[i] == Manifest.Permission.ReadMediaVisualUserSelected) continue;
            granted = false;
        }
        this.permissions.Complete(requestCode, granted);
    }
    public void SetKeepScreenOn(bool on) => RunOnUiThread(() =>
    {
        if (on) Window?.AddFlags(global::Android.Views.WindowManagerFlags.KeepScreenOn);
        else Window?.ClearFlags(global::Android.Views.WindowManagerFlags.KeepScreenOn);
    });

    public void SetLightStatusBar(bool light) => RunOnUiThread(() =>
    {
        if (Window is { DecorView: { } decor } window)
        {
            var controller = new WindowInsetsControllerCompat(window, decor);
            controller.AppearanceLightStatusBars = light;
            controller.AppearanceLightNavigationBars = light;
            if (OperatingSystem.IsAndroidVersionAtLeast(29) && !OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1416, CA1422
                window.StatusBarContrastEnforced = false;
                window.NavigationBarContrastEnforced = false;
#pragma warning restore CA1416, CA1422
            }
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1422
                window.ClearFlags(global::Android.Views.WindowManagerFlags.TranslucentStatus | global::Android.Views.WindowManagerFlags.TranslucentNavigation);
                window.AddFlags(global::Android.Views.WindowManagerFlags.DrawsSystemBarBackgrounds);
                window.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
                window.SetNavigationBarColor(global::Android.Graphics.Color.Transparent);
#pragma warning restore CA1422
            }
        }
    });

    [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
    private sealed class ImmediateSplashExit : Java.Lang.Object, ISplashScreenOnExitAnimationListener
    {
        public void OnSplashScreenExit(SplashScreenView view) => view.Remove();
    }

    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        MobileApp.ReportMemoryPressure(level);
    }

    private sealed class MediaReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent) => MobileApp.NotifyVolumesChanged();
    }

    protected override void OnResume()
    {
        base.OnResume();
        EnableHighRefreshRate();
        MobileApp.SetForegroundWindow(this, true);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) EnableHighRefreshRate();
    }

    private void EnableHighRefreshRate()
    {
        try
        {
            if (Window is not { Attributes: { } attrs } window) return;
            global::Android.Views.Display? display = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? Display
#pragma warning disable CA1422
                : WindowManager?.DefaultDisplay;
#pragma warning restore CA1422
            if (display is null) return;
            var current = display.GetMode();
            var supported = display.GetSupportedModes();
            if (current is null || supported is null || supported.Length == 0) return;

            var best = current;
            foreach (var mode in supported)
            {
                if (mode.PhysicalWidth == current.PhysicalWidth &&
                    mode.PhysicalHeight == current.PhysicalHeight &&
                    mode.RefreshRate > best.RefreshRate)
                {
                    best = mode;
                }
            }
            if (best.ModeId != attrs.PreferredDisplayModeId || Math.Abs(attrs.PreferredRefreshRate - best.RefreshRate) > 0.5f)
            {
                attrs.PreferredDisplayModeId = best.ModeId;
                attrs.PreferredRefreshRate = best.RefreshRate;
                window.Attributes = attrs;
            }
            targetRefreshRate = best.RefreshRate;
            if (best.RefreshRate > 60.5f)
            {
                window.DecorView?.Post(() =>
                {
                    if (OperatingSystem.IsAndroidVersionAtLeast(30))
                        BindHighRefreshRateSurface(window.DecorView, best.RefreshRate);
                });
            }
        }
        catch { }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private void BindHighRefreshRateSurface(global::Android.Views.View root, float refreshRate)
    {
        if (IsDestroyed || IsFinishing) return;
        var surfaceView = FindSurfaceView(root);
        var holder = surfaceView?.Holder;
        if (holder is null) return;
        if (!ReferenceEquals(boundSurfaceHolder, holder))
        {
            if (boundSurfaceHolder is not null && surfaceRefreshCallback is not null)
                boundSurfaceHolder.RemoveCallback(surfaceRefreshCallback);
            surfaceRefreshCallback ??= new HighRefreshSurfaceCallback(this);
            boundSurfaceHolder = holder;
            holder.AddCallback(surfaceRefreshCallback);
        }
        ApplySurfaceFrameRate(holder.Surface, refreshRate);
    }

    private static global::Android.Views.SurfaceView? FindSurfaceView(global::Android.Views.View view)
    {
        if (view is global::Android.Views.SurfaceView sv) return sv;
        if (view is not global::Android.Views.ViewGroup group) return null;
        for (var i = 0; i < group.ChildCount; i++)
        {
            if (group.GetChildAt(i) is { } child && FindSurfaceView(child) is { } found)
                return found;
        }
        return null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private static void ApplySurfaceFrameRate(global::Android.Views.Surface? surface, float refreshRate)
    {
        if (surface is null || !surface.IsValid || refreshRate <= 60.5f) return;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
                surface.SetFrameRate(refreshRate,
                    (int)global::Android.Views.SurfaceFrameRateCompatibility.Default,
                    (int)global::Android.Views.SurfaceChangeFrameRate.Always);
            else
                surface.SetFrameRate(refreshRate,
                    (int)global::Android.Views.SurfaceFrameRateCompatibility.Default);
        }
        catch { }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private sealed class HighRefreshSurfaceCallback(MainActivity owner) : Java.Lang.Object, global::Android.Views.ISurfaceHolderCallback
    {
        public void SurfaceCreated(global::Android.Views.ISurfaceHolder holder) =>
            ApplySurfaceFrameRate(holder.Surface, owner.targetRefreshRate);
        public void SurfaceChanged(global::Android.Views.ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height) =>
            ApplySurfaceFrameRate(holder.Surface, owner.targetRefreshRate);
        public void SurfaceDestroyed(global::Android.Views.ISurfaceHolder holder) { }
    }

    protected override void OnPause()
    {
        MobileApp.SetForegroundWindow(this, false);
        base.OnPause();
    }

    protected override void OnStop()
    {
        base.OnStop(); _ = MobileApp.SuspendAsync();
    }
    protected override void OnDestroy()
    {
        MobileApp.SetForegroundWindow(this, false);
        if (boundSurfaceHolder is not null && surfaceRefreshCallback is not null)
        {
            boundSurfaceHolder.RemoveCallback(surfaceRefreshCallback);
            boundSurfaceHolder = null;
        }
        surfaceRefreshCallback?.Dispose();
        surfaceRefreshCallback = null;
        UnregisterReceiver(mediaReceiver);
        mediaReceiver.Dispose();
        var pending = pickerRequests.DisposeAsync().AsTask();
        photos.Dispose();
        documents.Dispose();
        trees.Dispose();
        permissions.Dispose();
        mediaDeletes.Dispose();
        if (ReferenceEquals(Instance, this))
        {
            if (!IsChangingConfigurations) MobileApp.ReleaseActivity(pending);
            Instance = null;
        }
        base.OnDestroy();
    }
}
