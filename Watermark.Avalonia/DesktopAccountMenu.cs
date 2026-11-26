using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public enum DesktopAccountAction { Login, Register, Membership, SignOut }

/// <summary>Desktop account card from WMDesktopAppToolbar; mobile keeps its own profile page.</summary>
public sealed class DesktopAccountMenu : UserControl, IAsyncDisposable
{
    private static readonly IBrush Primary = new SolidColorBrush(Color.Parse("#4318FF"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#DE000000"));
    private static readonly IBrush ToolbarInk = new SolidColorBrush(Color.Parse("#334155"));
    private readonly NativeMarketImageCache avatars;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> loads = [];
    private readonly Image triggerImage = new() { Stretch = Stretch.UniformToFill };
    private readonly Image cardImage = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock triggerInitial = Copy("", 16, Brushes.White);
    private readonly TextBlock cardInitial = Copy("", 16, Brushes.White);
    private readonly Border triggerAvatar;
    private readonly Border cardAvatar;
    private readonly Popup popup;
    private readonly StackPanel rows = new();
    private WMAccountState state = new(false, null, "", null, null, false, 0, null);
    private string? avatarUrl, avatarUser;
    private long version, avatarVersion;
    private bool disposed;
    private Task? disposal;
    public Button Trigger { get; }
    public Border Card { get; }
    public bool IsOpen => popup.IsOpen;
    public Task PendingAvatar { get; private set; } = Task.CompletedTask;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Func<DesktopAccountAction, WMAccountState, Task>? Execute { get; set; }

    public DesktopAccountMenu(Func<string, CancellationToken, Task<Bitmap?>>? avatarLoader = null)
    {
        FontFamily = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        avatars = new(avatarLoader, maximumBytes: 4 * 1024 * 1024, decodeWidth: 96, maximumCachedPreviews: 1);
        triggerAvatar = Avatar(26, triggerImage, triggerInitial);
        cardAvatar = Avatar(48, cardImage, cardInitial);
        Trigger = new Button { Padding = default, CornerRadius = new(7),
            FontSize = 12, FontWeight = FontWeight.Medium, Foreground = ToolbarInk, Background = Brushes.Transparent, BorderThickness = new(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Classes = { "tool" } };
        AutomationProperties.SetAutomationId(Trigger, "desktop-account-trigger");
        Card = new Border { MinWidth = 280, Background = Brushes.White, CornerRadius = new(4), Child = rows, Focusable = true,
            BoxShadow = new(new BoxShadow { OffsetY = 5, Blur = 10, Color = Color.Parse("#55000000") }) };
        AutomationProperties.SetAutomationId(Card, "desktop-account-card");
        KeyboardNavigation.SetTabNavigation(Card, KeyboardNavigationMode.Cycle);
        // Give the shadow room inside the popup's native surface rather than
        // clipping it at the card edge. Offsets keep the card aligned to its trigger.
        popup = new Popup { PlacementTarget = Trigger, Placement = PlacementMode.BottomEdgeAlignedRight,
            HorizontalOffset = 12, VerticalOffset = -12,
            IsLightDismissEnabled = true, WindowManagerAddShadowHint = false, Child = new Border { Padding = new(12), Child = Card } };
        Content = new Grid { Children = { Trigger, popup } };
        Trigger.Click += (_, _) => { if (!disposed) { if (IsOpen) Close(); else Open(); } };
        popup.Opened += (_, _) => Card.Focus();
        Card.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            // Set keyboard focus before the native popup restores its owner's focus.
            Trigger.Focus(NavigationMethod.Directional);
            Close();
        };
        Refresh(state);
    }

    public void Open()
    {
        if (disposed) return;
        TextElement.SetFontFamily(Card, FontFamily);
        if (TopLevel.GetTopLevel(this) is { } owner) Card.MaxWidth = Math.Max(280, owner.ClientSize.Width - 24);
        popup.IsOpen = true;
    }
    public void Close() => popup.IsOpen = false;

    public void Refresh(WMAccountState next)
    {
        if (disposed) return;
        var restoreFocus = IsOpen && Card.IsKeyboardFocusWithin;
        var changed = state != next;
        state = next;
        if (changed) version++;
        triggerInitial.Text = cardInitial.Text = StringInfo.GetNextTextElement(next.DisplayName ?? "");
        Trigger.Classes.Set("workspace-toolbar-button", !next.IsAuthenticated);
        Trigger.Width = Trigger.MinWidth = next.IsAuthenticated ? 26 : 50;
        Trigger.Height = Trigger.MinHeight = next.IsAuthenticated ? 26 : 28;
        Trigger.Content = next.IsAuthenticated ? triggerAvatar
            : new TextBlock
            {
                Text = "登录", FontSize = 12, FontWeight = FontWeight.Medium, Foreground = ToolbarInk,
                Width = 24, Height = 16, LineHeight = 16, TextAlignment = TextAlignment.Center,
                // The original inline content box is 25.125 DIP around the 24 DIP text range.
                Margin = new Thickness(1.09375, 0, .03125, 0)
            };
        AutomationProperties.SetName(Trigger, next.IsAuthenticated ? "账户 " + next.DisplayName : "登录");
        // Reuse the image controls before disposing a replaced cache entry.
        if (cardAvatar.Parent is Border previousAvatar) previousAvatar.Child = null;
        rows.Children.Clear();
        if (next.IsAuthenticated)
        {
            var identity = new Grid { ColumnDefinitions = new("40,*,22"), ColumnSpacing = 16, Margin = new(16, 8), MinHeight = 62 };
            identity.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new(20), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
                Child = cardAvatar });
            var title = Copy(next.DisplayName ?? "", 16, Ink); title.LineHeight = 19.2;
            var subtitle = Copy(next.UserName ?? "", 14, new SolidColorBrush(Color.Parse("#99000000"))); subtitle.LineHeight = 16.8;
            var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } };
            Grid.SetColumn(copy, 1); identity.Children.Add(copy);
            var badge = new DesktopAccountBadge(next.IsVip ? "Vip" : "Expired", 22); Grid.SetColumn(badge, 2); identity.Children.Add(badge);
            rows.Children.Add(identity);
            rows.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.Parse("#1F000000")) });
            var coin = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, MinHeight = 22.8,
                Children = { Copy("硬币：", 15.2, Ink, FontWeight.Light), new DesktopAccountBadge("Coin", 20), Copy(next.Coins.ToString(CultureInfo.CurrentCulture), 15.2, Ink, FontWeight.Light) } };
            var vip = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10, Margin = new(0, 6, 0, 0) };
            vip.Children.Add(Copy(next.IsVip && next.ExpiresAt.HasValue ? "会员到期时间：" + next.ExpiresAt.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "会员已过期", 12.8, Ink, FontWeight.Light));
            var renew = Action(next.IsVip ? "续费会员" : "开通会员", DesktopAccountAction.Membership, primary: true, small: true); Grid.SetColumn(renew, 1); vip.Children.Add(renew);
            rows.Children.Add(new StackPanel { Margin = new(16, 8, 16, 4), Children = { coin, vip } });
            rows.Children.Add(Footer(Action("退出登录", DesktopAccountAction.SignOut)));
        }
        else rows.Children.Add(Footer(Action("开通会员", DesktopAccountAction.Membership, primary: true), Action("登录", DesktopAccountAction.Login, colored: true), Action("注册", DesktopAccountAction.Register)));
        if (restoreFocus) Card.Focus();
        var url = next.IsAuthenticated && !string.IsNullOrWhiteSpace(next.AvatarUrl) ? next.AvatarUrl : null;
        var user = next.IsAuthenticated ? next.UserId : null;
        var retry = url is not null && url == avatarUrl && user == avatarUser && triggerImage.Source is null && PendingAvatar.IsCompleted;
        if (url != avatarUrl || user != avatarUser || retry)
        {
            triggerImage.Source = cardImage.Source = null; triggerInitial.IsVisible = cardInitial.IsVisible = true;
            cardAvatar.Background = Primary;
            avatars.Clear(); avatarUrl = url; avatarUser = user;
            PendingAvatar = LoadAvatarAsync(url, ++avatarVersion); loads.Add(PendingAvatar); _ = Observe(PendingAvatar);
        }
    }

    private async Task LoadAvatarAsync(string? url, long generation)
    {
        if (url is null) return;
        try
        {
            var bitmap = await avatars.GetAsync(url, lifetime.Token);
            if (disposed || generation != avatarVersion) return;
            triggerImage.Source = cardImage.Source = bitmap;
            cardAvatar.Background = bitmap is null ? Primary : Brushes.Transparent;
            triggerInitial.IsVisible = cardInitial.IsVisible = bitmap is null;
        }
        catch { /* The original initial remains available when an avatar fails. */ }
    }
    private async Task Observe(Task operation) { try { await operation; } finally { loads.Remove(operation); } }
    private Button Action(string label, DesktopAccountAction action, bool primary = false, bool small = false, bool colored = false)
    {
        var current = version; var snapshot = state;
        var caption = Copy(label, small ? 12 : 14, primary ? Brushes.White : colored ? Primary : Ink, FontWeight.Medium);
        caption.LetterSpacing = caption.FontSize * .0892857143;
        var button = new Button { Content = caption, Height = small ? 28 : 36, MinHeight = small ? 28 : 36,
            MinWidth = 64, Padding = new(small ? 12.444444 : 8, 0), CornerRadius = new(4),
            FontSize = small ? 12 : 14, FontWeight = FontWeight.Medium,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? Primary : Brushes.Transparent, Foreground = primary ? Brushes.White : colored ? Primary : Ink,
            BorderThickness = new(0), Classes = { "tool" } };
        AutomationProperties.SetName(button, label);
        if (!primary)
        {
            caption.Opacity = .62;
            void UpdateOpacity() => caption.Opacity = button.IsPointerOver || button.IsKeyboardFocusWithin ? 1 : .62;
            button.PointerEntered += (_, _) => UpdateOpacity(); button.PointerExited += (_, _) => UpdateOpacity();
            button.GotFocus += (_, _) => UpdateOpacity(); button.LostFocus += (_, _) => UpdateOpacity();
        }
        button.Click += (_, _) =>
        {
            if (disposed || !IsOpen || current != version || !PendingAction.IsCompleted) return;
            Close(); Trigger.Focus();
            PendingAction = Execute?.Invoke(action, snapshot) ?? Task.CompletedTask;
        };
        return button;
    }
    private static StackPanel Footer(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new(8) };
        foreach (var button in buttons) panel.Children.Add(button); return panel;
    }
    private static TextBlock Copy(string text, double size, IBrush color, FontWeight? weight = null) => new() {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight ?? FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private static Border Avatar(double size, Image image, TextBlock initial) => new() {
        Width = size, Height = size, CornerRadius = new(size / 2), ClipToBounds = true, Background = Primary,
        VerticalAlignment = VerticalAlignment.Center, Child = new Grid { Children = { image, new Border { Child = initial, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } } };

    public ValueTask DisposeAsync() => new(disposal ??= DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed = true; version++; Close(); lifetime.Cancel();
        Trigger.ContextMenu?.Close();
        triggerImage.Source = cardImage.Source = null; avatars.Dispose();
        await Task.WhenAll(loads.ToArray()); lifetime.Dispose(); Execute = null;
    }
}

/// <summary>Reuses the original product marks, including their nonzero SVG winding.</summary>
public sealed class DesktopAccountBadge : Control
{
    private static readonly Dictionary<string, (Geometry Shape, IBrush Fill)[]> Assets = new() {
        ["Vip"] = Read("Vip"), ["Expired"] = Read("Expired"), ["Coin"] = Read("Coin") };
    private readonly (Geometry Shape, IBrush Fill)[] paths;
    public string Kind { get; }
    public DesktopAccountBadge(string kind, double size) { Kind = kind; paths = Assets[kind]; Width = Height = size; VerticalAlignment = VerticalAlignment.Center; }
    private static (Geometry, IBrush)[] Read(string name)
    {
        using var stream = typeof(DesktopAccountBadge).Assembly.GetManifestResourceStream("Account." + name + ".svg")!;
        return XDocument.Load(stream).Root!.Elements().Select(path => ((Geometry)new PathGeometry { Figures = PathFigures.Parse((string)path.Attribute("d")!), FillRule = FillRule.NonZero }, (IBrush)new SolidColorBrush(Color.Parse((string)path.Attribute("fill")!)))).ToArray();
    }
    public override void Render(DrawingContext context)
    {
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 1024, Bounds.Height / 1024)))
            foreach (var (shape, fill) in paths) context.DrawGeometry(fill, null, shape);
    }
}
