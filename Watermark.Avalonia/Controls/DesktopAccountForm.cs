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

/// <summary>Native MacExplorer/FKFinder-styled account dialog body; chrome titlebar is owned by the dialog host.</summary>
public sealed class DesktopAccountForm : Border, IDisposable
{
    private readonly IWMAccountService accounts;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly Func<string, Task> openUrl;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer countdownTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBox email = Field("邮箱", "name@example.com");
    private readonly TextBox displayName = Field("展示名称", "轻影用户");
    private readonly TextBox password = Field("密码", "请输入密码", secret: true);
    private readonly TextBox oldPassword = Field("当前密码", "请输入当前密码", secret: true);
    private readonly TextBox confirmPassword = Field("确认密码", "请再次输入密码", secret: true);
    private readonly TextBox code = Field("验证码", "6 位验证码");
    private readonly CheckBox agreement = Agreement();
    private readonly CheckBox deleteConfirmed = Agreement("我确认永久删除当前账号");
    private readonly TextBlock validation = new() { FontSize = 12, Foreground = StudioTheme.Danger, TextWrapping = TextWrapping.Wrap };
    private readonly Border validationFrame;
    private readonly StackPanel form = new() { Spacing = 12, Margin = new Thickness(18, 14, 18, 18) };
    private readonly Grid switchRow = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock description = new() { Classes = { "settings-description" } };
    private readonly Button submit;
    private readonly Button sendCode;
    private readonly TaskCompletionSource disposal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool busy;
    private bool finished;
    private int countdown;
    private DateTimeOffset codeAvailableAt;
    public bool IsBusy => busy;
    public Task Disposed => disposal.Task;
    public NativeAccountMode Mode { get; private set; }
    public string CurrentTitle { get; private set; } = "登录";
    public event Action<string, bool>? Notice;
    public event Action<bool>? Finished;
    public event Action<string>? TitleChanged;
    public event Action<bool>? BusyChanged;

    public DesktopAccountForm(IWMAccountService accounts, Func<string, string, Task<bool>> confirm,
        Func<string, Task> openUrl, NativeAccountMode mode = NativeAccountMode.Login)
    {
        this.accounts = accounts; this.confirm = confirm; this.openUrl = openUrl;
        UseLayoutRounding = false;
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);

        validationFrame = new Border
        {
            Child = validation,
            Classes = { "dialog-status-surface", "danger" },
            Padding = new Thickness(10, 8),
            IsVisible = false
        };

        submit = new Button
        {
            Content = "登录",
            Height = 34,
            MinHeight = 34,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Classes = { "primary", "account-command", "account-submit" }
        };
        AutomationProperties.SetName(submit, "登录");

        sendCode = new Button
        {
            Content = "发送验证码",
            Height = 34,
            MinHeight = 34,
            Padding = new Thickness(10, 0),
            Classes = { "secondary", "compact", "account-command", "account-send-code" }
        };
        AutomationProperties.SetName(sendCode, "发送验证码");

        Background = Brushes.Transparent;
        Child = form;

        Id(this, "account-card"); Id(form, "account-form");
        Id(description, "account-description");
        Id(submit, "account-submit"); Id(sendCode, "account-send-code");
        Id(validationFrame, "account-validation"); Id(switchRow, "account-footer");

        submit.Click += async (_, _) => await SubmitAsync();
        sendCode.Click += async (_, _) => await SendCodeAsync();
        countdownTimer.Tick += (_, _) =>
        {
            countdown = Math.Max(0, (int)Math.Ceiling((codeAvailableAt - DateTimeOffset.UtcNow).TotalSeconds));
            UpdateBusy();
            if (countdown == 0) countdownTimer.Stop();
        };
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
        foreach (var field in new Control[] { email, displayName, password, oldPassword, confirmPassword, code, sendCode })
            if (field.Parent is Panel parent) parent.Children.Remove(field);
        Mode = mode; ClearSecrets(); agreement.IsChecked = deleteConfirmed.IsChecked = false; validationFrame.IsVisible = false;
        if (accounts.State.IsAuthenticated) email.Text = accounts.State.UserName;

        CurrentTitle = mode switch
        {
            NativeAccountMode.Register => "注册账号",
            NativeAccountMode.Recover => "找回密码",
            NativeAccountMode.ChangePassword => "修改密码",
            NativeAccountMode.Delete => "注销账号",
            _ => "登录"
        };
        description.Text = mode switch
        {
            NativeAccountMode.Register => "创建账号并同步会员与模板权益。",
            NativeAccountMode.Recover => "验证邮箱后重新设置登录密码。",
            NativeAccountMode.ChangePassword => "更新当前账号的登录密码。",
            NativeAccountMode.Delete => "永久删除云端账号与关联信息。",
            _ => "登录后同步会员与模板市场权益。"
        };
        TitleChanged?.Invoke(CurrentTitle);

