using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public enum DesktopAccountAction { Login, Register, Membership, Refresh, ChangePassword, Settings, SignOut }

/// <summary>Desktop account card from WMDesktopAppToolbar; mobile keeps its own profile page.</summary>
public sealed class DesktopAccountMenu : UserControl, IAsyncDisposable
{
    private const double SignedInCardWidth = 344;
    private static readonly IBrush Primary = StudioTheme.Accent;
    private static readonly IBrush Ink = StudioTheme.InkPrimary;
    private static readonly IBrush ToolbarInk = StudioTheme.InkSecondary;

    // VIP obsidian & champagne-gold palette
    private static readonly IBrush VipCardBorder = StudioTheme.Brush("#DEC281");
    private static readonly BoxShadows VipCardShadow = BoxShadows.Parse("0 12 28 -4 #401A1205, 0 2 8 -1 #24B8892D");
    private static readonly IBrush VipHeroBackground = Linear(("#1D1A16", 0), ("#2B241A", 0.56), ("#181512", 1));
    private static readonly IBrush VipHeroSheen = new RadialGradientBrush
    {
        Center = new RelativePoint(0.92, 0.14, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.92, 0.14, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.78, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.95, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#36F2CB6B"), 0),
            new GradientStop(Color.Parse("#10F2CB6B"), 0.58),
            new GradientStop(Color.Parse("#00F2CB6B"), 1)
        }
    };
    private static readonly IBrush VipGoldShimmerLine = Horizontal(("#20D8A84E", 0), ("#B0F6DB91", 0.5), ("#20D8A84E", 1));
    private static readonly IBrush VipTopShimmerLine = Horizontal(("#00F5D68B", 0), ("#CCF7DE94", 0.5), ("#00F5D68B", 1));
    private static readonly IBrush VipGoldRing = Linear(("#FCE7AA", 0), ("#C98F2E", 0.52), ("#F6D98B", 1));
    private static readonly IBrush VipAvatarFallback = Linear(("#3B3021", 0), ("#1E1913", 1));
    private static readonly IBrush VipAvatarInitialInk = StudioTheme.Brush("#F7DC94");
    private static readonly BoxShadows VipAvatarGlow = BoxShadows.Parse("0 0 12 0 #4CE5B853");
    private static readonly IBrush VipHeroNameInk = StudioTheme.Brush("#FAF6EE");
    private static readonly IBrush VipHeroSubInk = StudioTheme.Brush("#BDB4A3");
    private static readonly IBrush VipBadgeSurface = StudioTheme.Brush("#2BF2CB51");
    private static readonly IBrush VipBadgeBorder = StudioTheme.Brush("#70F2CB51");
    private static readonly IBrush VipBadgeInk = StudioTheme.Brush("#FCE29B");
    private static readonly IBrush VipPanelBackground = Linear(("#FFFDF7", 0), ("#FAF0D8", 1));
    private static readonly IBrush VipPanelBorder = StudioTheme.Brush("#E5CE94");
    private static readonly IBrush VipDeepInk = StudioTheme.Brush("#4F3509");
    private static readonly IBrush VipMutedInk = StudioTheme.Brush("#7C5D28");
    private static readonly IBrush VipAccentInk = StudioTheme.Brush("#B67B1B");
    private static readonly IBrush VipChipBackground = StudioTheme.Brush("#1AC8922D");
    private static readonly IBrush VipChipBorder = StudioTheme.Brush("#2EB8892D");
    private static readonly IBrush VipChipInk = StudioTheme.Brush("#5E400E");
    private static readonly IBrush VipPanelDivider = StudioTheme.Brush("#24B8892D");
    private static readonly IBrush VipDaysPillBackground = StudioTheme.Brush("#EFE0B6");
    private static readonly IBrush VipDaysPillInk = StudioTheme.Brush("#6E4A0D");
    private static readonly IBrush VipExpiringPillBackground = StudioTheme.Brush("#FDE6CF");
    private static readonly IBrush VipExpiringPillInk = StudioTheme.Brush("#A8460A");
    private static readonly IBrush VipMetricBackground = StudioTheme.Brush("#FAF8F3");
    private static readonly IBrush VipMetricBorder = StudioTheme.Brush("#ECE4D3");
    private static readonly IBrush VipCoinWell = StudioTheme.Brush("#F4E9CE");
    private static readonly IBrush VipFooterBackground = StudioTheme.Brush("#FCFBF8");
    private static readonly IBrush VipFooterBorder = StudioTheme.Brush("#EFE9DC");

