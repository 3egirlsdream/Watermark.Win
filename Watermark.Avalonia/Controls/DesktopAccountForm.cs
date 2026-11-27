using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Native presentation of WMDesktopAccountDialog; authentication stays in IWMAccountService.</summary>
public sealed class DesktopAccountForm : Border, IDisposable
{
    private readonly IWMAccountService accounts;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly Func<string, Task> openUrl;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer countdownTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBox email = Field("邮箱", "name@example.com");
    private readonly TextBox displayName = Field("展示名称", "轻影用户");
    private readonly TextBox password = Field("密码", secret: true);
    private readonly TextBox oldPassword = Field("当前密码", secret: true);
    private readonly TextBox confirmPassword = Field("确认密码", secret: true);
    private readonly TextBox code = Field("验证码");
    private readonly CheckBox agreement = Agreement();
    private readonly CheckBox deleteConfirmed = Agreement("我确认永久删除当前账号");
    private readonly TextBlock validation = Text("", 10, 14.5, "#A23F32");
    private readonly Border validationFrame;
    private readonly StackPanel form = new() { Spacing = 11, Margin = new Thickness(18, 16) };
    private readonly Grid footer = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock heading = Text("", 17, 20.4, "#263244", 700);
    private readonly TextBlock description = Text("", 10, 14, "#7C8798");
    private readonly Border symbol = new() { Width = 42, Height = 42, CornerRadius = new CornerRadius(9), Background = Brush("#EDF4FD") };
    private readonly Button submit = Action("登录");
    private readonly Button sendCode = Action("发送验证码");
    private readonly Button close = Action("关闭");
    private readonly NativeCssTextBlock submitCaption = Text("登录", 11, 16.5, "#FFFFFF", 760);
    private readonly NativeCssTextBlock sendCodeCaption = Text("发送验证码", 10, 15, "#1769D2", 720);
    private readonly TaskCompletionSource disposal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool busy;
    private bool finished;
    private int countdown;
    private DateTimeOffset codeAvailableAt;
    public bool IsBusy => busy;
    public Task Disposed => disposal.Task;
    public NativeAccountMode Mode { get; private set; }
    public event Action<string, bool>? Notice;
    public event Action<bool>? Finished;

