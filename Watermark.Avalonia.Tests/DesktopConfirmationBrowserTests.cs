using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopConfirmationBrowserTests
{
    [AvaloniaTheory]
    [InlineData("download")]
    [InlineData("narrow-download")]
    [InlineData("upload")]
    [InlineData("warning")]
    [InlineData("library-delete")]
    public async Task ConfirmationMatchesOriginalGeometryAndContainsKeyboardFocus(string scenario)
    {
        using var source = typeof(DesktopConfirmationBrowserTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopConfirmationBrowserBaseline.json");
        using var baseline = JsonDocument.Parse(source!);
        var sample = baseline.RootElement.GetProperty("cases").GetProperty(scenario);
        var size = sample.GetProperty("viewport");
        var warning = sample.GetProperty("tone").GetString() == "warning";
        var heading = sample.GetProperty("heading").GetString()!;
        var copy = sample.GetProperty("copy").GetString()!;
        var trigger = new Button { Content = "打开确认" };
        var background = new Grid { Children = { trigger } };
        var overlay = new Grid { Children = { background } };
        var window = new Window { Width = size[0].GetDouble(), Height = size[1].GetDouble(), Content = overlay };
        window.Show();
        Assert.True(trigger.Focus());
        var dialogType = typeof(PhotoWorkspaceWindow).Assembly.GetType("Watermark.Avalonia.DesktopConfirmDialog", throwOnError: true)!;
        await using var dialog = (DesktopModalDialog<bool>)Activator.CreateInstance(dialogType, window, background, heading, copy, warning)!;
        overlay.Children.Add(dialog);
        try
        {
            Pump();
            var frame = Find("frame");
            Assert.Equal(heading, AutomationProperties.GetName(frame));
            Assert.Equal(copy, Assert.IsAssignableFrom<TextBlock>(Find("message")).Text);
            foreach (var expected in sample.GetProperty("geometry").EnumerateObject())
            {
                var control = Find(expected.Name);
                var origin = control.TranslatePoint(default, overlay)!.Value;
                var actual = new[] { origin.X, origin.Y, control.Bounds.Width, control.Bounds.Height };
                for (var axis = 0; axis < actual.Length; axis++)
                    Assert.True(Math.Abs(actual[axis] - expected.Value[axis].GetDouble()) <= .035,
                        $"{scenario}/{expected.Name}[{axis}]: browser {expected.Value[axis]} DIP, Avalonia {actual[axis]} DIP.");
            }
            var icon = Assert.IsType<PhosphorIcon>(Find("icon"));
            var cancel = Assert.IsType<Button>(Find("cancel"));
            var accept = Assert.IsType<Button>(Find("accept"));
            var accent = Color.Parse(warning ? "#FB8C00" : "#2196F3");
            Assert.Equal(accent, Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(icon)).Color);
            Assert.Equal(accent, Assert.IsAssignableFrom<ISolidColorBrush>(accept.Background).Color);
            Assert.False(background.IsHitTestVisible);
            Assert.Same(frame, window.FocusManager!.GetFocusedElement());
            window.MouseDown(new Point(10, 20), MouseButton.Left);
            window.MouseUp(new Point(10, 20), MouseButton.Left);
            Press(PhysicalKey.Escape);
            Assert.True(dialog.IsOpen);
            Press(PhysicalKey.Tab);
            Assert.Same(cancel, window.FocusManager.GetFocusedElement());
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(accept, window.FocusManager.GetFocusedElement());
            Press(PhysicalKey.Enter);
            Assert.True(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.True(trigger.IsFocused);
            Assert.True(background.IsHitTestVisible);
            Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); }

        Control Find(string name) => dialog.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-confirm-" + name);
        void Pump() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Pump();
        }
    }
}
