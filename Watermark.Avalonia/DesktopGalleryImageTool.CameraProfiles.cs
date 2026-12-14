using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

internal sealed partial class DesktopGalleryImageTool
{
    private sealed record CameraProfileOption(string Id, string Name, bool IsManageAction = false)
    {
        public override string ToString() => Name;
    }

    private static readonly CameraProfileOption ManageCameraProfilesOption = new("__manage__", "管理 / 导入配置文件 (.dcp)…", true);
    private NativeSelect? cameraProfileSelect;
    private TextBlock? cameraModelBadgeText;
    private Control? cameraProfileSectionHost;
    private string? cameraProfileSignature;
    private bool openingCameraProfileDialog;

    private void InitializeCameraProfileSection(Func<Func<Task>, Task> run)
    {
        if (color is null) return;

        cameraProfileSelect = new NativeSelect
        {
            PlaceholderText = "选择相机配置文件",
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(cameraProfileSelect, "相机配置文件");
        async void SelectProfile(object? sender, EventArgs e)
        {
            if (presenting || !Ready || cameraProfileSelect.SelectedItem is not CameraProfileOption option) return;
            if (option.IsManageAction)
            {
                await OpenCameraProfileManagerAsync(run);
                return;
            }
            await run(() => controller.UpdateCameraProfileAsync(option.Id, lifetime.Token));
        }
        cameraProfileSelect.SelectionChanged += SelectProfile;
        cameraProfileSelect.SelectionReselected += SelectProfile;

        var manageIcon = new PhosphorIcon("sliders-horizontal") { Width = 14, Height = 14 };
        TextElement.SetForeground(manageIcon, StudioTheme.InkSecondary);
        var manageBtn = new Button
        {
            Content = manageIcon,
            Width = 30,
            Height = 30,
            MinWidth = 0,
            MinHeight = 0,
            Padding = default,
            CornerRadius = new CornerRadius(7),
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        AutomationProperties.SetName(manageBtn, "管理相机配置文件");
        ToolTip.SetTip(manageBtn, "导入 .dcp 或扫描本机 Adobe 相机配置文件");
        manageBtn.Click += async (_, _) => await OpenCameraProfileManagerAsync(run);

        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
        row.Children.Add(cameraProfileSelect);
        Grid.SetColumn(manageBtn, 1);
        row.Children.Add(manageBtn);

        cameraModelBadgeText = new TextBlock
        {
            FontSize = 10.5,
            Foreground = StudioTheme.Brush("#64748B"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var stack = new StackPanel
        {
            Spacing = 6,
            Children = { cameraModelBadgeText, row }
        };
        cameraProfileSectionHost = stack;
        color.SetCameraProfileSectionContent(null);
        color.SetCameraProfileVisible(false);
    }

    private void PresentCameraProfiles(WMWorkspaceState state)
    {
        if (color is null || cameraProfileSelect is null || cameraModelBadgeText is null) return;
        var rawMeta = controller.GetCurrentMediaRawColorMetadata();
        var isRaw = rawMeta is not null;
        color.SetCameraProfileSectionContent(isRaw ? cameraProfileSectionHost : null);
        color.SetCameraProfileVisible(isRaw);
        if (!isRaw) return;

        var (builtIn, matched, _) = controller.GetCameraProfilesForCurrentMedia();
        var options = new List<CameraProfileOption>(builtIn.Count + matched.Count + 1);
        foreach (var item in builtIn)
            options.Add(new(item.Id, item.Name));
        foreach (var item in matched)
        {
            var tag = item.Source == WMCameraProfileSource.AdobeInstalled ? "Adobe" : "DCP";
            options.Add(new(item.Id, $"{item.Name} ({tag})"));
        }

        // If user selected a non-matched external DCP via the manager, ensure it stays visible.
        var activeId = string.IsNullOrWhiteSpace(state.ColorGradeTool.Draft.CameraProfileId)
            ? WMCameraProfiles.DefaultRawProfileId
            : state.ColorGradeTool.Draft.CameraProfileId!;
        if (!options.Any(o => o.Id == activeId) && WMCameraProfiles.FindById(activeId) is { } extra)
            options.Add(new(extra.Id, $"{extra.Name} (DCP)"));
        options.Add(ManageCameraProfilesOption);

        var sig = $"{rawMeta!.DisplayCameraName}|{string.Join("|", options.Select(o => o.Id))}";
        if (cameraProfileSignature != sig)
        {
            cameraProfileSignature = sig;
            cameraProfileSelect.ItemsSource = options;
        }
        var statusSuffix = matched.Count > 0
            ? $"已匹配 {matched.Count} 个 .dcp"
            : "已启用内置机型矩阵（未导入 .dcp）";
        cameraModelBadgeText.Text = string.IsNullOrWhiteSpace(rawMeta.DisplayCameraName)
            ? $"RAW 传感器线性输入 · {statusSuffix}"
            : $"机身：{rawMeta.DisplayCameraName} · {statusSuffix}";
        cameraProfileSelect.SelectedItem = options.FirstOrDefault(o => o.Id == activeId) ?? options[0];
        cameraProfileSelect.IsEnabled = Ready && !IsBusy;
    }

    private async Task OpenCameraProfileManagerAsync(Func<Func<Task>, Task> run)
    {
        if (openingCameraProfileDialog || disposed) return;
        openingCameraProfileDialog = true;
        try
        {
            var meta = controller.GetCurrentMediaRawColorMetadata();
            var currentId = string.IsNullOrWhiteSpace(controller.State.ColorGradeTool.Draft.CameraProfileId)
                ? WMCameraProfiles.DefaultRawProfileId
                : controller.State.ColorGradeTool.Draft.CameraProfileId;
            var dialog = new CameraProfileManagerDialog(meta?.Make, meta?.Model, meta?.UniqueCameraModel, currentId);
            if (TopLevel.GetTopLevel(this) is Window owner)
                await dialog.ShowDialog(owner);
            else
                dialog.Show();

            cameraProfileSignature = null;
            if (!disposed && !string.IsNullOrWhiteSpace(dialog.SelectedProfileId) && dialog.SelectedProfileId != currentId)
                await run(() => controller.UpdateCameraProfileAsync(dialog.SelectedProfileId, lifetime.Token));
            else if (!disposed)
                Present();
        }
        finally
        {
            openingCameraProfileDialog = false;
        }
    }
}
