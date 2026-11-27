using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMembershipForm
{
    private static readonly FontFamily Font = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private static readonly SplineEasing Pulse = new(.42, 0, .58, 1);
    private readonly Dictionary<WMMembershipPlan, Button> plans = [];
    private readonly Grid planGrid = new() { ColumnSpacing = 10, RowSpacing = 10 };
    private readonly Grid payGrid = new() { ColumnSpacing = 18, RowSpacing = 18 };
    private readonly Border checkoutPanel = new()
    {
        Width = 220, Height = 220, CornerRadius = new CornerRadius(9), Background = Brushes.White,
        BorderBrush = Brush("#E4E7EC"), BorderThickness = new Thickness(1)
    };
    private readonly StackPanel checkout = new() { Spacing = 12, Margin = new Thickness(20), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly PhosphorIcon idleIcon = new("globe") { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly PhosphorIcon readyIcon = new("arrow-square-out") { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly DesktopLoadingSpinner spinner = new(28, 4) { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock checkoutLabel = Text("网页安全支付", 14, 21, "#344054", 760);
    private readonly TextBlock checkoutHint = Text("点击后将在系统浏览器打开", 13, 18.85, "#667085");
    private readonly TextBlock statusTitle = Text("等待选择套餐", 16, 24, "#172033", 780);
    private readonly TextBlock statusMessage = Text("请选择一个会员套餐，系统会打开支付宝网页收银台。", 13, 20.8, "#667085");
    private readonly TextBlock orderNumber = Text("", 12, 18, "#344054");
    private readonly TextBlock orderPlan = Text("", 12, 18, "#344054");
    private readonly StackPanel order = new() { Spacing = 8, IsVisible = false };
    private readonly StackPanel payInfo = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border statusDot = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = Brush("#98A2B3"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button primary = ActionButton("前往支付宝付款", "arrow-square-out");
    private readonly Button refresh = ActionButton("刷新状态", "arrows-clockwise");
    private readonly Button reopen = ActionButton("重新打开支付页", "arrow-square-out");
    private readonly Button close = new()
    {
        Content = new PhosphorIcon("x") { Width = 24, Height = 24 }, Width = 28, Height = 28,
        MinWidth = 0, MinHeight = 0, Padding = default, BorderThickness = default, CornerRadius = new(14),
        VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Foreground = Brush("#172033"),
        Classes = { "color-action", "membership-close", "desktop-dialog-button" }
    };
    private readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch animationClock = new();
    private (bool Creating, bool Polling) animationState;
    private bool narrow;
    public IReadOnlyList<Control> KeyboardOrder { get; private set; } = [];

    private void Build()
    {
        UseLayoutRounding = false;
        Background = Brushes.White;
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(22);
        TextElement.SetFontFamily(this, Font);
        TextElement.SetForeground(this, Brush("#172033"));

        var content = new StackPanel { Spacing = 18 };
        var header = new Grid { ColumnDefinitions = new("*,28"), ColumnSpacing = 16 };
        var titles = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var eyebrow = Text("MEMBERSHIP", 11, 11, "#6B7280", 760); eyebrow.Margin = new Thickness(0, 0, 0, 6);
        var title = Text("开通会员", 22, 26.4, "#172033", 780);
        var description = Text("选择套餐后前往支付宝网页付款，支付成功会自动刷新账号状态。", 13, 19.5, "#667085");
        description.Margin = new Thickness(0, 8, 0, 0); description.TextWrapping = TextWrapping.Wrap;
        titles.Children.Add(eyebrow); titles.Children.Add(title); titles.Children.Add(description);
        header.Children.Add(titles); Grid.SetColumn(close, 1); header.Children.Add(close);
        content.Children.Add(header);
        AutomationProperties.SetName(close, "关闭");
        close.Click += (_, _) => RequestClose();

        BuildPlans();
        content.Children.Add(planGrid);

        checkoutLabel.HorizontalAlignment = HorizontalAlignment.Center; checkoutLabel.TextAlignment = TextAlignment.Center;
        checkoutHint.HorizontalAlignment = HorizontalAlignment.Center; checkoutHint.TextAlignment = TextAlignment.Center;
        checkout.Children.Add(idleIcon); checkout.Children.Add(readyIcon); checkout.Children.Add(spinner);
        checkout.Children.Add(checkoutLabel); checkout.Children.Add(checkoutHint);
        TextElement.SetForeground(idleIcon, Brush("#98A2B3")); TextElement.SetForeground(readyIcon, Brush("#3483FA"));
        checkoutPanel.Child = checkout;
        order.Children.Add(OrderRow("订单号", orderNumber)); order.Children.Add(OrderRow("套餐", orderPlan));
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { statusDot, statusTitle } };
        statusMessage.Margin = new Thickness(0, 10, 0, 14); statusMessage.TextWrapping = TextWrapping.Wrap;
        payInfo.Children.Add(status); payInfo.Children.Add(statusMessage); payInfo.Children.Add(order);
        payGrid.Children.Add(checkoutPanel); payGrid.Children.Add(payInfo);
        var payment = new Border
        {
            Child = payGrid, BorderThickness = new Thickness(1), BorderBrush = Brush("#E4E7EC"),
            Background = Brush("#F8FAFC"), CornerRadius = new CornerRadius(10), Padding = new Thickness(16)
        };
        content.Children.Add(payment);
        ArrangeColumns();

        var actions = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
        reopen.Width = 162;
        actions.Children.Add(reopen); Grid.SetColumn(refresh, 2); actions.Children.Add(refresh);
        Grid.SetColumn(primary, 3); actions.Children.Add(primary); content.Children.Add(actions);
        primary.Background = Brush("#4318FF"); primary.Foreground = Brushes.White; primary.Classes.Add("membership-primary");

        var agreementLink = new Button
        {
            Content = Text("《会员服务协议》", 11.52, 16.704, "#155FCF", 720), Classes = { "color-action", "membership-agreement", "desktop-dialog-button" },
            Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(1, 0), MinHeight = 0,
            Height = 16.704, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(agreementLink, "《会员服务协议》");
        KeyboardOrder = [close, .. planGrid.Children, reopen, refresh, primary, agreementLink];
        agreementLink.Click += (_, _) => Track(OpenAgreementAsync());
        var agreement = new Border
        {
            Padding = new Thickness(12, 2), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new WrapPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { Text("开通或续费会员即表示您已阅读并同意 ", 11.52, 16.704, "#687386"), agreementLink }
            }
        };
        content.Children.Add(agreement);
        Child = content;

        primary.Click += (_, _) => Track(CreateOrderAsync());
        refresh.Click += (_, _) => { if (!Busy && orderContext is not null) Track(QueryAsync(orderContext.Token)); };
        reopen.Click += (_, _) => Track(ReopenAsync());
        animation.Tick += (_, _) => Animate();
        AttachedToVisualTree += (_, _) => UpdateAnimation();
        DetachedFromVisualTree += (_, _) => StopAnimation();

        Id(this, "membership-card"); Id(header, "membership-header"); Id(eyebrow, "membership-eyebrow");
        Id(title, "membership-title"); Id(description, "membership-description"); Id(close, "membership-close");
        Id(planGrid, "membership-plans"); Id(payment, "membership-payment"); Id(checkoutPanel, "membership-checkout");
        Id(idleIcon, "membership-idle-icon"); Id(readyIcon, "membership-ready-icon"); Id(spinner, "membership-spinner");
        Id(checkoutLabel, "membership-checkout-label"); Id(checkoutHint, "membership-checkout-hint");
        Id(statusTitle, "membership-status"); Id(statusDot, "membership-status-dot"); Id(statusMessage, "membership-message");
        Id(order, "membership-order"); Id(orderNumber, "membership-order-id"); Id(actions, "membership-actions");
        Id(reopen, "membership-reopen"); Id(refresh, "membership-refresh"); Id(primary, "membership-primary");
        Id(agreement, "membership-agreement"); Id(agreementLink, "membership-agreement-link");
    }

    private void BuildPlans()
    {
        plans.Clear();
        planGrid.Children.Clear();
        foreach (var plan in membership.Plans)
        {
            var name = Text(plan.Name, 13, 19.5, "#1F2937", 760); name.MinHeight = 24.6;
            var price = Text($"¥{plan.Price:0.##}", 25, 25, "#111827", 800); price.MinHeight = 30.1;
            var description = Text(plan.Description, 12, 16.2, "#667085"); description.MinHeight = 21.3; description.TextWrapping = TextWrapping.Wrap;
            var card = new Grid { Children = { new StackPanel { Spacing = 7, Children = { name, price, description } } } };
            Id(name, "membership-plan-name"); Id(price, "membership-plan-price"); Id(description, "membership-plan-description");
            if (plan.Recommended)
            {
                var badge = new Border
                {
                    Child = Text("推荐", 11, 16.5, "#FFFFFF", 760), Padding = new Thickness(7, 3),
                    CornerRadius = new CornerRadius(999), Background = Brush("#2563EB"),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -4, -4, 0), IsHitTestVisible = false
                };
                Id(badge, "membership-badge"); card.Children.Add(badge);
            }
            var button = new Button
            {
                Content = card, MinHeight = 118, Padding = new Thickness(13), CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1), Classes = { "color-action", "membership-plan", "desktop-dialog-button" },
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(button, "会员套餐 " + plan.Name); button.Click += (_, _) => SelectPlan(plan);
            Id(button, "membership-plan-" + plans.Count);
            plans.Add(plan, button); planGrid.Children.Add(button);
        }
    }

    public void ApplyViewport(double width)
    {
        var compact = width <= 760;
        if (narrow == compact) return;
        narrow = compact;
        ArrangeColumns();
    }

    private void ArrangeColumns()
    {
        var columns = narrow ? 2 : 3;
        planGrid.ColumnDefinitions = new ColumnDefinitions(narrow ? "*,*" : "*,*,*");
        planGrid.RowDefinitions.Clear();
        for (var index = 0; index < planGrid.Children.Count; index++)
        {
            if (index % columns == 0) planGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetColumn(planGrid.Children[index], index % columns);
            Grid.SetRow(planGrid.Children[index], index / columns);
        }
        payGrid.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "220,*");
        payGrid.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        checkoutPanel.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Grid.SetColumn(payInfo, narrow ? 0 : 1); Grid.SetRow(payInfo, narrow ? 1 : 0);
    }

    private void Refresh()
    {
        if (disposed) return;
        foreach (var (plan, button) in plans)
        {
            var active = plan == selected;
            button.IsEnabled = !Busy;
            button.Opacity = Busy ? .72 : 1;
            button.Classes.Set("active", active);
        }
        primary.IsEnabled = !Busy && selected is not null;
        refresh.IsEnabled = HasOrder && !Busy;
        reopen.IsEnabled = !string.IsNullOrWhiteSpace(paymentUrl) && !creating && !opening;
        primary.Opacity = primary.IsEnabled ? 1 : .38;
        refresh.Opacity = refresh.IsEnabled ? 1 : .38;
        reopen.Opacity = reopen.IsEnabled ? 1 : .38;
        close.IsEnabled = !BlocksDismissal;
        SetActionLabel(primary, !HasOrder ? "前往支付宝付款" : polling is not null ? "等待支付" : "重新创建订单");
        statusDot.Background = Brush(HasOrder ? "#3483FA" : "#98A2B3");
        order.IsVisible = HasOrder;
        orderNumber.Text = orderId ?? "";
        orderPlan.Text = selected is null ? "" : $"{selected.Name} · ¥{selected.Price:0.##}";
        spinner.IsVisible = creating;
        idleIcon.IsVisible = !creating && !HasOrder;
        readyIcon.IsVisible = !creating && HasOrder;
        checkoutLabel.IsVisible = !creating;
        checkoutLabel.Text = checkoutOpened ? "支付宝收银台已打开" : HasOrder ? "支付宝订单已创建" : "网页安全支付";
        checkoutHint.Text = creating ? "正在创建支付宝收银台" : checkoutOpened ? "请在浏览器中扫码或登录付款" : "点击后将在系统浏览器打开";
        UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        var next = (Creating: creating, Polling: polling is not null);
        if (disposed || this.GetVisualRoot() is null || (!next.Creating && !next.Polling))
        {
            StopAnimation();
            return;
        }
        if (next != animationState)
        {
            animationState = next;
            animationClock.Restart();
            Animate();
        }
        if (!animation.IsEnabled) animation.Start();
    }

    private void Animate()
    {
        if (creating) spinner.Elapsed = animationClock.Elapsed;
        if (polling is not null)
        {
            var phase = animationClock.Elapsed.TotalMilliseconds % 1400 / 700;
            var progress = Pulse.Ease(phase <= 1 ? phase : 2 - phase);
            statusDot.BoxShadow = new(new BoxShadow { Spread = 7 * progress, Color = Color.FromArgb((byte)Math.Round(89 * (1 - progress)), 52, 131, 250) });
        }
        else statusDot.BoxShadow = default;
    }

    private void StopAnimation()
    {
        animation.Stop();
        animationClock.Reset();
        animationState = default;
        spinner.Elapsed = TimeSpan.Zero;
        statusDot.BoxShadow = default;
    }

    private static Grid OrderRow(string caption, TextBlock value)
    {
        var row = new Grid { ColumnDefinitions = new("54,*"), ColumnSpacing = 10 };
        row.Children.Add(Text(caption, 12, 18, "#8A94A6"));
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(value, 1); row.Children.Add(value);
        return row;
    }

    private static Button ActionButton(string label, string icon)
    {
        var copy = Text(label, 14, 21, "#172033", 500);
        copy.LetterSpacing = 1.25; copy.VerticalAlignment = VerticalAlignment.Center;
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new PhosphorIcon(icon) { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center }); body.Children.Add(copy);
        var button = new Button
        {
            Content = body, Height = 36, Padding = new Thickness(12, 0, 16, 0), BorderThickness = default,
            CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, Foreground = Brush("#172033"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "color-action", "membership-action", "desktop-dialog-button" }
        };
        SetActionLabel(button, label);
        return button;
    }

    private static void SetActionLabel(Button button, string value)
    {
        var copy = (TextBlock)((StackPanel)button.Content!).Children[1];
        copy.Text = value;
        copy.Foreground = button.Foreground;
        copy.Measure(Size.Infinity);
        button.Width = 55.25 + copy.DesiredSize.Width;
        AutomationProperties.SetName(button, value);
    }

    private static NativeCssTextBlock Text(string value, double size, double height, string color, int weight = 400) =>
        new() { Text = value, FontFamily = weight == 400 ? Font : NativeCssSystemFonts.Resolve(Font, (FontWeight)weight),
            FontSize = size, LineHeight = height, FontWeight = (FontWeight)weight, Foreground = Brush(color) };
    private static ISolidColorBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
}
