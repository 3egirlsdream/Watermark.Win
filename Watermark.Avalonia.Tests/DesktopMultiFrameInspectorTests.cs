using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopMultiFrameInspectorTests
{
    [AvaloniaFact]
    public void RepeatedRoleClicksOnlyPublishActualChanges()
    {
        var inspector = new MultiFrameControls(starTrailOnly: true);
        var state = new WMWorkspaceState();
        var frame = new WMWorkspaceMedia { Id = "a", DisplayName = "A", OriginalReference = "a.png", Artifact = new() { Id = "source", FilePath = "a.png" } };
        inspector.Present(state with
        {
            Media = [frame],
            MultiFrameTool = state.MultiFrameTool with
            {
                Draft = state.MultiFrameTool.Draft with { Roles = new Dictionary<string, WMFrameRole?> { [frame.Id] = WMFrameRole.Light } }
            }
        });
        var changes = new List<WMFrameRole?>();
        inspector.DraftChanged += draft => changes.Add(draft.Roles[frame.Id]);
        var window = new Window { Content = inspector };
        window.Show();
        try
        {
            var row = inspector.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "multi-frame-row");
            void Click(string name) => row.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var exclude = row.ContextMenu!.Items.OfType<MenuItem>().Single();
            Click("A 亮场");
            Click("A 暗场");
            Click("A 暗场");
            exclude.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            exclude.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Click("A 亮场");
            Assert.Equal(new WMFrameRole?[] { WMFrameRole.Dark, null, WMFrameRole.Light }, changes);
        }
        finally { window.Close(); }
    }
}
