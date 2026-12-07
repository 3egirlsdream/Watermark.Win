using System.Diagnostics.CodeAnalysis;
using Avalonia.Input;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public static class TemplateComponentDrag
{
    private static readonly DataFormat<string> Format =
        DataFormat.CreateStringApplicationFormat("com.3egirlsdream.watermark.template-component");

    internal sealed record Component(string Key, Type Type, string Name, string Icon);

    internal static Component PhotoFrame { get; } = new("collage-frame", typeof(WMCollageTemplate), "照片框", "frame-corners");

    internal static IReadOnlyList<Component> Components { get; } =
    [
        new("container", typeof(WMContainer), "容器", "bounding-box"),
        new("text", typeof(WMText), "文字", "text-t"),
        new("image", typeof(WMLogo), "图标", "shapes"),
        new("line", typeof(WMLine), "分割线", "minus"),
        PhotoFrame
    ];

    public static DataTransfer Create(Type type)
    {
        var component = Components.FirstOrDefault(item => item.Type == type)
            ?? throw new ArgumentOutOfRangeException(nameof(type));
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(Format, component.Key));
        return transfer;
    }

    public static bool TryRead(IDataTransfer transfer, [NotNullWhen(true)] out Type? type)
    {
        var key = transfer.TryGetValue(Format);
        type = Components.FirstOrDefault(item => item.Key == key)?.Type;
        return type is not null;
    }
}
