using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoExifScrollingTests
{
    [AvaloniaFact]
    public void UnbrokenMetadataCanScrollHorizontallyWithoutChangingTheStoredValue()
    {
        var value = new string('W', 140);
        var dialog = new PhotoMetadataWindow(Media(new Dictionary<string, string> { ["Camera UUID"] = value }));
        dialog.Show();
        try
        {
            Pump(dialog);
            var table = Find(dialog, "table");
            var horizontal = table.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.True(horizontal.Extent.Width > horizontal.Viewport.Width);
            horizontal.Offset = new Vector(horizontal.Extent.Width - horizontal.Viewport.Width, 0);
            Pump(dialog);
            Assert.True(horizontal.Offset.X > 0);
            Assert.Equal(value, Assert.Single(table.GetVisualDescendants().OfType<TextBox>()).Text);
        }
        finally { dialog.Close(); }
    }

    private static Control Find(Window window, string id) => window.GetVisualDescendants().OfType<Control>()
        .Single(control => AutomationProperties.GetAutomationId(control) == $"desktop-photo-exif-{id}");

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static WMWorkspaceMedia Media(IReadOnlyDictionary<string, string> values) => new()
    {
        Id = "fixture", DisplayName = "reference.jpg", OriginalReference = "unused-fixture-path.jpg",
        Artifact = new WMImageArtifact { Id = "fixture", FilePath = "unused-fixture-path.jpg", Exif = values }
    };
}
