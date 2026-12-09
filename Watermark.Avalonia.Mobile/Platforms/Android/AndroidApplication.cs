using Android.App;
using Avalonia.Android;
using Avalonia.Threading;

namespace Watermark.Avalonia.Mobile;

[Application]
public sealed class AndroidApplication : AvaloniaAndroidApplication<MobileApp>
{
    public AndroidApplication(IntPtr javaReference, Android.Runtime.JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override global::Avalonia.AppBuilder CustomizeAppBuilder(global::Avalonia.AppBuilder builder)
    {
        builder = base.CustomizeAppBuilder(builder)
            .With(AndroidFontFamilyMappings.Options)
            // Avalonia 12.2.1 still posts kinetic-scroll ticks at Input priority while
            // rendering keeps the Render priority. The default one-second starvation
            // timeout makes flings pause for about a second (AvaloniaUI/Avalonia#22749).
            .With(new DispatcherOptions { InputStarvationTimeout = TimeSpan.FromMilliseconds(50) });
        // The API 33 emulator's GLES encoder rejects bitmap texture uploads
        // with both host GPU and SwiftShader. Use Avalonia's framebuffer there.
        if (global::Android.OS.Build.VERSION.SdkInt == global::Android.OS.BuildVersionCodes.Tiramisu &&
            global::Android.OS.Build.Hardware == "ranchu")
            builder.With(new global::Avalonia.AndroidPlatformOptions
            {
                RenderingMode = [global::Avalonia.AndroidRenderingMode.Software]
            });
        return builder;
    }
}
