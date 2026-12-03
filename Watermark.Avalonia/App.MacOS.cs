using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Platform;

namespace Watermark.Avalonia;

public sealed partial class App
{
    private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [SupportedOSPlatform("macos")]
    private static unsafe void SetMacApplicationIcon()
    {
        using var source = AssetLoader.Open(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/app-macos.icns"));
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);

        nint data;
        fixed (byte* bytes = buffer.GetBuffer())
            data = CFDataCreate(0, bytes, (nint)buffer.Length);

        if (data == 0)
            return;

        try
        {
            var image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")),
                sel_registerName("initWithData:"), data);
            if (image == 0)
                return;

            try
            {
                var application = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
                SendVoid(application, sel_registerName("setApplicationIconImage:"), image);
            }
            finally
            {
                SendVoid(image, sel_registerName("release"));
            }
        }
        finally
        {
            CFRelease(data);
        }
    }

    [SupportedOSPlatform("macos")]
    internal static void HideMacApplication() => SendApplicationAction("hide:");

    [SupportedOSPlatform("macos")]
    internal static void HideOtherMacApplications() => SendApplicationAction("hideOtherApplications:");

    [SupportedOSPlatform("macos")]
    internal static void UnhideAllMacApplications() => SendApplicationAction("unhideAllApplications:");

    [SupportedOSPlatform("macos")]
    internal static void ArrangeMacWindowsInFront() => SendApplicationAction("arrangeInFront:");

    [SupportedOSPlatform("macos")]
    private static void SendApplicationAction(string selector)
    {
        var application = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
        if (application != 0)
            SendVoid(application, sel_registerName(selector), 0);
    }

    [DllImport(CoreFoundationLibrary)]
    private static extern unsafe nint CFDataCreate(nint allocator, byte* bytes, nint length);

    [DllImport(CoreFoundationLibrary)]
    private static extern void CFRelease(nint value);

    [DllImport(ObjCLibrary)]
    private static extern nint objc_getClass(string name);

    [DllImport(ObjCLibrary)]
    private static extern nint sel_registerName(string name);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint argument);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector, nint argument);
}