        form.Children.Clear();
        form.Children.Add(description);
        AddField("邮箱", email);
        if (mode == NativeAccountMode.Register) AddField("展示名称", displayName);
        if (mode == NativeAccountMode.ChangePassword) AddField("当前密码", oldPassword);
        AddField(mode is NativeAccountMode.Login or NativeAccountMode.Delete ? "密码" : "新密码", password);
        if (mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword)
            AddField("确认密码", confirmPassword);
        if (mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.Delete)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            row.Children.Add(code);
            Grid.SetColumn(sendCode, 1);
            row.Children.Add(sendCode);
            AddField("验证码", row);
        }
        if (mode == NativeAccountMode.Register)
        {
            var links = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            links.Children.Add(new TextBlock { Text = "我已阅读并同意", FontSize = 11, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center });
            Link(links, "用户协议", () => openUrl("http://thankful.top/protocol"), inline: true);
            links.Children.Add(new TextBlock { Text = "和", FontSize = 11, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center });
            Link(links, "隐私协议", () => openUrl("https://thankful.top/private"), inline: true);
            agreement.Content = links;
            AutomationProperties.SetName(agreement, "同意用户协议和隐私协议");
            form.Children.Add(agreement);
        }
        if (mode == NativeAccountMode.Delete)
        {
            var danger = new StackPanel { Spacing = 3 };
            danger.Children.Add(new TextBlock { Text = "删除账号不可恢复", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Danger });
            danger.Children.Add(new TextBlock { Text = "云端账号、会员与收藏信息将被永久删除。", FontSize = 11, Foreground = StudioTheme.Danger, TextWrapping = TextWrapping.Wrap });
            var note = new Border
            {
                Child = danger,
                Classes = { "dialog-status-surface", "danger" },
                Padding = new Thickness(12, 9)
            };
            Id(note, "account-danger-note");
            form.Children.Add(note);
            form.Children.Add(deleteConfirmed);
        }

        form.Children.Add(validationFrame);
        form.Children.Add(submit);

        switchRow.Children.Clear();
        if (mode == NativeAccountMode.Login)
        {
            switchRow.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
            Link(switchRow, "注册账号", () => SwitchAsync(NativeAccountMode.Register));
            Grid.SetColumn(Link(switchRow, "忘记密码", () => SwitchAsync(NativeAccountMode.Recover)), 2);
            switchRow.IsVisible = true;
            form.Children.Add(switchRow);
        }
        else if (mode is NativeAccountMode.Register or NativeAccountMode.Recover)
        {
            switchRow.ColumnDefinitions = new ColumnDefinitions("*");
            var toLogin = Link(switchRow, "已有账号？去登录", () => SwitchAsync(NativeAccountMode.Login));
            toLogin.HorizontalAlignment = HorizontalAlignment.Center;
            switchRow.IsVisible = true;
            form.Children.Add(switchRow);
        }
        else
        {
            switchRow.IsVisible = false;
        }

        UpdateBusy();
        if (returnFocus) Dispatcher.UIThread.Post(() => { if (!finished && !busy && Mode == mode) email.Focus(); }, DispatcherPriority.Loaded);
    }

    private Task SwitchAsync(NativeAccountMode mode) { SetMode(mode); return Task.CompletedTask; }

    private void AddField(string label, Control input)
    {
        var group = new StackPanel { Spacing = 5 };
        var caption = new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkSecondary,
            IsHitTestVisible = false
        };
        var field = input as TextBox ?? code;
        var target = new Border { Child = caption, Background = Brushes.Transparent };
        target.PointerPressed += (_, e) =>
        {
            if (field.IsEnabled && e.GetCurrentPoint(target).Properties.IsLeftButtonPressed) field.Focus();
        };
        Id(caption, "account-label-" + form.Children.Count);
        group.Children.Add(target);
        group.Children.Add(input);
        form.Children.Add(group);
    }

    private static TextBox Field(string label, string? watermark = null, bool secret = false)
    {
        var field = new TextBox
        {
            Watermark = watermark,
            PasswordChar = secret ? '●' : '\0',
            Height = 34,
            MinHeight = 34,
            FontSize = 13,
            Padding = new Thickness(10, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = StudioTheme.RadiusInteraction,
            Classes = { "account-field" }
        };
        AutomationProperties.SetName(field, label);
        return field;
    }

    private Button Link(Panel panel, string label, Func<Task> command, bool inline = false)
    {
        var link = new Button
        {
            Content = label,
            Classes = { "ghost", "account-command", "account-link" },
            Foreground = StudioTheme.Accent,
            FontSize = inline ? 11 : 12,
            Padding = inline ? new Thickness(3, 0) : new Thickness(6, 4),
            MinHeight = inline ? 18 : 26,
            Height = inline ? 18 : 26,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(link, label);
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
            MinHeight = 20,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "account-agreement" },
            FontSize = 11,
            Foreground = StudioTheme.InkMuted
        };
        if (label is not null)
        {
            check.Content = new TextBlock { Text = label, FontSize = 11, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(check, label);
        }
        return check;
    }

    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
    private void Invalid(string message) { validation.Text = message; validationFrame.IsVisible = true; }

    private void UpdateBusy()
    {
        foreach (var control in new Control[] { email, displayName, password, oldPassword, confirmPassword, code, agreement, deleteConfirmed, switchRow })
            control.IsEnabled = !busy;
        sendCode.IsEnabled = !busy && countdown == 0;
        sendCode.Content = countdown > 0 ? $"{countdown}s" : "发送验证码";
        submit.IsEnabled = !busy;
        var label = busy ? "正在处理…" : Mode switch
        {
            NativeAccountMode.Register => "注册并登录",
            NativeAccountMode.Recover => "重置密码",
            NativeAccountMode.ChangePassword => "修改密码",
            NativeAccountMode.Delete => "永久删除账号",
            _ => "登录"
        };
        submit.Content = label;
        AutomationProperties.SetName(submit, label);
        submit.Classes.Set("danger", Mode == NativeAccountMode.Delete);
        submit.Classes.Set("primary", Mode != NativeAccountMode.Delete);
        BusyChanged?.Invoke(busy);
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