    public DesktopAccountForm(IWMAccountService accounts, Func<string, string, Task<bool>> confirm,
        Func<string, Task> openUrl, NativeAccountMode mode = NativeAccountMode.Login)
    {
        this.accounts = accounts; this.confirm = confirm; this.openUrl = openUrl;
        UseLayoutRounding = false;
        validationFrame = new Border { Child = validation, Background = Brush("#FFF2F0"), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6), IsVisible = false };
        var body = new StackPanel();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,30"), Margin = new Thickness(17, 17, 17, 14), ColumnSpacing = 11 };
        header.Children.Add(symbol);
        symbol.VerticalAlignment = VerticalAlignment.Top;
        var titles = new StackPanel();
        var kicker = Text("ACCOUNT", 8, 12, "#8C97A7", 780);
        kicker.LetterSpacing = 1.04; kicker.VerticalAlignment = VerticalAlignment.Center; kicker.Margin = new Thickness(0, 4, 0, 0);
        titles.Children.Add(new Border { Height = 24, Child = kicker });
        heading.Margin = new Thickness(0, 2, 0, 0);
        description.Margin = new Thickness(0, 5, 0, 0); description.TextWrapping = TextWrapping.Wrap;
        titles.Children.Add(heading); titles.Children.Add(description);
        Grid.SetColumn(titles, 1); header.Children.Add(titles);
        close.Content = new PhosphorIcon("x") { Width = 16, Height = 16 };
        close.Width = 28; close.Height = close.MinHeight = 28; close.Padding = default; close.CornerRadius = new CornerRadius(6);
        close.HorizontalAlignment = HorizontalAlignment.Left; close.VerticalAlignment = VerticalAlignment.Top;
        close.Background = Brushes.Transparent; close.Foreground = Brush("#6E7A8C"); close.Classes.Add("account-close");
        close.Click += (_, _) => RequestClose(); Grid.SetColumn(close, 2); header.Children.Add(close);
        var headerFrame = new Border { Child = header, BorderBrush = Brush("#E4E8ED"), BorderThickness = new Thickness(0, 0, 0, 1) };
        body.Children.Add(headerFrame);
        var formFrame = new Border { Child = form }; body.Children.Add(formFrame);
        var footerFrame = new Border
        {
            Child = footer, Background = Brush("#F7F8FA"), Height = 42, Padding = new Thickness(16, 0),
            BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Brush("#E4E8ED")
        };
        body.Children.Add(footerFrame);
        Background = Brushes.White; BorderBrush = Brush("#D9DFE7"); BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(11); ClipToBounds = true; Child = body;
        Id(this, "account-card"); Id(headerFrame, "account-header"); Id(formFrame, "account-form"); Id(footerFrame, "account-footer");
        Id(symbol, "account-symbol"); Id(heading, "account-title"); Id(description, "account-description");
        Id(close, "account-close"); Id(submit, "account-submit"); Id(sendCode, "account-send-code"); Id(validationFrame, "account-validation");
        submit.Content = submitCaption;
        submit.Classes.Add("account-submit");
        RenderOptions.SetRequiresFullOpacityHandling(submit, true);
        sendCode.Content = sendCodeCaption;
        sendCode.Classes.Add("account-send-code");
        sendCodeCaption.RenderTransform = new TranslateTransform(0, -.25);
        submit.Click += async (_, _) => await SubmitAsync(); sendCode.Click += async (_, _) => await SendCodeAsync();
        countdownTimer.Tick += (_, _) => { countdown = Math.Max(0, (int)Math.Ceiling((codeAvailableAt - DateTimeOffset.UtcNow).TotalSeconds)); UpdateBusy(); if (countdown == 0) countdownTimer.Stop(); };
        AddHandler(KeyDownEvent, async (_, args) =>
        {
            if (args.Key != Key.Enter || args.Source is not TextBox) return;
            args.Handled = true;
            await SubmitAsync();
        }, RoutingStrategies.Tunnel);
        SetMode(mode);
    }

    public void SetMode(NativeAccountMode mode)
    {
        if (busy || finished) return;
        var returnFocus = IsKeyboardFocusWithin;
        // Mode changes rebuild groups; detach reused fields from the old groups first.
        foreach (var field in new Control[] { email, displayName, password, oldPassword, confirmPassword, code, sendCode })
            if (field.Parent is Panel parent) parent.Children.Remove(field);
        Mode = mode; ClearSecrets(); agreement.IsChecked = deleteConfirmed.IsChecked = false; validationFrame.IsVisible = false;
        if (accounts.State.IsAuthenticated) email.Text = accounts.State.UserName;
        var title = mode switch { NativeAccountMode.Register => "注册账号", NativeAccountMode.Recover => "找回密码", NativeAccountMode.ChangePassword => "修改密码", NativeAccountMode.Delete => "注销账号", _ => "登录" };
        heading.Text = title;
        description.Text = mode switch { NativeAccountMode.Register => "创建账号并同步会员与模板权益。", NativeAccountMode.Recover => "验证邮箱后重新设置密码。", NativeAccountMode.ChangePassword => "更新当前账号的登录密码。", NativeAccountMode.Delete => "永久删除云端账号和关联信息。", _ => "登录后继续使用会员和市场能力。" };
        var icon = new PhosphorIcon(mode switch { NativeAccountMode.Register => "user-plus", NativeAccountMode.Recover => "lock-key-open", NativeAccountMode.ChangePassword => "password", NativeAccountMode.Delete => "user-minus", _ => "sign-in" }) { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush("#1769D2")); symbol.Child = icon;
        form.Children.Clear(); AddField("邮箱", email);
        if (mode == NativeAccountMode.Register) AddField("展示名称", displayName);
        if (mode == NativeAccountMode.ChangePassword) AddField("当前密码", oldPassword);
        AddField(mode is NativeAccountMode.Login or NativeAccountMode.Delete ? "密码" : "新密码", password);
        if (mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword) AddField("确认密码", confirmPassword);
        if (mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.Delete)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,92"), ColumnSpacing = 7 }; row.Children.Add(code); Grid.SetColumn(sendCode, 1); row.Children.Add(sendCode); sendCode.Background = Brush("#EDF4FD"); sendCode.Foreground = Brush("#1769D2"); AddField("验证码", row);
        }
        if (mode == NativeAccountMode.Register)
        {
            var links = new WrapPanel { Orientation = Orientation.Horizontal };
            links.Children.Add(Text("我已阅读并同意", 9, 13.05, "#697587"));
            Link(links, "用户协议", () => openUrl("http://thankful.top/protocol"), inline: true);
            links.Children.Add(Text("和", 9, 13.05, "#697587"));
            Link(links, "隐私协议", () => openUrl("https://thankful.top/private"), inline: true);
            agreement.Content = links; AutomationProperties.SetName(agreement, "同意用户协议和隐私协议"); form.Children.Add(agreement);
        }
        if (mode == NativeAccountMode.Delete)
        {
            var danger = new StackPanel { Spacing = 3 };
            danger.Children.Add(Text("删除账号不可恢复", 10, 15, "#9D4033", 700));
            danger.Children.Add(Text("云端账号、会员与收藏信息将被永久删除。", 10, 15, "#9D4033"));
            var note = new Border { Child = danger, Background = Brush("#FFF2F0"), Padding = new Thickness(10, 9), CornerRadius = new CornerRadius(7), BorderBrush = Brush("#F0D0CA"), BorderThickness = new Thickness(1) };
            Id(note, "account-danger-note"); form.Children.Add(note); form.Children.Add(deleteConfirmed);
        }
        form.Children.Add(validationFrame); form.Children.Add(submit);
        footer.Children.Clear();
        if (mode == NativeAccountMode.Login)
        {
            footer.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
            Link(footer, "注册账号", () => SwitchAsync(NativeAccountMode.Register));
            Grid.SetColumn(Link(footer, "忘记密码", () => SwitchAsync(NativeAccountMode.Recover)), 2);
        }
        else
        {
            footer.ColumnDefinitions = new ColumnDefinitions("*");
            Link(footer, "返回登录", () => SwitchAsync(NativeAccountMode.Login), back: true).HorizontalAlignment = HorizontalAlignment.Center;
        }
        UpdateBusy();
        if (returnFocus) Dispatcher.UIThread.Post(() => { if (!finished && !busy && Mode == mode) email.Focus(); }, DispatcherPriority.Loaded);
    }

    private Task SwitchAsync(NativeAccountMode mode) { SetMode(mode); return Task.CompletedTask; }
    private void AddField(string label, Control input)
    {
        var group = new StackPanel { Spacing = 5 };
        var caption = Text(label, 10, 15, "#687486", 700);
        caption.Margin = new Thickness(1, 0, 0, 0); caption.IsHitTestVisible = false;
        var field = input as TextBox ?? code;
        var target = new Border { Child = caption, Background = Brushes.Transparent };
        target.PointerPressed += (_, e) =>
        {
            if (field.IsEnabled && e.GetCurrentPoint(target).Properties.IsLeftButtonPressed) field.Focus();
        };
        Id(caption, "account-label-" + form.Children.Count);
        group.Children.Add(target); group.Children.Add(input); form.Children.Add(group);
    }
    private static TextBox Field(string label, string? watermark = null, bool secret = false)
    {
        var field = new TextBox
        {
            Watermark = watermark, PasswordChar = secret ? '●' : '\0', Height = 38, FontSize = 12, LineHeight = 18,
            Padding = new Thickness(10, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(7),
            FontFamily = NativeCssSystemFonts.Resolve(Typeface, FontWeight.Normal),
            Foreground = Brush("#263244"), Classes = { "account-field" }, FocusAdorner = null
        };
        AutomationProperties.SetName(field, label);
        return field;
    }
    private static Button Action(string label)
    {
        var button = new Button
        {
            Content = label, Height = 38, MinHeight = 0, MinWidth = 0, FontSize = 11, FontFamily = Typeface,
            Classes = { "color-action", "account-command" }, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(7), BorderThickness = default
        };
        AutomationProperties.SetName(button, label);
        return button;
    }
    private Button Link(Panel panel, string label, Func<Task> command, bool inline = false, bool back = false)
    {
        var link = Action(label); link.Background = Brushes.Transparent; link.Foreground = Brush("#1769D2");
        link.FontSize = inline ? 9 : 10; link.Padding = inline ? new Thickness(2, 0) : new Thickness(7);
        link.Height = inline ? 13.05 : back ? 30 : 29; link.CornerRadius = default;
        link.VerticalAlignment = VerticalAlignment.Center;
        var text = Text(label, link.FontSize, inline ? 13.05 : 15, "#1769D2"); text.VerticalAlignment = VerticalAlignment.Center;
        link.Content = back ? new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5,
            Children = { new PhosphorIcon("arrow-left") { Width = 16, Height = 16 }, text }
        } : text;
        link.Click += async (_, _) =>
        {
            if (busy || finished) return;
            try { await command(); }
            catch (Exception ex) { Report(ex.Message, true); }
        };
        panel.Children.Add(link);
        return link;
    }
    private static CheckBox Agreement(string? label = null)
    {
        var check = new CheckBox
        {
            Padding = default, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "account-agreement" }, FontSize = 9, FontFamily = Typeface, Foreground = Brush("#697587")
        };
        if (label is not null)
        {
            check.Content = Text(label, 9, 13.05, "#697587");
            AutomationProperties.SetName(check, label);
        }
        return check;
    }
    private static readonly FontFamily Typeface = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private static NativeCssTextBlock Text(string value, double size, double height, string foreground, int weight = 400) =>
        new()
        {
            Text = value, FontFamily = weight == 400 ? Typeface : NativeCssSystemFonts.Resolve(Typeface, (FontWeight)weight),
            FontSize = size, LineHeight = height, FontWeight = (FontWeight)weight, Foreground = Brush(foreground)
        };
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
    private void Invalid(string message) { validation.Text = message; validation.TextWrapping = TextWrapping.Wrap; validationFrame.IsVisible = true; }
    private void UpdateBusy()
    {
        foreach (var control in new Control[] { email, displayName, password, oldPassword, confirmPassword, code, agreement, deleteConfirmed, footer }) control.IsEnabled = !busy;
        close.IsEnabled = !busy;
        sendCode.IsEnabled = !busy && countdown == 0;
        sendCodeCaption.Text = countdown > 0 ? $"{countdown}s" : "发送验证码";
        submit.IsEnabled = !busy;
        submitCaption.Text = busy ? "正在处理…" : Mode switch { NativeAccountMode.Register => "注册并登录", NativeAccountMode.Recover => "重置密码", NativeAccountMode.ChangePassword => "修改密码", NativeAccountMode.Delete => "永久删除账号", _ => "登录" };
        AutomationProperties.SetName(submit, submitCaption.Text);
        submit.Background = Brush(Mode == NativeAccountMode.Delete ? "#B44839" : "#1769D2");
        submit.Foreground = Brushes.White;
    }
    private async Task SendCodeAsync()
    {
        if (finished || busy || countdown > 0) return;
        if (!WMAccountService.IsEmail(email.Text ?? "")) { Invalid("邮箱格式不正确。"); return; }
        busy = true; validationFrame.IsVisible = false; UpdateBusy();
        try
        {
            var result = await accounts.SendVerificationCodeAsync(email.Text ?? "", lifetime.Token);
            if (finished) return;
            Report(result.Message ?? (result.Succeeded ? "验证码已发送。" : "验证码发送失败。"), !result.Succeeded);
            if (result.Succeeded) { countdown = 60; codeAvailableAt = DateTimeOffset.UtcNow.AddSeconds(60); countdownTimer.Start(); }
        }
        catch (Exception ex) { Report(ex.Message, true); }
        finally { EndOperation(); }
    }
    private async Task SubmitAsync()
    {
        if (busy || finished) return;
        validationFrame.IsVisible = false;
        if (string.IsNullOrWhiteSpace(email.Text) || string.IsNullOrWhiteSpace(password.Text)) { Invalid("请输入邮箱和密码。"); return; }
        if (Mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword && password.Text != confirmPassword.Text) { Invalid("两次输入的密码不一致。"); return; }
        if (Mode == NativeAccountMode.Register && agreement.IsChecked != true) { Invalid("请先同意用户协议和隐私协议。"); return; }
        if (Mode == NativeAccountMode.Delete && deleteConfirmed.IsChecked != true) { Invalid("请确认永久删除当前账号。"); return; }
        busy = true; UpdateBusy();
        try
        {
            if (Mode == NativeAccountMode.Delete && !await confirm("确认删除", "删除后账号无法恢复，确认继续？")) return;
            if (finished) return;
            var token = lifetime.Token;
            var result = Mode switch
            {
                NativeAccountMode.Register => await accounts.RegisterAsync(new(email.Text ?? "", displayName.Text ?? "", password.Text ?? "", code.Text ?? ""), token),
                NativeAccountMode.Recover => await accounts.RecoverPasswordAsync(new(email.Text ?? "", password.Text ?? "", code.Text ?? ""), token),
                NativeAccountMode.ChangePassword => await accounts.ChangePasswordAsync(new(email.Text ?? "", oldPassword.Text ?? "", password.Text ?? ""), token),
                NativeAccountMode.Delete => await accounts.DeleteAccountAsync(new(email.Text ?? "", password.Text ?? "", code.Text ?? ""), token),
                _ => await accounts.LoginAsync(new(email.Text ?? "", password.Text ?? ""), token)
            };
            var message = result.Message ?? (result.Succeeded ? "操作成功。" : "操作失败，请稍后重试。");
            if (finished) return;
            if (!result.Succeeded) { Report(message, true); return; }
            busy = false;
            if (Mode == NativeAccountMode.Recover) { SetMode(NativeAccountMode.Login); Report(message); }
            else { Report(message); Finished?.Invoke(true); }
        }
        catch (Exception ex) { Report(ex.Message, true); }
        finally { EndOperation(); }
    }

    public void RequestClose()
    {
        if (!busy && !finished) Finished?.Invoke(false);
    }
    private void Report(string message, bool error = false)
    {
        if (!finished) Notice?.Invoke(message, error);
    }
    private void ClearSecrets() => password.Text = oldPassword.Text = confirmPassword.Text = code.Text = "";
    private void EndOperation()
    {
        busy = false;
        if (finished) CompleteDisposal();
        else UpdateBusy();
    }
    public void Dispose()
    {
        if (finished) return;
        finished = true;
        lifetime.Cancel();
        countdownTimer.Stop();
        ClearSecrets();
        if (!busy) CompleteDisposal();
    }
    private void CompleteDisposal()
    {
        if (disposal.TrySetResult()) lifetime.Dispose();
    }
}
