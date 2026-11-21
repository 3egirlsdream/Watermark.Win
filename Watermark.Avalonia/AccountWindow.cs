using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public enum NativeAccountMode { Login, Register, Recover, ChangePassword, Delete }

/// <summary>Native presentation of WMDesktopAccountDialog; authentication stays in IWMAccountService.</summary>
public sealed class AccountWindow : Window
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
    private readonly CheckBox agreement = new() { FontSize = 9, MinHeight = 18 };
    private readonly CheckBox deleteConfirmed = new() { Content = "我确认永久删除当前账号", FontSize = 10 };
    private readonly TextBlock validation = new() { Foreground = Brush("#A23F32"), FontSize = 10, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly StackPanel form = new() { Spacing = 11, Margin = new Thickness(18, 16) };
    private readonly Grid footer = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock heading = new() { FontSize = 17, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock description = new() { FontSize = 10, Foreground = Brush("#7C8798"), TextWrapping = TextWrapping.Wrap };
    private readonly Border symbol = new() { Width = 42, Height = 42, CornerRadius = new CornerRadius(9), Background = Brush("#EDF4FD") };
    private readonly Button submit = Action("登录");
    private readonly Button sendCode = Action("发送验证码");
    private readonly NativeToast toast = new();
    private bool busy;
    private bool finished;
    private int countdown;
    private DateTimeOffset codeAvailableAt;
    public NativeAccountMode Mode { get; private set; }
    public event Action<string, bool>? Notice;

    public AccountWindow(IWMAccountService accounts, Func<string, string, Task<bool>> confirm,
        Func<string, Task> openUrl, NativeAccountMode mode = NativeAccountMode.Login)
    {
        this.accounts = accounts; this.confirm = confirm; this.openUrl = openUrl;
        Width = 390; MaxHeight = 800; SizeToContent = SizeToContent.Height; CanResize = false;
        SystemDecorations = SystemDecorations.None; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Transparent;
        var body = new StackPanel();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,28"), Margin = new Thickness(17, 17, 17, 14), ColumnSpacing = 11 };
        header.Children.Add(symbol);
        var titles = new StackPanel { Spacing = 4 }; titles.Children.Add(new TextBlock { Text = "ACCOUNT", FontSize = 8, Foreground = Brush("#8C97A7") }); titles.Children.Add(heading); titles.Children.Add(description); Grid.SetColumn(titles, 1); header.Children.Add(titles);
        var close = Action("关闭"); close.Content = new PhosphorIcon("x"); close.Width = 28; close.Height = 28; close.MinHeight = 28; close.Padding = new Thickness(0); close.Background = Brushes.Transparent; close.Click += (_, _) => Close(); Grid.SetColumn(close, 2); header.Children.Add(close);
        body.Children.Add(header); body.Children.Add(new Border { Height = 1, Background = Brush("#E4E8ED") });
        body.Children.Add(form);
        body.Children.Add(new Border { Child = footer, Background = Brush("#F7F8FA"), BorderBrush = Brush("#E4E8ED"), BorderThickness = new Thickness(0, 1, 0, 0), MinHeight = 42, Padding = new Thickness(16, 0) });
        var overlay = new Grid(); overlay.Children.Add(body); overlay.Children.Add(toast);
        Content = new Border { Child = overlay, Background = Brushes.White, BorderBrush = Brush("#D9DFE7"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), ClipToBounds = true };
        submit.Click += async (_, _) => await SubmitAsync(); sendCode.Click += async (_, _) => await SendCodeAsync();
        countdownTimer.Tick += (_, _) => { countdown = Math.Max(0, (int)Math.Ceiling((codeAvailableAt - DateTimeOffset.UtcNow).TotalSeconds)); UpdateBusy(); if (countdown == 0) countdownTimer.Stop(); };
        KeyDown += async (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } else if (e.Key == Key.Enter && !busy) { e.Handled = true; await SubmitAsync(); } };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { finished = true; lifetime.Cancel(); lifetime.Dispose(); countdownTimer.Stop(); toast.Dispose(); password.Text = oldPassword.Text = confirmPassword.Text = code.Text = ""; };
        SetMode(mode);
    }

    public void SetMode(NativeAccountMode mode)
    {
        if (busy || finished) return;
        // Mode changes rebuild groups; detach reused fields from the old groups first.
        foreach (var field in new Control[] { email, displayName, password, oldPassword, confirmPassword, code, sendCode })
            if (field.Parent is Panel parent) parent.Children.Remove(field);
        Mode = mode; password.Text = confirmPassword.Text = oldPassword.Text = code.Text = ""; agreement.IsChecked = deleteConfirmed.IsChecked = false; validation.IsVisible = false;
        if (accounts.State.IsAuthenticated) email.Text = accounts.State.UserName;
        var title = mode switch { NativeAccountMode.Register => "注册账号", NativeAccountMode.Recover => "找回密码", NativeAccountMode.ChangePassword => "修改密码", NativeAccountMode.Delete => "注销账号", _ => "登录" };
        Title = heading.Text = title;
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
            var links = new WrapPanel { Orientation = Orientation.Horizontal }; links.Children.Add(new TextBlock { Text = "我已阅读并同意", FontSize = 9, VerticalAlignment = VerticalAlignment.Center });
            Link(links, "用户协议", () => openUrl("http://thankful.top/protocol")); links.Children.Add(new TextBlock { Text = "和", FontSize = 9, VerticalAlignment = VerticalAlignment.Center }); Link(links, "隐私协议", () => openUrl("https://thankful.top/private")); agreement.Content = links; AutomationProperties.SetName(agreement, "同意用户协议和隐私协议"); form.Children.Add(agreement);
        }
        if (mode == NativeAccountMode.Delete)
        {
            var danger = new StackPanel { Spacing = 3 }; danger.Children.Add(new TextBlock { Text = "删除账号不可恢复", FontSize = 10, FontWeight = FontWeight.SemiBold }); danger.Children.Add(new TextBlock { Text = "云端账号、会员与收藏信息将被永久删除。", FontSize = 10 });
            form.Children.Add(new Border { Child = danger, Background = Brush("#FFF2F0"), Padding = new Thickness(10, 9), CornerRadius = new CornerRadius(7) }); form.Children.Add(deleteConfirmed);
        }
        form.Children.Add(validation); form.Children.Add(submit);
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
            Link(footer, "返回登录", () => SwitchAsync(NativeAccountMode.Login)).HorizontalAlignment = HorizontalAlignment.Center;
        }
        UpdateBusy();
    }

    private Task SwitchAsync(NativeAccountMode mode) { SetMode(mode); return Task.CompletedTask; }
    private void AddField(string label, Control input)
    { var group = new StackPanel { Spacing = 5 }; group.Children.Add(new TextBlock { Text = label, FontSize = 10, Foreground = Brush("#687486") }); group.Children.Add(input); form.Children.Add(group); }
    private static TextBox Field(string label, string? watermark = null, bool secret = false)
    { var field = new TextBox { Watermark = watermark, PasswordChar = secret ? '●' : '\0', Height = 38, FontSize = 12, Padding = new Thickness(10, 0), VerticalContentAlignment = VerticalAlignment.Center, Background = Brush("#F7F8FA"), CornerRadius = new CornerRadius(7) }; AutomationProperties.SetName(field, label); return field; }
    private static Button Action(string label)
    { var button = new Button { Content = label, Height = 38, FontSize = 11, Classes = { "color-action" }, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(7) }; AutomationProperties.SetName(button, label); return button; }
    private Button Link(Panel panel, string label, Func<Task> command)
    { var link = Action(label); link.Background = Brushes.Transparent; link.Foreground = Brush("#1769D2"); link.FontSize = 10; link.Padding = new Thickness(3, 0); link.Click += async (_, _) => { try { await command(); } catch (Exception ex) { toast.Show(ex.Message, true); } }; panel.Children.Add(link); return link; }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private void Invalid(string message) { validation.Text = message; validation.IsVisible = true; }
    private void UpdateBusy()
    {
        foreach (var control in new Control[] { email, displayName, password, oldPassword, confirmPassword, code, agreement, deleteConfirmed, footer }) control.IsEnabled = !busy;
        sendCode.IsEnabled = !busy && countdown == 0; sendCode.Content = countdown > 0 ? $"{countdown}s" : "发送验证码";
        submit.IsEnabled = !busy; submit.Content = busy ? "正在处理…" : Mode switch { NativeAccountMode.Register => "注册并登录", NativeAccountMode.Recover => "重置密码", NativeAccountMode.ChangePassword => "修改密码", NativeAccountMode.Delete => "永久删除账号", _ => "登录" };
        AutomationProperties.SetName(submit, submit.Content.ToString()); submit.Background = Brush(Mode == NativeAccountMode.Delete ? "#B44839" : "#1769D2"); submit.Foreground = Brushes.White;
    }
    private async Task SendCodeAsync()
    {
        if (busy || countdown > 0) return;
        if (!WMAccountService.IsEmail(email.Text ?? "")) { Invalid("邮箱格式不正确。"); return; }
        busy = true; validation.IsVisible = false; UpdateBusy();
        try
        {
            var result = await accounts.SendVerificationCodeAsync(email.Text ?? "", lifetime.Token); toast.Show(result.Message ?? (result.Succeeded ? "验证码已发送。" : "验证码发送失败。"), !result.Succeeded);
            if (result.Succeeded) { countdown = 60; codeAvailableAt = DateTimeOffset.UtcNow.AddSeconds(60); countdownTimer.Start(); }
        }
        catch (Exception ex) { toast.Show(ex.Message, true); }
        finally { busy = false; UpdateBusy(); }
    }
    private async Task SubmitAsync()
    {
        if (busy || finished) return;
        validation.IsVisible = false;
        if (string.IsNullOrWhiteSpace(email.Text) || string.IsNullOrWhiteSpace(password.Text)) { Invalid("请输入邮箱和密码。"); return; }
        if (Mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword && password.Text != confirmPassword.Text) { Invalid("两次输入的密码不一致。"); return; }
        if (Mode == NativeAccountMode.Register && agreement.IsChecked != true) { Invalid("请先同意用户协议和隐私协议。"); return; }
        if (Mode == NativeAccountMode.Delete && deleteConfirmed.IsChecked != true) { Invalid("请确认永久删除当前账号。"); return; }
        busy = true; UpdateBusy();
        try
        {
            if (Mode == NativeAccountMode.Delete && !await confirm("确认删除", "删除后账号无法恢复，确认继续？")) return;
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
            if (!result.Succeeded) { toast.Show(message, true); return; }
            if (Mode == NativeAccountMode.Recover) { busy = false; SetMode(NativeAccountMode.Login); toast.Show(message); }
            else { Notice?.Invoke(message, false); busy = false; Close(true); }
        }
        catch (Exception ex) { toast.Show(ex.Message, true); }
        finally { busy = false; if (!finished) UpdateBusy(); }
    }
}
