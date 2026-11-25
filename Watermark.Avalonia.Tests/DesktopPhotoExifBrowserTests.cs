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

public sealed class DesktopPhotoExifBrowserTests
{
    [AvaloniaTheory]
    [InlineData("normal")]
    [InlineData("long")]
    [InlineData("short")]
    [InlineData("many")]
    [InlineData("empty")]
    public async Task MetadataTableMatchesTheOriginalWindowsWebView(string scenario)
    {
        using var source = typeof(DesktopPhotoExifBrowserTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopPhotoExifBrowserBaseline.json");
        using var baseline = JsonDocument.Parse(source!);
        var sample = baseline.RootElement.GetProperty("cases").GetProperty(scenario);
        var size = sample.GetProperty("viewport");
        var values = sample.GetProperty("values").EnumerateObject().ToDictionary(pair => pair.Name, pair => pair.Value.GetString()!);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
        var owner = new Window { Width = size[0].GetDouble(), Height = size[1].GetDouble(), Content = new Button { Content = "查看 EXIF" } };
        var dialog = new PhotoMetadataWindow(Media(values));
        var show = typeof(PhotoMetadataWindow).GetMethod("ShowInWorkbenchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        owner.Show();
        var shown = (Task)show.Invoke(dialog, [owner])!;
        try
        {
            Pump(dialog);
            Assert.Same(dialog, Assert.Single(owner.OwnedWindows));
            Assert.Equal(owner.ClientSize, dialog.ClientSize);
            Assert.Equal(SystemDecorations.None, dialog.SystemDecorations);
            foreach (var expected in sample.GetProperty("geometry").EnumerateObject())
            {
                var control = Find(dialog, expected.Name);
                var origin = control.TranslatePoint(default, dialog)!.Value;
                var actual = new[] { origin.X, origin.Y, control.Bounds.Width, control.Bounds.Height };
                for (var axis = 0; axis < actual.Length; axis++)
                    Assert.True(Math.Abs(actual[axis] - expected.Value[axis].GetDouble()) <= .06,
                        $"{scenario}/{expected.Name}[{axis}]: browser {expected.Value[axis]} DIP, Avalonia {actual[axis]} DIP.");
            }
            var readOnly = dialog.GetVisualDescendants().OfType<TextBox>().ToArray();
            Assert.Equal(values.Keys, readOnly.Select(AutomationProperties.GetName));
            Assert.Equal(values.Values, readOnly.Select(field => field.Text));
            Assert.All(readOnly, field => Assert.True(field.IsReadOnly));
            var scroll = Assert.IsType<DesktopPhotoExifTable>(Find(dialog, "scroll"));
            var overflow = sample.GetProperty("verticalOverflow").GetBoolean();
            Assert.Equal(overflow, scroll.Extent.Height > scroll.Viewport.Height);
            if (overflow)
            {
                var initial = scroll.Offset;
                var target = new Point(dialog.ClientSize.Width / 2, dialog.ClientSize.Height / 2);
                dialog.MouseWheel(target, new Vector(0, -1));
                Pump(dialog);
                Assert.True(scroll.Offset.Y > initial.Y);
            }
            if (scenario == "long")
            {
                var multiline = readOnly.Single(field => field.Text == "line 1\nline 2");
                Assert.Equal("line 1 line 2", multiline.GetVisualDescendants().OfType<TextPresenter>().Single().Text);
                multiline.SelectAll();
                Assert.Equal("line 1\nline 2", multiline.SelectedText);
            }
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            await shown.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(dialog.IsVisible);
            Assert.True(owner.IsVisible);
        }
        finally
        {
            if (dialog.IsVisible) dialog.Close();
            owner.Close();
            CultureInfo.CurrentCulture = culture;
        }
    }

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
