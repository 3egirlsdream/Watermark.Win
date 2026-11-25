using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class DesktopStartupUpdateWindow : Window
{
    public DesktopStartupUpdateWindow(string version, string releaseNotes)
    {
        Title = "软件更新";
        Width = 300;
        Height = 390;
        NativeDialogs.ConfigureClientOverlay(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Microsoft YaHei UI, sans-serif");
        FontSize = 12;

        var caption = new Grid { Background = Brushes.Transparent };
        caption.Children.Add(Text(Title, HorizontalAlignment.Center));
        caption.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(args);
        };
        var minimize = Command("最小化", new PhosphorIcon("x") { Width = 10, Height = 10 }, 30, Brushes.Transparent);
        minimize.HorizontalAlignment = HorizontalAlignment.Right;
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        var header = new Grid { Children = { caption, minimize } };

        var heading = Text($"有新版本V{version}可以下载", HorizontalAlignment.Left);
        heading.Foreground = new SolidColorBrush(Color.Parse("#D3D3D3"));
        heading.Margin = new Thickness(5, 0);
        AutomationProperties.SetAutomationId(heading, "startup-update-version");

        var notes = Notes(releaseNotes);
        var commandBackground = new SolidColorBrush(Color.Parse("#E3E3E3"));
        var accept = Command("好的", "好  的", 47.3, commandBackground);
        var defer = Command("下次再说", "下次再说", 57.1, commandBackground);
        accept.Click += (_, _) => Close(true);
        defer.Click += (_, _) => Close(false);
        defer.IsCancel = true;
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(10, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { accept, defer }
        };
        var content = new Grid
        {
            RowDefinitions = new RowDefinitions("30,30,270,40"),
            Children = { header, heading, notes, footer }
        };
        Grid.SetRow(heading, 1);
        Grid.SetRow(notes, 2);
        Grid.SetRow(footer, 3);
        var surface = new Border
        {
            Margin = new Thickness(10), Background = Brushes.White, CornerRadius = new CornerRadius(5),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 10, OffsetY = 1, Color = Color.FromArgb(51, 0, 0, 0) }),
            Child = content
        };
        AutomationProperties.SetAutomationId(surface, "startup-update-frame");
        Content = surface;
    }

    private static Border Notes(string releaseNotes)
    {
        var copy = Text(releaseNotes, HorizontalAlignment.Stretch);
        copy.VerticalAlignment = VerticalAlignment.Top;
        copy.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(copy, "startup-update-notes");
        var scroll = new ScrollViewer
        {
            Content = copy, Padding = default, Height = 260, AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "startup-update-scroll");
        scroll.Styles.Add(new Style(selector => selector.OfType<ScrollBar>().Class(":vertical"))
        {
            Setters = { new Setter(WidthProperty, 17d), new Setter(MinWidthProperty, 17d) }
        });
        scroll.Styles.Add(new Style(selector => selector.OfType<ScrollBar>().Template().OfType<Rectangle>().Name("TrackRect"))
        {
            Setters = { new Setter(Shape.FillProperty, new SolidColorBrush(Color.Parse("#F0F0F0"))) }
        });
        scroll.Styles.Add(new Style(selector => selector.OfType<ScrollBar>().Template().OfType<Thumb>())
        {
            Setters =
            {
                new Setter(BackgroundProperty, new SolidColorBrush(Color.Parse("#CDCDCD"))),
                new Setter(TemplatedControl.CornerRadiusProperty, default(CornerRadius)),
                new Setter(WidthProperty, 17d),
                new Setter(RenderTransformProperty, null)
            }
        });
        return new Border
        {
            Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.Parse("#E3E3E3")),
            BorderThickness = new Thickness(0, 1), Padding = new Thickness(15, 5),
            VerticalAlignment = VerticalAlignment.Top, Height = 272, Child = scroll
        };
    }

    private static TextBlock Text(string value, HorizontalAlignment alignment) => new()
    {
        Text = value, FontSize = 12, LineHeight = 15.24, Foreground = Brushes.Black,
        HorizontalAlignment = alignment, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button Command(string name, object content, double width, IBrush background)
    {
        var button = new Button
        {
            Content = content, Width = width, Height = 30, MinWidth = 0, MinHeight = 0, Padding = default,
            FontSize = 12, CornerRadius = default, BorderThickness = default, Background = background, Foreground = Brushes.Black,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "desktop-confirm-action" }
        };
        AutomationProperties.SetName(button, name);
        return button;
    }
}
