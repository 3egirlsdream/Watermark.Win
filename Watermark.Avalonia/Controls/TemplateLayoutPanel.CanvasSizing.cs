using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateLayoutPanel
{
    private void AddDesktopCanvasSizing(WMCanvas canvas)
    {
        var sizing = canvas.CanvasSizing;
        var current = CurrentContext();
        var syncing = false;
        string Ratio() => FormattableString.Invariant($"{sizing.ReferenceWidth}:{sizing.ReferenceHeight}");
        var width = CreateCanvasSizingField("宽度（像素）", sizing.ReferenceWidth.ToString(CultureInfo.InvariantCulture));
        var height = CreateCanvasSizingField("高度（像素）", sizing.ReferenceHeight.ToString(CultureInfo.InvariantCulture));
        var ratio = CreateCanvasSizingField("画布比例", Ratio(), "例如 3:2");
        var ratioError = new TextBlock { IsVisible = false, FontSize = 10, Foreground = Brush("#BA3346"), TextWrapping = TextWrapping.Wrap };
        ratio.View.Children.Add(ratioError);
        var dimensions = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, UseLayoutRounding = false };
        dimensions.Children.Add(width.View);
        Grid.SetColumn(height.View, 1);
        dimensions.Children.Add(height.View);
        AddField(dimensions, "尺寸");
        AddField(ratio.View, "画布比例");
        inputErrors.Add(ratioError);

        void PresentRatio()
        {
            ratio.Input.Text = Ratio();
            ratioError.IsVisible = false;
        }

        BindDimension(width.Input, "修改画布宽度", () => sizing.ReferenceWidth, value => sizing.ReferenceWidth = value);
        BindDimension(height.Input, "修改画布高度", () => sizing.ReferenceHeight, value => sizing.ReferenceHeight = value);
        inputCommits.Add(CommitRatio);
        ratio.Input.LostFocus += (_, _) => CommitRatio();
        ratio.Input.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (!current()) return;
            if (args.Key == Key.Enter) CommitRatio();
            else if (args.Key == Key.Escape) PresentRatio();
            else return;
            args.Handled = true;
        }, RoutingStrategies.Tunnel);

        void BindDimension(TextBox input, string label, Func<int> get, Action<int> set)
        {
            var editing = false;
            void Finish()
            {
                if (editing)
                {
                    editing = false;
                    EndNumber();
                }
                if (current()) input.Text = get().ToString(CultureInfo.InvariantCulture);
            }

            input.PropertyChanged += (_, args) =>
            {
                if (args.Property != TextBox.TextProperty || syncing || !current() || !input.IsEffectivelyEnabled
                    || !int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return;
                var next = Math.Max(1, parsed);
                if (next == get()) return;
                if (!editing)
                {
                    if (editor?.IsTransactionActive != false) return;
                    BeginNumber(label, WMTemplateChangeKind.Canvas);
                    if (!ownsTransaction) return;
                    editing = true;
                }
                Write(label, () => set(next), WMTemplateChangeKind.Canvas);
                PresentRatio();
            };
            inputCommits.Add(Finish);
            input.LostFocus += (_, _) => Finish();
            input.AddHandler(InputElement.KeyDownEvent, (_, args) =>
            {
                if (!current()) return;
                switch (args.Key)
                {
                    case Key.Up:
                    case Key.Down:
                        var next = Math.Clamp((long)get() + (args.Key == Key.Up ? 1 : -1), 1, int.MaxValue);
                        input.Text = next.ToString(CultureInfo.InvariantCulture);
                        break;
                    case Key.Enter:
                        Finish();
                        break;
                    case Key.Escape:
                        if (editing)
                        {
                            editing = false;
                            EndNumber(cancel: true);
                        }
                        if (current()) input.Text = get().ToString(CultureInfo.InvariantCulture);
                        break;
                    default:
                        return;
                }
                args.Handled = true;
            }, RoutingStrategies.Tunnel);
        }

        void CommitRatio()
        {
            if (!current()) return;
            if (ratio.Input.Text == Ratio())
            {
                ratioError.IsVisible = false;
                return;
            }
            var parsed = WMAspectRatio.Parse(ratio.Input.Text);
            if (parsed is null)
            {
                ratioError.Text = "画布比例请使用正数，例如 3:2。";
                ratioError.IsVisible = true;
                return;
            }
            Write("修改画布比例", () =>
            {
                sizing.SetRatio(parsed.Width, parsed.Height);
                WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
            }, WMTemplateChangeKind.Canvas);
            syncing = true;
            try
            {
                width.Input.Text = sizing.ReferenceWidth.ToString(CultureInfo.InvariantCulture);
                height.Input.Text = sizing.ReferenceHeight.ToString(CultureInfo.InvariantCulture);
                PresentRatio();
            }
            finally { syncing = false; }
        }
    }

    private static (StackPanel View, TextBox Input) CreateCanvasSizingField(string label, string value, string? placeholder = null)
    {
        var caption = DesktopColorTypography.Text(label, 10, 15, "#657284", 700);
        caption.Height = 15;
        var input = new TextBox
        {
            Text = value, Watermark = placeholder, FontFamily = DesktopColorTypography.Family,
            FontSize = 12, LineHeight = 18, Height = 28, MinHeight = 0, MinWidth = 0,
            Padding = new Thickness(7, 0), BorderThickness = default,
            VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "desktop-canvas-size-input" }
        };
        AutomationProperties.SetName(input, label);
        var surface = new Border { Child = input, Height = 30, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
            Classes = { "desktop-canvas-size-field" } };
        return (new StackPanel { UseLayoutRounding = false, Spacing = 5, Children = { caption, surface } }, input);
    }
}
