using Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>The original persistent, full-client designer dialog.</summary>
public sealed class DesktopTemplateDesignerDialog : DesktopModalDialog<bool>
{
    public DesktopTemplateDesigner Designer { get; }
    public DesktopTemplateDesignerDialog(Window owner, Control background, DesktopTemplateDesigner designer)
        : base(owner, background, designer, 0, "desktop-template-designer", "模板设计器", true,
            () => _ = designer.DisposeAsync(), () => designer.PendingDisposal,
            () => _ = designer.RequestCloseAsync(), fullscreen: true)
    {
        Designer = designer;
        designer.Closed += () => Complete(true);
    }
}