    // Standard (non-VIP / expired) palette
    private static readonly IBrush StandardHeaderBackground = Linear(("#F5F8FD", 0), ("#FFFFFF", 1));
    private static readonly IBrush StandardHeaderDivider = StudioTheme.Brush("#ECEEF2");
    private static readonly IBrush StandardAvatarRing = StudioTheme.Brush("#DCE3EE");
    private static readonly IBrush StandardBadgeSurface = StudioTheme.Brush("#EEF1F6");
    private static readonly IBrush StandardBadgeBorder = StudioTheme.Brush("#DDE3EC");
    private static readonly IBrush UpgradePanelBackground = Linear(("#F6F9FF", 0), ("#ECF3FF", 1));
    private static readonly IBrush UpgradePanelBorder = StudioTheme.Brush("#D2E1FA");
    private static readonly IBrush UpgradePanelDivider = StudioTheme.Brush("#182463D4");
    private static readonly IBrush UpgradeChipBackground = StudioTheme.Brush("#C8FFFFFF");
    private static readonly IBrush UpgradeChipBorder = StudioTheme.Brush("#D9E6FA");
    private static readonly IBrush StandardMetricBackground = StudioTheme.Brush("#F7F8FA");
    private static readonly IBrush StandardMetricBorder = StudioTheme.Brush("#E6E9EF");
    private static readonly IBrush StandardCoinWell = StudioTheme.Brush("#EDF0F5");
    private static readonly IBrush StandardFooterBackground = StudioTheme.Brush("#FAFBFC");

