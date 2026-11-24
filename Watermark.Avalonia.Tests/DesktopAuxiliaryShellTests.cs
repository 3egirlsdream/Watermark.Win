using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopAuxiliaryShellTests
{
    [AvaloniaTheory]
    [InlineData("wide", false)]
    [InlineData("compact", true)]
    public void ToolbarSidebarAndTemplateRegion_MatchTheBrowserAtBothViewportWidths(string variant, bool admin)
    {
        using var fixture = JsonDocument.Parse(typeof(DesktopAuxiliaryShellTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopAuxiliaryShellBrowserBaseline.json")!);
        var style = fixture.RootElement.GetProperty("cases").GetProperty(variant);
        var width = style.GetProperty("width").GetInt32();
        var shell = new DesktopAuxiliaryShell(() => { }, _ => { });
        shell.PresentAccount(new(false, null, "轻影用户", null, null, false, 0, null), admin);
        var templates = new TemplateLibraryControls(); templates.Present([], null, _ => null);
        templates.SetDesktopViewportWidth(width); shell.Pages.Children.Add(templates);
        var window = new Window { Width = width, Height = style.GetProperty("height").GetInt32(), Content = shell }; window.Show();
        try
        {
            window.UpdateLayout();
            var parts = style.GetProperty("parts");
            var byId = new Dictionary<string, string>
            {
                ["toolbar"] = "auxiliary-toolbar", ["aside"] = "auxiliary-sidebar", ["main"] = "auxiliary-main",
                ["back"] = "auxiliary-back", ["account"] = "auxiliary-account", ["title"] = "auxiliary-title",
                ["titleText"] = "auxiliary-title-text", ["subtitle"] = "auxiliary-subtitle", ["note"] = "auxiliary-session-note",
                ["heading"] = "auxiliary-heading"
            };
            var views = shell.GetVisualDescendants().OfType<Control>().ToArray();
            var differences = new List<string>();
            foreach (var (part, id) in byId)
                Match(part, views.Single(view => AutomationProperties.GetAutomationId(view) == id), parts.GetProperty(part));
            var input = templates.GetVisualDescendants().OfType<TextBox>().Single();
            Match("nested library search", Assert.IsType<Border>(input.Parent!.Parent), parts.GetProperty("librarySearch"));
            var buttons = views.OfType<Button>().Where(button => button.Classes.Contains("auxiliary-route") && button.IsEffectivelyVisible).ToArray();
            var measured = style.GetProperty("navigation").EnumerateArray().ToArray();
            Assert.Equal(measured.Select(row => row.GetProperty("label").GetString()), buttons.Select(AutomationProperties.GetName));
            Assert.Equal("我的模板", AutomationProperties.GetName(Assert.Single(buttons, button => button.Classes.Contains("active"))));
            for (var i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i]; var row = measured[i]; var name = AutomationProperties.GetName(button);
                Match(name!, button, row.GetProperty("rect"));
                Match(name! + " icon", button.GetVisualDescendants().OfType<PhosphorIcon>().Single(), row.GetProperty("icon"));
                Match(name! + " label", button.GetVisualDescendants().OfType<TextBlock>().Single(), row.GetProperty("text"));
            }
            Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
            var chosen = buttons[0];
            Hover(chosen);
            Assert.Equal(Color.Parse("#EAF3FF"), Background(chosen));
            Hover(buttons[1]);
            Assert.Equal(Color.Parse("#EEF2F7"), Background(buttons[1]));
            Assert.Equal(Color.Parse("#EAF3FF"), Background(chosen));
            Assert.True(shell.Back.Focus());
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            window.UpdateLayout();
            Assert.True(chosen.IsFocused);
            var outline = Assert.Single(chosen.GetVisualDescendants().OfType<Border>(), view => view.Name == "KeyboardOutline" && view.IsEffectivelyVisible);
            Assert.Equal(new Thickness(2), outline.BorderThickness);
            Assert.Equal(new Thickness(-3), outline.Margin);
            Assert.Equal(Color.Parse("#591769D2"), Assert.IsAssignableFrom<ISolidColorBrush>(outline.BorderBrush).Color);

            void Hover(Button button) => window.MouseMove(button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value);
            static Color Background(Button button) => Assert.IsAssignableFrom<ISolidColorBrush>(button.GetVisualDescendants()
                .OfType<ContentPresenter>().Single(presenter => presenter.Name == "PART_ContentPresenter").Background).Color;

            void Match(string label, Control control, JsonElement expected)
            {
                var rect = new Rect(control.TranslatePoint(default, shell)!.Value, control.Bounds.Size);
                Compare("x", rect.X); Compare("y", rect.Y); Compare("width", rect.Width); Compare("height", rect.Height);
                void Compare(string coordinate, double actual)
                {
                    var reference = expected.GetProperty(coordinate).GetDouble();
                    if (Math.Abs(actual - reference) > .05) differences.Add($"{label}.{coordinate}: {actual} vs {reference}");
                }
            }
        }
        finally { window.Close(); }
    }
}
