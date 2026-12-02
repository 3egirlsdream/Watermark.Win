using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Watermark.Avalonia;

[SupportedOSPlatform("windows")]
internal static partial class WindowsRecycleBin
{
    private static readonly Guid ShellItemId = typeof(IShellItem).GUID;
    private static readonly Guid RecycleBinFolder = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly Guid TransferHandler = new("D5E346A1-F753-4932-B403-4574800E2498");
    private static readonly Guid TransferSourceId = typeof(ITransferSource).GUID;

    internal static void Recycle(string path)
    {
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, in ShellItemId, out var file));
        Marshal.ThrowExceptionForHR(SHGetKnownFolderItem(in RecycleBinFolder, 0, 0, in ShellItemId, out var bin));
        file.GetParent(out var parent);
        parent.BindToHandler(0, in TransferHandler, in TransferSourceId, out var source);
        // RecycleItem returns the item at its new Shell location. A failed transfer must leave the original alone.
        source.RecycleItem(file, bin, 0, out var recycled);
        if (recycled is null) throw new IOException($"无法将「{Path.GetFileName(path)}」移到回收站。");
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out IShellItem item);

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderItem(in Guid folder, uint flags, nint token, in Guid iid, out IShellItem item);

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper), Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    internal partial interface IShellItem
    {
        void BindToHandler(nint context, in Guid handler, in Guid iid, out ITransferSource source);
        void GetParent(out IShellItem parent);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper), Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108")]
    internal partial interface ITransferSource
    {
        void Advise(nint sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetProperties(nint properties);
        void OpenItem(IShellItem item, uint flags, in Guid iid, out nint result);
        void MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IShellItem moved);
        void RecycleItem(IShellItem item, IShellItem destination, uint flags, out IShellItem? recycled);
    }
}
