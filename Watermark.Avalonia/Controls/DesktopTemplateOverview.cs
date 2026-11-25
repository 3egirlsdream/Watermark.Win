using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopTemplateOverview : Border
{
    private const string EmptyTitle = "未选择模板";
    private readonly TextBlock title = Text(EmptyTitle, 15, 18.75, "#182131", 760);
    private readonly TextBlock hint = Text("导入图片并选择模板后，在这里调整画布、画幅和图层。", 12, 18.6, "#64748B");
    private readonly Panel actions;

    public DesktopTemplateOverview(Panel actions)
    {
        this.actions = actions;
        UseLayoutRounding = false;
        Background = Brush("#F7F8FA");
        BorderBrush = Brush("#1A1F2937");
        BorderThickness = new Thickness(1, 0, 0, 0);
        ClipToBounds = true;

        var eyebrow = Text("TEMPLATE", 11, 16.5, "#7B8492", 760);
        title.Margin = new Thickness(0, 3, 0, 0);
        hint.Margin = new Thickness(0, 10, 0, 0);
        hint.TextWrapping = TextWrapping.Wrap;
        actions.Margin = new Thickness(0, 12, 0, 0);
        var card = new Border
        {
            Background = Brushes.White, BorderBrush = Brush("#2964748B"), BorderThickness = new Thickness(1),
            Margin = new Thickness(14), Padding = new Thickness(12), CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Children = { eyebrow, title, hint, actions } }
        };
        Child = new ScrollViewer
        {
            Content = card, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Id(this, "template-overview");
        Id(card, "template-overview-card");
        Id(eyebrow, "template-overview-label");
        Id(title, "template-overview-title");
        Id(hint, "template-overview-hint");
        Present(null, false);
    }

    public void Present(string? templateName, bool showActions)
    {
        title.Text = templateName ?? EmptyTitle;
        hint.IsVisible = !showActions;
        actions.IsVisible = showActions;
    }
}
