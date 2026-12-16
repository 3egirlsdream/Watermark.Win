using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Dedicated modal update dialog with release notes, version comparison, and optional inline live download progress.</summary>
internal sealed class MobileUpdateDialog : IDisposable
{
    private const string DefaultReleaseNotes = "优化使用体验与稳定性，建议升级至最新版本。";

    private readonly IWMAppUpdateService updates;
    private readonly bool isAndroid;
    private readonly Func<CancellationToken, Task<WMResourceResult>>? runDownload;
    private readonly Action? onMovedToBackground;
    private readonly MobileDialog<bool> dialog;

    private readonly Border iconTile;
    private readonly TextBlock titleText;
    private readonly TextBlock versionPillText;
    private readonly Border errorBanner;
    private readonly TextBlock errorText;
    private readonly Border notesCard;
    private readonly TextBlock notesText;
    private readonly Border progressCard;
    private readonly TextBlock progressStatusText;
    private readonly TextBlock progressPercentText;
    private readonly ProgressBar progressBar;
    private readonly Button primaryButton;
    private readonly PhosphorIcon primaryIcon;
    private readonly TextBlock primaryLabel;
    private readonly Button secondaryButton;
    private readonly TextBlock secondaryLabel;

    private CancellationTokenSource? downloadCts;
    private bool downloadingInDialog;
    private bool movedToBackground;
    private bool disposed;

    public Task<bool> Result => dialog.Result;
    public bool MovedToBackground => movedToBackground;

    private MobileUpdateDialog(
        MobileOverlayHost host,
        IWMAppUpdateService updates,
        bool isAndroid,
        Func<CancellationToken, Task<WMResourceResult>>? runDownload = null,
        Action? onMovedToBackground = null)
    {
        this.updates = updates;
        this.isAndroid = isAndroid;
        this.runDownload = runDownload;
        this.onMovedToBackground = onMovedToBackground;

        iconTile = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(14),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        MobileVisuals.BindToken(iconTile, Border.BackgroundProperty, "AccentSoftBrush");

        titleText = MobileVisuals.Text("发现新版本", 18, weight: FontWeight.Bold);
        titleText.TextWrapping = TextWrapping.Wrap;

        versionPillText = MobileVisuals.Text("", 11.5, weight: FontWeight.SemiBold);
        MobileVisuals.BindToken(versionPillText, TextBlock.ForegroundProperty, "AccentTextBrush");
        var versionPill = new Border
        {
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(9, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = versionPillText
        };
        MobileVisuals.BindToken(versionPill, Border.BackgroundProperty, "AccentSoftBrush");

        var headerCopy = new StackPanel
        {
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { titleText, versionPill }
        };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12
        };
        header.Children.Add(iconTile);
        Grid.SetColumn(headerCopy, 1);
        header.Children.Add(headerCopy);

        errorText = MobileVisuals.Text("", 12.5);
        MobileVisuals.BindToken(errorText, TextBlock.ForegroundProperty, "DangerBrush");
        errorText.TextWrapping = TextWrapping.Wrap;
        errorText.LineHeight = 18;
        var errorIcon = MobileVisuals.Icon("warning-circle", 16);
        MobileVisuals.BindToken(errorIcon, TextElement.ForegroundProperty, "DangerBrush");
        errorIcon.VerticalAlignment = VerticalAlignment.Top;
        errorIcon.Margin = new Thickness(0, 1, 0, 0);
        var errorRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        errorRow.Children.Add(errorIcon);
        Grid.SetColumn(errorText, 1);
        errorRow.Children.Add(errorText);
        errorBanner = new Border
        {
            Child = errorRow,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 9),
            Background = MobileVisuals.RedSoft,
            IsVisible = false
        };

        var notesHeading = MobileVisuals.Text("更新内容", 11.5, weight: FontWeight.SemiBold);
        MobileVisuals.BindToken(notesHeading, TextBlock.ForegroundProperty, "TextMutedBrush");
        notesText = MobileVisuals.Text("", 13.5);
        MobileVisuals.BindToken(notesText, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        notesText.TextWrapping = TextWrapping.Wrap;
        notesText.LineHeight = 20.5;
        var notesScroll = MobileScrollPhysics.Attach(new ScrollViewer
        {
            Content = notesText,
            MaxHeight = 200,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        notesCard = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 12),
            BorderThickness = new Thickness(0.8),
            Child = new StackPanel { Spacing = 6, Children = { notesHeading, notesScroll } }
        };
        MobileVisuals.BindToken(notesCard, Border.BackgroundProperty, "WindowBackgroundBrush");
        MobileVisuals.BindToken(notesCard, Border.BorderBrushProperty, "BorderBrush");

        progressStatusText = MobileVisuals.Text("正在连接更新服务器…", 13.5, weight: FontWeight.SemiBold);
        progressPercentText = MobileVisuals.Text("", 13.5, weight: FontWeight.SemiBold);
        MobileVisuals.BindToken(progressPercentText, TextBlock.ForegroundProperty, "AccentTextBrush");
        var progressTop = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        progressTop.Children.Add(progressStatusText);
        Grid.SetColumn(progressPercentText, 1);
        progressTop.Children.Add(progressPercentText);

        progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            IsIndeterminate = true,
            Height = 7,
            CornerRadius = new CornerRadius(3.5)
        };
        AutomationProperties.SetName(progressBar, "更新下载进度");