    private readonly NativeMarketImageCache avatars;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> loads = [];
    private readonly Image triggerImage = new() { Stretch = Stretch.UniformToFill };
    private readonly Image cardImage = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock triggerInitial = Copy("", 12.5, Brushes.White, FontWeight.SemiBold);
    private readonly TextBlock cardInitial = Copy("", 17, Brushes.White, FontWeight.SemiBold);
    private readonly Border triggerAvatar;
    private readonly Border triggerRing;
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
        FontFamily = StudioTheme.UiFont;
        avatars = new(avatarLoader, maximumBytes: 4 * 1024 * 1024, decodeWidth: 96, maximumCachedPreviews: 1);
        triggerAvatar = Avatar(26, triggerImage, triggerInitial);
        triggerRing = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = triggerAvatar
        };
        cardAvatar = Avatar(40, cardImage, cardInitial);
        Trigger = new Button
        {
            Padding = default,
            CornerRadius = StudioTheme.RadiusInteraction,
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            Foreground = ToolbarInk,
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "ghost", "compact" }
        };
        AutomationProperties.SetAutomationId(Trigger, "desktop-account-trigger");
        var clippedBody = new Border
        {
            CornerRadius = new CornerRadius(13),
            ClipToBounds = true,
            Child = rows
        };
        Card = new Border
        {
            MinWidth = 288,
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusXl,
            Child = clippedBody,
            Focusable = true,
            BoxShadow = StudioTheme.FloatingShadow
        };
        AutomationProperties.SetAutomationId(Card, "desktop-account-card");
        KeyboardNavigation.SetTabNavigation(Card, KeyboardNavigationMode.Cycle);
        // Give the shadow room inside the popup's native surface rather than
        // clipping it at the card edge. Offsets keep the card aligned to its trigger.
        popup = new Popup
        {
            PlacementTarget = Trigger,
            Placement = PlacementMode.BottomEdgeAlignedRight,
            HorizontalOffset = 12,
            VerticalOffset = -12,
            IsLightDismissEnabled = true,
            WindowManagerAddShadowHint = false,
            Child = new Border { Padding = new(12), Child = Card }
        };
        Content = new Grid { Children = { Trigger, popup } };
        Trigger.Click += (_, _) =>
        {
            if (disposed) return;
            if (!state.IsAuthenticated)
                ExecuteAction(DesktopAccountAction.Login, state);
            else if (IsOpen)
                Close();
            else
                Open();
        };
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
        if (TopLevel.GetTopLevel(this) is { } owner)
            Card.MaxWidth = Math.Max(280, owner.ClientSize.Width - 24);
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
        Trigger.CornerRadius = next.IsAuthenticated ? new CornerRadius(13) : StudioTheme.RadiusInteraction;
        Trigger.Content = next.IsAuthenticated
            ? triggerRing
            : new TextBlock
            {
                Text = "登录",
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                Foreground = ToolbarInk,
                Width = 24,
                Height = 16,
                LineHeight = 16,
                TextAlignment = TextAlignment.Center,
                // The original inline content box is 25.125 DIP around the 24 DIP text range.
                Margin = new Thickness(1.09375, 0, .03125, 0)
            };
        AutomationProperties.SetName(Trigger, next.IsAuthenticated
            ? (next.IsVip ? "尊享会员账户 " : "账户 ") + next.DisplayName
            : "登录");

        ApplyTriggerTheme(next.IsAuthenticated && next.IsVip);
        Card.Width = next.IsAuthenticated ? SignedInCardWidth : double.NaN;
        Card.MinWidth = next.IsAuthenticated ? 300 : 288;
        Card.BorderBrush = next.IsAuthenticated && next.IsVip ? VipCardBorder : StudioTheme.Border;
        Card.BoxShadow = next.IsAuthenticated && next.IsVip ? VipCardShadow : StudioTheme.FloatingShadow;

        // Reuse the image controls before disposing a replaced cache entry.
        if (cardAvatar.Parent is Border previousAvatar) previousAvatar.Child = null;
        rows.Children.Clear();
        if (next.IsAuthenticated)
        {
            BuildSignedInCard(next);
        }
        else
        {
            rows.Children.Add(Footer(
                LegacyAction(next.IsVip ? "管理会员" : "开通会员", DesktopAccountAction.Membership, primary: true),
                LegacyAction("登录", DesktopAccountAction.Login, colored: true),
                LegacyAction("注册", DesktopAccountAction.Register)));
        }

        if (restoreFocus) Card.Focus();
        var url = next.IsAuthenticated && !string.IsNullOrWhiteSpace(next.AvatarUrl) ? next.AvatarUrl : null;
        var user = next.IsAuthenticated ? next.UserId : null;
        var retry = url is not null && url == avatarUrl && user == avatarUser && triggerImage.Source is null && PendingAvatar.IsCompleted;
        if (url != avatarUrl || user != avatarUser || retry)
        {
            triggerImage.Source = cardImage.Source = null;
            triggerInitial.IsVisible = cardInitial.IsVisible = true;
            ApplyAvatarFallbackTheme(next.IsAuthenticated && next.IsVip);
            avatars.Clear();
            avatarUrl = url;
            avatarUser = user;
            PendingAvatar = LoadAvatarAsync(url, ++avatarVersion);
            loads.Add(PendingAvatar);
            _ = Observe(PendingAvatar);
        }
        else if (cardImage.Source is null)
        {
            ApplyAvatarFallbackTheme(next.IsAuthenticated && next.IsVip);
        }
    }

    private void BuildSignedInCard(WMAccountState next)
    {
        var vip = next.IsVip;
        rows.Children.Add(vip ? BuildVipHero(next) : BuildStandardHeader(next));

        var body = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(14, 12, 14, 12)
        };
        body.Children.Add(vip ? BuildVipStatusPanel(next) : BuildUpgradePanel());
        body.Children.Add(BuildCoinsMetric(next));
        body.Children.Add(BuildQuickActions(vip));
        rows.Children.Add(body);
        rows.Children.Add(BuildSignedInFooter(vip));
    }

    private Control BuildVipHero(WMAccountState next)
    {
        var hero = new Grid
        {
            Background = VipHeroBackground,
            MinHeight = 84
        };
        AutomationProperties.SetAutomationId(hero, "desktop-account-vip-hero");

        // Ambient golden sheen + faint decorative crown watermark
        hero.Children.Add(new Border { Background = VipHeroSheen, IsHitTestVisible = false });
        hero.Children.Add(new Border
        {
            Height = 2,
            VerticalAlignment = VerticalAlignment.Top,
            Background = VipTopShimmerLine,
            IsHitTestVisible = false
        });
        var watermarkCrown = new PhosphorIcon("crown", "light")
        {
            Width = 68,
            Height = 68,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -4, -16),
            Opacity = 0.08,
            IsHitTestVisible = false
        };
        TextElement.SetForeground(watermarkCrown, VipBadgeInk);
        hero.Children.Add(watermarkCrown);

        // Golden double-halo avatar frame
        var avatarInnerGap = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(21),
            Padding = new Thickness(1),
            Background = StudioTheme.Brush("#1D1A16"),
            Child = cardAvatar
        };
        var avatarHalo = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(23),
            Padding = new Thickness(2),
            Background = VipGoldRing,
            BoxShadow = VipAvatarGlow,
            VerticalAlignment = VerticalAlignment.Center,
            Child = avatarInnerGap
        };

        var title = Copy(next.DisplayName ?? "", 15.5, VipHeroNameInk, FontWeight.SemiBold);
        title.LineHeight = 20;

        var vipBadge = new Border
        {
            Background = VipBadgeSurface,
            BorderBrush = VipBadgeBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(7, 2.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new DesktopAccountBadge("Vip", 13),
                    Copy("尊享会员", 10.5, VipBadgeInk, FontWeight.SemiBold)
                }
            }
        };

        var nameRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        nameRow.Children.Add(title);
        Grid.SetColumn(vipBadge, 1);
        nameRow.Children.Add(vipBadge);

        var copyStack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        copyStack.Children.Add(nameRow);
        if (!string.IsNullOrWhiteSpace(next.UserName))
        {
            var subtitle = Copy(next.UserName, 12, VipHeroSubInk);
            subtitle.LineHeight = 16;
            copyStack.Children.Add(subtitle);
        }

        var content = new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(16, 16, 16, 14)
        };
        content.Children.Add(avatarHalo);
        Grid.SetColumn(copyStack, 1);
        content.Children.Add(copyStack);
        hero.Children.Add(content);

        hero.Children.Add(new Border
        {
            Height = 1,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = VipGoldShimmerLine,
            IsHitTestVisible = false
        });
        return hero;
    }

    private Control BuildStandardHeader(WMAccountState next)
    {
        var avatarFrame = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(21),
            Padding = new Thickness(1),
            Background = StandardAvatarRing,
            VerticalAlignment = VerticalAlignment.Center,
            Child = cardAvatar
        };

        var title = Copy(next.DisplayName ?? "", 15.5, Ink, FontWeight.SemiBold);
        title.LineHeight = 20;

        var statusBadge = new Border
        {
            Background = StandardBadgeSurface,
            BorderBrush = StandardBadgeBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(7, 2.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new DesktopAccountBadge("Expired", 13),
                    Copy("普通用户", 10.5, StudioTheme.InkMuted, FontWeight.Medium)
                }
            }
        };

        var nameRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        nameRow.Children.Add(title);
        Grid.SetColumn(statusBadge, 1);
        nameRow.Children.Add(statusBadge);

        var copyStack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        copyStack.Children.Add(nameRow);
        if (!string.IsNullOrWhiteSpace(next.UserName))
        {
            var subtitle = Copy(next.UserName, 12, StudioTheme.InkSubtle);
            subtitle.LineHeight = 16;
            copyStack.Children.Add(subtitle);
        }

        var content = new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(16, 14)
        };
        content.Children.Add(avatarFrame);
        Grid.SetColumn(copyStack, 1);
        content.Children.Add(copyStack);

        return new Border
        {
            Background = StandardHeaderBackground,
            BorderBrush = StandardHeaderDivider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = content
        };
    }

    private Border BuildVipStatusPanel(WMAccountState next)
    {
        var crown = new PhosphorIcon("crown", "regular") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(crown, VipAccentInk);

        var headingRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        headingRow.Children.Add(crown);
        headingRow.Children.Add(Copy("尊享 VIP 权益", 13, VipDeepInk, FontWeight.SemiBold));

        if (FormatRemainingDays(next.ExpiresAt) is { } remaining)
        {
            headingRow.Children.Add(new Border
            {
                Background = remaining.ExpiringSoon ? VipExpiringPillBackground : VipDaysPillBackground,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(6.5, 1.5),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Copy(remaining.Label, 10, remaining.ExpiringSoon ? VipExpiringPillInk : VipDaysPillInk, FontWeight.SemiBold)
            });
        }

        var expiryCopy = next.ExpiresAt.HasValue
            ? "会员到期时间：" + next.ExpiresAt.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "尊享全部会员权益";

        var infoStack = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                headingRow,
                Copy(expiryCopy, 11.5, VipMutedInk)
            }
        };

        var renewButton = CardCtaButton("续费会员", DesktopAccountAction.Membership, "account-card-vip-cta");
        var topRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        topRow.Children.Add(infoStack);
        Grid.SetColumn(renewButton, 1);
        topRow.Children.Add(renewButton);

        return new Border
        {
            Background = VipPanelBackground,
            BorderBrush = VipPanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 11),
            Child = new StackPanel
            {
                Spacing = 9,
                Children =
                {
                    topRow,
                    new Border { Height = 1, Background = VipPanelDivider },
                    BuildPrivilegeChips(vip: true)
                }
            }
        };
    }

    private Border BuildUpgradePanel()
    {
        var crown = new PhosphorIcon("crown", "regular") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(crown, Primary);

        var headingRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                crown,
                Copy("会员已过期", 12.5, Ink, FontWeight.SemiBold)
            }
        };

        var infoStack = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                headingRow,
                Copy("开通解锁全部模板与高效批量能力", 11.5, StudioTheme.InkMuted)
            }
        };

        var openButton = CardCtaButton("开通会员", DesktopAccountAction.Membership, "account-card-primary");
        var topRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        topRow.Children.Add(infoStack);
        Grid.SetColumn(openButton, 1);
        topRow.Children.Add(openButton);

        return new Border
        {
            Background = UpgradePanelBackground,
            BorderBrush = UpgradePanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 11),
            Child = new StackPanel
            {
                Spacing = 9,
                Children =
                {
                    topRow,
                    new Border { Height = 1, Background = UpgradePanelDivider },
                    BuildPrivilegeChips(vip: false)
                }
            }
        };
    }

    private static Grid BuildPrivilegeChips(bool vip)
    {
        var grid = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        var items = new (string Icon, string Label)[]
        {
            ("cloud-arrow-down", "全部模板"),
            ("images", "批量工作台"),
            ("high-definition", "高清导出")
        };
        for (var i = 0; i < items.Length; i++)
        {
            var icon = new PhosphorIcon(items[i].Icon, "regular")
            {
                Width = 12,
                Height = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextElement.SetForeground(icon, vip ? VipAccentInk : Primary);
            var chip = new Border
            {
                Background = vip ? VipChipBackground : UpgradeChipBackground,
                BorderBrush = vip ? VipChipBorder : UpgradeChipBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 4),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 4,
                    Children =
                    {
                        icon,
                        Copy(items[i].Label, 10.5, vip ? VipChipInk : StudioTheme.InkSecondary, FontWeight.Medium)
                    }
                }
            };
            Grid.SetColumn(chip, i);
            grid.Children.Add(chip);
        }
        return grid;
    }

    private static Border BuildCoinsMetric(WMAccountState next)
    {
        var vip = next.IsVip;
        var coinWell = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = vip ? VipCoinWell : StandardCoinWell,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new DesktopAccountBadge("Coin", 28)
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var labelStack = new StackPanel
        {
            Spacing = 1,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Copy("硬币", 12.5, Ink, FontWeight.Medium),
                Copy("可用于市场模板兑换", 10.5, StudioTheme.InkSubtle)
            }
        };

        var value = Copy(next.Coins.ToString("N0", CultureInfo.InvariantCulture), 16, vip ? VipAccentInk : Ink, FontWeight.SemiBold);

        var row = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10 };
        row.Children.Add(coinWell);
        Grid.SetColumn(labelStack, 1);
        row.Children.Add(labelStack);
        Grid.SetColumn(value, 2);
        row.Children.Add(value);

        return new Border
        {
            Background = vip ? VipMetricBackground : StandardMetricBackground,
            BorderBrush = vip ? VipMetricBorder : StandardMetricBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 9),
            Child = row
        };
    }

    private Grid BuildQuickActions(bool vip)
    {
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
        var password = ShortcutButton("修改密码", "password", DesktopAccountAction.ChangePassword, vip);
        var settings = ShortcutButton("偏好设置", "gear", DesktopAccountAction.Settings, vip);
        grid.Children.Add(password);
        Grid.SetColumn(settings, 1);
        grid.Children.Add(settings);
        return grid;
    }

    private Border BuildSignedInFooter(bool vip)
    {
        var refresh = FooterButton("刷新状态", "刷新账户", "arrows-clockwise", DesktopAccountAction.Refresh, danger: false);
        var signOut = FooterButton("退出登录", "退出登录", "sign-out", DesktopAccountAction.SignOut, danger: true);

        var row = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
        row.Children.Add(refresh);
        Grid.SetColumn(signOut, 2);
        row.Children.Add(signOut);

        return new Border
        {
            Background = vip ? VipFooterBackground : StandardFooterBackground,
            BorderBrush = vip ? VipFooterBorder : StandardHeaderDivider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 7),
            Child = row
        };
    }

    private Button CardCtaButton(string label, DesktopAccountAction action, string styleClass)
    {
        var current = version;
        var snapshot = state;
        var caption = Copy(label, 12, styleClass == "account-card-vip-cta" ? StudioTheme.Brush("#2A1B05") : Brushes.White, FontWeight.SemiBold);
        var button = new Button
        {
            Content = caption,
            Height = 30,
            MinHeight = 30,
            MinWidth = 76,
            Padding = new Thickness(12, 0),
            CornerRadius = new CornerRadius(7),
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { styleClass }
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            if (disposed || !IsOpen || current != version) return;
            ExecuteAction(action, snapshot);
        };
        return button;
    }

    private Button ShortcutButton(string label, string iconName, DesktopAccountAction action, bool vip)
    {
        var current = version;
        var snapshot = state;
        var icon = new PhosphorIcon(iconName, "regular")
        {
            Width = 14,
            Height = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        var text = Copy(label, 12, vip ? StudioTheme.Brush("#463820") : StudioTheme.InkSecondary, FontWeight.Medium);
        TextElement.SetForeground(icon, vip ? VipAccentInk : StudioTheme.InkMuted);

        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 6,
                Children = { icon, text }
            },
            Height = 34,
            MinHeight = 34,
            Padding = new Thickness(10, 0),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "account-card-shortcut" }
        };
        if (vip) button.Classes.Add("vip-tone");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            if (disposed || !IsOpen || current != version) return;
            ExecuteAction(action, snapshot);
        };
        return button;
    }

    private Button FooterButton(string label, string accessibleName, string iconName, DesktopAccountAction action, bool danger)
    {
        var current = version;
        var snapshot = state;
        var icon = new PhosphorIcon(iconName, "regular")
        {
            Width = 14,
            Height = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 5,
                Children = { icon, text }
            },
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(8, 0),
            CornerRadius = new CornerRadius(6),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "account-card-footer" }
        };
        if (danger) button.Classes.Add("account-card-danger");
        AutomationProperties.SetName(button, accessibleName);
        button.Click += (_, _) =>
        {
            if (disposed || !IsOpen || current != version) return;
            ExecuteAction(action, snapshot);
        };
        return button;
    }

    private void ApplyTriggerTheme(bool vip)
    {
        if (vip)
        {
            triggerRing.Background = VipGoldRing;
            triggerRing.Padding = new Thickness(1.5);
            triggerAvatar.Width = triggerAvatar.Height = 23;
            triggerAvatar.CornerRadius = new CornerRadius(11.5);
        }
        else
        {
            triggerRing.Background = Brushes.Transparent;
            triggerRing.Padding = default;
            triggerAvatar.Width = triggerAvatar.Height = 26;
            triggerAvatar.CornerRadius = new CornerRadius(13);
        }
    }

    private void ApplyAvatarFallbackTheme(bool vip)
    {
        triggerAvatar.Background = cardAvatar.Background = vip ? VipAvatarFallback : Primary;
        triggerInitial.Foreground = cardInitial.Foreground = vip ? VipAvatarInitialInk : Brushes.White;
    }

    private static (string Label, bool ExpiringSoon)? FormatRemainingDays(DateTime? expiresAt)
    {
        if (!expiresAt.HasValue) return null;
        var days = (int)Math.Ceiling((expiresAt.Value.Date - DateTime.Today).TotalDays);
        if (days < 0) return null;
        if (days > 3650) return ("长期尊享", false);
        if (days == 0) return ("今日到期", true);
        if (days <= 7) return ($"仅剩 {days} 天", true);
        return ($"剩余 {days} 天", false);
    }

    private async Task LoadAvatarAsync(string? url, long generation)
    {
        if (url is null) return;
        try
        {
            var bitmap = await avatars.GetAsync(url, lifetime.Token);
            if (disposed || generation != avatarVersion) return;
            triggerImage.Source = cardImage.Source = bitmap;
            if (bitmap is null)
                ApplyAvatarFallbackTheme(state.IsAuthenticated && state.IsVip);
            else
                triggerAvatar.Background = cardAvatar.Background = Brushes.Transparent;
            triggerInitial.IsVisible = cardInitial.IsVisible = bitmap is null;
        }
        catch { /* The original initial remains available when an avatar fails. */ }
    }

    private async Task Observe(Task operation) { try { await operation; } finally { loads.Remove(operation); } }

    private Button LegacyAction(string label, DesktopAccountAction action, bool primary = false, bool colored = false)
    {
        var current = version;
        var snapshot = state;
        var caption = Copy(label, 14, primary ? Brushes.White : colored ? Primary : Ink, FontWeight.Medium);
        caption.LetterSpacing = caption.FontSize * .0892857143;
        var button = new Button
        {
            Content = caption,
            Height = 36,
            MinHeight = 36,
            MinWidth = 64,
            Padding = new(8, 0),
            CornerRadius = new(4),
            FontSize = 14,
            FontWeight = FontWeight.Medium,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? Primary : Brushes.Transparent,
            Foreground = primary ? Brushes.White : colored ? Primary : Ink,
            BorderThickness = new(0),
            Classes = { "tool" }
        };
        AutomationProperties.SetName(button, label);
        if (!primary)
        {
            caption.Opacity = .62;
            void UpdateOpacity() => caption.Opacity = button.IsPointerOver || button.IsKeyboardFocusWithin ? 1 : .62;
            button.PointerEntered += (_, _) => UpdateOpacity();
            button.PointerExited += (_, _) => UpdateOpacity();
            button.GotFocus += (_, _) => UpdateOpacity();
            button.LostFocus += (_, _) => UpdateOpacity();
        }
        button.Click += (_, _) =>
        {
            if (disposed || !IsOpen || current != version) return;
            ExecuteAction(action, snapshot);
        };
        return button;
    }

    private void ExecuteAction(DesktopAccountAction action, WMAccountState snapshot)
    {
        if (!PendingAction.IsCompleted) return;
        Close();
        Trigger.Focus();
        PendingAction = Execute?.Invoke(action, snapshot) ?? Task.CompletedTask;
    }

    private static StackPanel Footer(params Button[] buttons)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new(8)
        };
        foreach (var button in buttons) panel.Children.Add(button);
        return panel;
    }

    private static TextBlock Copy(string text, double size, IBrush color, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color,
        FontWeight = weight ?? FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static Border Avatar(double size, Image image, TextBlock initial) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new(size / 2),
        ClipToBounds = true,
        Background = Primary,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new Grid
        {
            Children =
            {
                image,
                new Border
                {
                    Child = initial,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        }
    };

    private static LinearGradientBrush Linear(params (string Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative)
        };
        foreach (var (hex, offset) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(hex), offset));
        return brush;
    }

    private static LinearGradientBrush Horizontal(params (string Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative)
        };
        foreach (var (hex, offset) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(hex), offset));
        return brush;
    }

    public ValueTask DisposeAsync() => new(disposal ??= DisposeCoreAsync());

    private async Task DisposeCoreAsync()
    {
        disposed = true;
        version++;
        Close();
        lifetime.Cancel();
        Trigger.ContextMenu?.Close();
        triggerImage.Source = cardImage.Source = null;
        avatars.Dispose();
        await Task.WhenAll(loads.ToArray());
        lifetime.Dispose();
        Execute = null;
    }
}

