using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Avalonia.Android;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Android;

[Activity(Name = "com.top.thankful.watermark.nativeui.MainActivity", Theme = "@style/Theme.Litograph", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Density)]
public sealed class MainActivity : AvaloniaMainActivity<AndroidApplication>
{
    // Reading Application.Current before the first base.OnCreate can initialize a dispatcher
    // before Android's platform services exist. Only detach a lifetime that has been set up.
    private static bool frameworkInitialized;
    protected override global::Avalonia.AppBuilder CustomizeAppBuilder(global::Avalonia.AppBuilder builder)
        => base.CustomizeAppBuilder(builder).With(AndroidFontFamilyMappings.Options);
    private readonly MobileActivityRequests<IReadOnlyList<global::Android.Net.Uri>> photos = new();
    private readonly MobileActivityRequests<global::Android.Net.Uri?> documents = new();
    private readonly MobileActivityRequests<bool> permissions = new();
    public static MainActivity? Instance { get; private set; }
    public static MainActivity Require() => Instance is { IsDestroyed: false } activity ? activity : throw new InvalidOperationException("Android 主界面尚未就绪。");

    protected override void OnCreate(Bundle? state)
    {
        if (frameworkInitialized) AndroidApplication.PrepareActivity();
        Instance = this;
        base.OnCreate(state); frameworkInitialized = true;
        // Avalonia 11.3 treats Android 15 edge-to-edge as already configured and
        // returns before configuring the decor. Apply AndroidX's window setup so
        // system-bar drawing and the insets observed by Avalonia agree.
        if (OperatingSystem.IsAndroidVersionAtLeast(35)) AndroidX.Activity.EdgeToEdge.Enable(this);
        AndroidApplication.AttachActivity();
    }
    public Task<IReadOnlyList<global::Android.Net.Uri>> PickImagesAsync(CancellationToken token = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        => photos.RequestAsync(id => RunOnUiThread(() =>
        {
            if (!photos.IsPending(id)) return;
            try { StartActivityForResult(PhotoIntent(presentation), id); } catch (Exception ex) { photos.Fail(id, ex); }
        }), token);
    public Task<global::Android.Net.Uri?> CreateDocumentAsync(string name, string mimeType, CancellationToken token = default)
        => documents.RequestAsync(id => RunOnUiThread(() =>
        {
            if (!documents.IsPending(id)) return;
            try
            {
                var intent = new Intent(Intent.ActionCreateDocument); intent.AddCategory(Intent.CategoryOpenable); intent.SetType(mimeType);
                intent.PutExtra(Intent.ExtraTitle, Path.GetFileName(name)); intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
                StartActivityForResult(intent, id);
            }
            catch (Exception ex) { documents.Fail(id, ex); }
        }), token);
    public Task<bool> RequestLegacyStorageWriteAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (OperatingSystem.IsAndroidVersionAtLeast(29) || CheckSelfPermission(global::Android.Manifest.Permission.WriteExternalStorage) == Permission.Granted) return Task.FromResult(true);
        return permissions.RequestAsync(id => RunOnUiThread(() =>
        {
            if (!permissions.IsPending(id)) return;
            try { RequestPermissions([global::Android.Manifest.Permission.WriteExternalStorage], id); } catch (Exception ex) { permissions.Fail(id, ex); }
        }), token);
    }
    private Intent PhotoIntent(WMPhotoPickerPresentation presentation)
    {
        var gallery = new Intent(Intent.ActionPick); gallery.SetDataAndType(MediaStore.Images.Media.ExternalContentUri, "image/*");
        gallery.PutExtra(Intent.ExtraAllowMultiple, true); gallery.AddFlags(ActivityFlags.GrantReadUriPermission);
        if (presentation == WMPhotoPickerPresentation.FullScreenGallery && gallery.ResolveActivity(PackageManager!) is not null) return gallery;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var picker = new Intent("android.provider.action.PICK_IMAGES"); picker.SetType("image/*");
            picker.PutExtra("android.provider.extra.PICK_IMAGES_MAX", 100); picker.AddFlags(ActivityFlags.GrantReadUriPermission);
            if (picker.ResolveActivity(PackageManager!) is not null) return picker;
        }
        if (gallery.ResolveActivity(PackageManager!) is not null) return gallery;
        var fallback = new Intent(Intent.ActionOpenDocument); fallback.AddCategory(Intent.CategoryOpenable); fallback.SetType("image/*");
        fallback.PutExtra(Intent.ExtraAllowMultiple, true); fallback.AddFlags(ActivityFlags.GrantReadUriPermission); return fallback;
    }
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (photos.IsPending(requestCode))
        {
            var selected = new List<global::Android.Net.Uri>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(global::Android.Net.Uri? uri) { if (uri is not null && seen.Add(uri.ToString()!)) selected.Add(uri); }
            if (resultCode == Result.Ok) { if (data?.ClipData is { } clip) for (var i = 0; i < clip.ItemCount; i++) Add(clip.GetItemAt(i)?.Uri); Add(data?.Data); }
            photos.Complete(requestCode, selected);
        }
        else documents.Complete(requestCode, resultCode == Result.Ok ? data?.Data : null);
    }
    public override void OnRequestPermissionsResult(int requestCode, string[] names, Permission[] results)
    { base.OnRequestPermissionsResult(requestCode, names, results); permissions.Complete(requestCode, results.Length > 0 && results.All(result => result == Permission.Granted)); }
    protected override void OnStop()
    {
        base.OnStop(); _ = AndroidApplication.SuspendAsync();
    }
    protected override void OnDestroy()
    {
        photos.Dispose(); documents.Dispose(); permissions.Dispose();
        if (ReferenceEquals(Instance, this))
        {
            if (!IsChangingConfigurations) AndroidApplication.ReleaseActivity();
            Instance = null;
        }
        base.OnDestroy();
    }
}
