using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.MobileUI;

internal static class MobileApplicationForms
{
    public static Button Action(string name, string label, IBrush? background = null, IBrush? foreground = null)
    {
        var text = MobileVisuals.Text(label, 14.5, foreground, FontWeight.SemiBold);
        var button = MobileVisuals.Button(name, text);
        button.Classes.Remove("tool");
        button.Background = background ?? Brushes.Transparent;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return MobileMotion.SurfaceButton(button);
    }

    public static Grid Header(MobilePageNavigator shell, string title, string kicker)
    {
        var row = new Grid { ColumnDefinitions = new("44,*"), ColumnSpacing = 12 };
        var backCircle = Gallery.MobileGalleryUi.FrostedSurface(
            MobileVisuals.Icon("caret-left", 19),
            new CornerRadius(19),
            Watermark.Avalonia.Controls.FrostedGlassTone.Button,
            Watermark.Avalonia.Controls.FrostedShadowLevel.Button,
            liveBlur: false,
            blurSigma: 14);
        backCircle.Width = 38;
        backCircle.Height = 38;
        backCircle.HorizontalAlignment = HorizontalAlignment.Center;
        backCircle.VerticalAlignment = VerticalAlignment.Center;
        var back = MobileMotion.CapsuleButton(MobileVisuals.Button("返回上一页", backCircle));
        back.Width = back.Height = back.MinWidth = back.MinHeight = 44;
        back.Padding = new(0);
        back.ClipToBounds = false;
        back.Click += async (_, _) => await shell.BackAsync();
        row.Children.Add(back);

        var titles = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(kicker))
            titles.Children.Add(MobileVisuals.Text(kicker, 11.5, MobileVisuals.PrimaryText, FontWeight.SemiBold));
        titles.Children.Add(MobileVisuals.Text(title, 24, weight: FontWeight.Bold));
        Grid.SetColumn(titles, 1);
        row.Children.Add(titles);
        return row;
    }

    public static Border Card(Control content, double radius = 16)
    {
        var border = new Border
        {
            Child = content,
            BorderThickness = new(0),
            CornerRadius = new(radius),
            BoxShadow = Gallery.MobileGalleryUi.AppleCardShadow,
            ClipToBounds = false
        };
        MobileVisuals.BindToken(border, Border.BackgroundProperty, "SurfaceBrush");
        return border;
    }

    public static MobileConfirmation Confirm(MobilePageNavigator shell, string title, string message, string yes = "确定") =>
        new(shell, title, message, yes);

    public static void RestoreFocus(Control page, MobilePageNavigator shell, CancellationToken lifetime) => Dispatcher.UIThread.Post(() =>
    {
        if (lifetime.IsCancellationRequested || TopLevel.GetTopLevel(page) is not { } top || !ReferenceEquals(shell.CurrentPage, page) || shell.Dialogs.Count > 0 || !page.IsEffectivelyEnabled) return;
        var focused = top.FocusManager?.GetFocusedElement() as Control;
        if (focused is null || !ReferenceEquals(focused, page) && !focused.GetVisualAncestors().Contains(page)) page.Focus();
    }, DispatcherPriority.Loaded);
}

internal sealed class MobileConfirmation : IDisposable
{
    private readonly MobileDialog<bool> dialog;
    public Task<bool> Result => dialog.Result;

    public MobileConfirmation(MobilePageNavigator shell, string title, string message, string yes)
    {
        var destructive = yes.Contains("删除", StringComparison.Ordinal) || yes.Contains("撤回", StringComparison.Ordinal);
        var heading = MobileVisuals.Text(title, 17, weight: FontWeight.SemiBold);
        heading.TextWrapping = TextWrapping.Wrap;
        heading.TextAlignment = TextAlignment.Center;
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var copy = MobileVisuals.Text(message, 13.5, MobileVisuals.Secondary);
        copy.TextWrapping = TextWrapping.Wrap;
        copy.LineHeight = 19.5;
        copy.TextAlignment = TextAlignment.Center;
        copy.HorizontalAlignment = HorizontalAlignment.Center;
        var content = new StackPanel { Margin = new Thickness(20, 22, 20, 18), Spacing = 7, Children = { heading, copy } };

        var hDivider = new Border { Height = 0.8, IsHitTestVisible = false };
        hDivider.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkspaceDividerBrush"));
        var vDivider = new Border { Width = 0.8, IsHitTestVisible = false };
        vDivider.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkspaceDividerBrush"));

        var no = MobileMotion.RowButton(MobileVisuals.Button("取消", MobileVisuals.Text("取消", 16, MobileVisuals.Secondary, FontWeight.Normal)));
        var confirm = MobileMotion.RowButton(MobileVisuals.Button(yes, MobileVisuals.Text(yes, 16, destructive ? MobileVisuals.Red : MobileVisuals.PrimaryText, FontWeight.SemiBold)));
        no.HorizontalContentAlignment = confirm.HorizontalContentAlignment = HorizontalAlignment.Center;
        no.MinHeight = confirm.MinHeight = 48;
        no.CornerRadius = confirm.CornerRadius = new(0);

        var actions = new Grid { ColumnDefinitions = new("*,Auto,*") };
        actions.Children.Add(no);
        Grid.SetColumn(vDivider, 1); actions.Children.Add(vDivider);
        Grid.SetColumn(confirm, 2); actions.Children.Add(confirm);
        var body = new StackPanel { Children = { content, hDivider, actions } };

        var surface = shell.Dialogs.TryFindResource("SurfaceElevatedBrush", out var found) && found is IBrush bg ? bg : MobileVisuals.Surface;
        dialog = shell.Dialogs.Show<bool>(body, bottomSheet: false, appearance: new(new(24), surface, MaximumWidth: 304) { ShowGrabber = false });
        no.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
    }

    public void Dispose() => dialog.Close(false);
}
