using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Installed native applications keep user resources outside their read-only installation.</summary>
public static class NativeApplicationPaths
{
    public static string DataRoot => NativeDesktopUpdateHost.IsStoreBuild && OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), WMAppPath.AppId)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Litograph");

    public static void Initialize()
    {
        Global.DeviceType = OperatingSystem.IsWindows() ? DeviceType.Win : OperatingSystem.IsMacOS() ? DeviceType.Mac : DeviceType.Other;
        if (NativeDesktopUpdateHost.IsStoreBuild && OperatingSystem.IsMacOS())
            Platforms.MacOS.StoreMembership.RestoreGalleryFolders();
        var paths = Global.AppPath;
        paths.BasePath = DataRoot + Path.DirectorySeparatorChar;
        paths.TemplatesFolder = Folder("Templates"); paths.ThumbnailFolder = Folder("Thumbnails");
        paths.LogoesFolder = Folder("Logoes"); paths.OutputFolder = Folder("Output");
        paths.MarketFolder = Folder("Market"); paths.FontFolder = Folder("fonts");
        paths.PresetsFolder = Folder(Path.Combine("Presets", "color"));
    }

    private static string Folder(string name)
    { var path = Path.Combine(DataRoot, name); Directory.CreateDirectory(path); return path + Path.DirectorySeparatorChar; }
}
