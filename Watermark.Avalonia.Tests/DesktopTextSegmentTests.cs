using System.Text.Json;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextSegmentTests
{
    [AvaloniaFact]
    public void RetiredSegmentControlsCannotEditOrRemoveTheCurrentDraft()
    {
        var source = new WMText { Exifs = [new() { Prefix = "BEFORE" }, new() { Key = "Model" }] };
        using var form = new TextContentEditor(source, fontNames: []);
        var window = new Window { Content = form, Width = 980, Height = 760 };
        window.Show();
        Pump(window);
        try
        {
            var oldInput = form.GetVisualDescendants().OfType<TextBox>().Single(c => AutomationProperties.GetName(c) == "文字");
            var oldRemove = form.GetVisualDescendants().OfType<Button>().Single(c => AutomationProperties.GetName(c) == "删除片段");
            Click((Button)ById(form, "text-composer-token").Single());
            Pump(window);
            Click(oldRemove);
            oldInput.Text = "STALE";
            Assert.Equal(2, form.Entries.Count);
            Assert.Equal("BEFORE", form.Entries[0].Prefix);
            Assert.Equal("BEFORE", source.Exifs[0].Prefix);
        }
        finally { window.Close(); }
    }

    private static Control[] ById(Control parent, string id) =>
        parent.GetVisualDescendants().OfType<Control>().Where(c => AutomationProperties.GetAutomationId(c) == id).ToArray();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