/// <summary>Reuses the original product marks, including their nonzero SVG winding.</summary>
public sealed class DesktopAccountBadge : Control
{
    private static readonly Dictionary<string, (Geometry Shape, IBrush Fill)[]> Assets = new()
    {
        ["Vip"] = Read("Vip"),
        ["Expired"] = Read("Expired"),
        ["Coin"] = Read("Coin")
    };
    private readonly (Geometry Shape, IBrush Fill)[] paths;
    public string Kind { get; }

    public DesktopAccountBadge(string kind, double size)
    {
        Kind = kind;
        paths = Assets[kind];
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
    }

    private static (Geometry, IBrush)[] Read(string name)
    {
        using var stream = typeof(DesktopAccountBadge).Assembly.GetManifestResourceStream("Account." + name + ".svg")!;
        return XDocument.Load(stream).Root!.Elements()
            .Select(path => (
                (Geometry)new PathGeometry { Figures = PathFigures.Parse((string)path.Attribute("d")!), FillRule = FillRule.NonZero },
                (IBrush)new SolidColorBrush(Color.Parse((string)path.Attribute("fill")!))))
            .ToArray();
    }

    public override void Render(DrawingContext context)
    {
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 1024, Bounds.Height / 1024)))
            foreach (var (shape, fill) in paths)
                context.DrawGeometry(fill, null, shape);
    }
}