        var progressHint = MobileVisuals.Text(
            isAndroid ? "下载完成后将自动打开系统安装程序" : "正在准备应用更新",
            12);
        MobileVisuals.BindToken(progressHint, TextBlock.ForegroundProperty, "TextMutedBrush");
        progressHint.TextWrapping = TextWrapping.Wrap;

        progressCard = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 14),
            BorderThickness = new Thickness(0.8),
            IsVisible = false,
            Child = new StackPanel
            {
                Spacing = 10,
                Children = { progressTop, progressBar, progressHint }
            }
        };
        MobileVisuals.BindToken(progressCard, Border.BackgroundProperty, "WindowBackgroundBrush");
        MobileVisuals.BindToken(progressCard, Border.BorderBrushProperty, "BorderBrush");

        primaryIcon = MobileVisuals.Icon(isAndroid ? "download-simple" : "arrow-square-out", 17, Brushes.White);
        primaryLabel = MobileVisuals.Text(isAndroid ? "下载并安装" : "前往更新", 15, Brushes.White, FontWeight.SemiBold);
        var primaryInner = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { primaryIcon, primaryLabel }
        };
        primaryButton = MobileMotion.SurfaceButton(MobileVisuals.Button(isAndroid ? "下载并安装" : "前往更新", primaryInner));
        primaryButton.Classes.Remove("tool");
        primaryButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        primaryButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        primaryButton.VerticalContentAlignment = VerticalAlignment.Center;
        primaryButton.MinHeight = 46;
        primaryButton.Height = 46;
        primaryButton.CornerRadius = new CornerRadius(14);
        MobileVisuals.BindToken(primaryButton, Button.BackgroundProperty, "AccentBrush");

        secondaryLabel = MobileVisuals.Text("稍后再说", 14, weight: FontWeight.Medium);
        MobileVisuals.BindToken(secondaryLabel, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        secondaryLabel.HorizontalAlignment = HorizontalAlignment.Center;
        secondaryButton = MobileMotion.RowButton(MobileVisuals.Button("稍后再说", secondaryLabel));
        secondaryButton.Classes.Remove("tool");
        secondaryButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        secondaryButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        secondaryButton.VerticalContentAlignment = VerticalAlignment.Center;
        secondaryButton.MinHeight = 40;
        secondaryButton.Height = 40;
        secondaryButton.CornerRadius = new CornerRadius(12);

        var actions = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { primaryButton, secondaryButton }
        };

        var root = new StackPanel
        {
            Margin = new Thickness(20, 22, 20, 16),
            Spacing = 14,
            Children = { header, errorBanner, notesCard, progressCard, actions }
        };

        var surface = host.TryFindResource("SurfaceElevatedBrush", out var found) && found is IBrush bg ? bg : MobileVisuals.Surface;
        dialog = host.Show<bool>(
            root,
            bottomSheet: false,
            appearance: new MobileOverlayAppearance(new CornerRadius(24), surface, MaximumWidth: 336) { ShowGrabber = false },
            handleBack: () =>
            {
                if (!downloadingInDialog) return false;
                MoveToBackground();
                return true;
            });

        primaryButton.Click += (_, _) => OnPrimaryClicked();
        secondaryButton.Click += (_, _) => OnSecondaryClicked();
        updates.Changed += OnUpdatesChanged;
        _ = dialog.Result.ContinueWith(_ => CleanupSubscription(), TaskScheduler.Default);

        SyncFromState(updates.State);
    }

    public static MobileUpdateDialog Confirm(MobileOverlayHost host, IWMAppUpdateService updates, bool isAndroid) =>
        new(host, updates, isAndroid);

    public static MobileUpdateDialog ShowInteractive(
        MobileOverlayHost host,
        IWMAppUpdateService updates,
        bool isAndroid,
        Func<CancellationToken, Task<WMResourceResult>> runDownload,
        Action? onMovedToBackground = null) =>
        new(host, updates, isAndroid, runDownload, onMovedToBackground);

    private void OnUpdatesChanged()
    {
        if (disposed) return;
        if (Dispatcher.UIThread.CheckAccess()) SyncFromState(updates.State);
        else Dispatcher.UIThread.Post(() => { if (!disposed) SyncFromState(updates.State); });
    }

    private void SyncFromState(WMUpdateState state)
    {
        if (disposed) return;
        var activeDownload = downloadingInDialog || (runDownload is not null && state.IsDownloading);

        var versionText = !string.IsNullOrWhiteSpace(state.AvailableVersion)
            ? activeDownload
                ? $"v{state.AvailableVersion}"
                : $"{state.CurrentVersion} → {state.AvailableVersion}"
            : $"v{state.CurrentVersion}";
        versionPillText.Text = versionText;

        var glyph = MobileVisuals.Icon(activeDownload ? "download-simple" : "rocket-launch", 22);
        MobileVisuals.BindToken(glyph, TextElement.ForegroundProperty, "AccentTextBrush");
        iconTile.Child = glyph;

        if (activeDownload)
        {
            titleText.Text = "正在下载新版本";
            errorBanner.IsVisible = false;
            notesCard.IsVisible = false;
            progressCard.IsVisible = true;

            var progress = Math.Clamp(state.DownloadProgress, 0, 100);
            var cancelling = downloadCts?.IsCancellationRequested == true;
            progressStatusText.Text = cancelling
                ? "正在取消下载…"
                : progress > 0 ? "正在下载安装包" : "正在连接更新服务器…";
            progressPercentText.Text = !cancelling && progress > 0 ? $"{progress}%" : "";
            progressBar.Value = progress;
            progressBar.IsIndeterminate = !cancelling && progress <= 0;

            primaryIcon.IsVisible = false;
            primaryLabel.Text = "后台下载";
            MobileVisuals.BindToken(primaryLabel, TextBlock.ForegroundProperty, "AccentTextBrush");
            MobileVisuals.BindToken(primaryButton, Button.BackgroundProperty, "AccentSoftBrush");
            AutomationProperties.SetName(primaryButton, "后台下载");
            primaryButton.IsEnabled = !cancelling;

            secondaryLabel.Text = cancelling ? "正在取消…" : "取消下载";
            AutomationProperties.SetName(secondaryButton, "取消下载");
            secondaryButton.IsEnabled = downloadCts is not null && !cancelling;
        }
        else
        {
            titleText.Text = "发现新版本";
            notesCard.IsVisible = true;
            progressCard.IsVisible = false;
            notesText.Text = string.IsNullOrWhiteSpace(state.ReleaseNotes)
                ? DefaultReleaseNotes
                : state.ReleaseNotes.Trim();

            var showError = state.HasError && !string.IsNullOrWhiteSpace(state.Message);
            errorBanner.IsVisible = showError;
            errorText.Text = showError ? state.Message! : "";

            primaryIcon.IsVisible = true;
            var actionName = isAndroid ? "下载并安装" : "前往更新";
            primaryLabel.Text = showError && isAndroid ? "重试下载" : actionName;
            primaryLabel.Foreground = Brushes.White;
            MobileVisuals.BindToken(primaryButton, Button.BackgroundProperty, "AccentBrush");
            AutomationProperties.SetName(primaryButton, actionName);
            primaryButton.IsEnabled = !state.IsChecking;

            secondaryLabel.Text = "稍后再说";
            AutomationProperties.SetName(secondaryButton, "稍后再说");
            secondaryButton.IsEnabled = true;
        }
    }

    private void OnPrimaryClicked()
    {
        if (disposed) return;
        if (downloadingInDialog)
        {
            MoveToBackground();
            return;
        }
        if (runDownload is null)
        {
            dialog.Close(true);
            return;
        }
        StartInteractiveDownload();
    }

    private void OnSecondaryClicked()
    {
        if (disposed) return;
        if (downloadingInDialog)
        {
            if (downloadCts is { IsCancellationRequested: false } cts)
            {
                cts.Cancel();
                SyncFromState(updates.State);
            }
            return;
        }
        dialog.Close(false);
    }

    private void MoveToBackground()
    {
        if (disposed || movedToBackground) return;
        movedToBackground = true;
        CleanupSubscription();
        dialog.Close(true);
        onMovedToBackground?.Invoke();
    }

    private void StartInteractiveDownload()
    {
        if (disposed || downloadingInDialog || runDownload is null) return;
        downloadingInDialog = true;
        var cts = new CancellationTokenSource();
        downloadCts = cts;
        SyncFromState(updates.State);

        _ = ExecuteDownloadAsync(cts);
    }

    private async Task ExecuteDownloadAsync(CancellationTokenSource cts)
    {
        try
        {
            var result = await runDownload!(cts.Token);
            if (disposed || movedToBackground) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (disposed || movedToBackground) return;
                downloadingInDialog = false;
                if (result.Succeeded)
                {
                    dialog.Close(true);
                }
                else
                {
                    SyncFromState(updates.State with { IsDownloading = false, HasError = true, Message = result.Message });
                }
            });
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (disposed || movedToBackground) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (disposed || movedToBackground) return;
                downloadingInDialog = false;
                dialog.Close(false);
            });
        }
        catch (Exception ex)
        {
            if (disposed || movedToBackground) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (disposed || movedToBackground) return;
                downloadingInDialog = false;
                SyncFromState(updates.State with { IsDownloading = false, HasError = true, Message = ex.Message });
            });
        }
        finally
        {
            if (ReferenceEquals(downloadCts, cts)) downloadCts = null;
            cts.Dispose();
        }
    }

    private void CleanupSubscription()
    {
        updates.Changed -= OnUpdatesChanged;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CleanupSubscription();
        if (!movedToBackground && downloadCts is { IsCancellationRequested: false } cts)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        dialog.Close(false);
    }
}
