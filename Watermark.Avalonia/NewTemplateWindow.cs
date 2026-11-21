using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed class NewTemplateWindow : Window
{
    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }
    private readonly TextBox name = new() { Text = $"我的模板 {DateTime.Now:MM-dd}", Watermark = "模板名称" };
    private readonly ComboBox mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox ratio = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox primary = new() { Content = "启用主图", IsChecked = true };
    private readonly TextBlock message = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
    private readonly Button choose = new() { Content = "选择默认主图（必选）", MinHeight = 90, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.White, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) };
    private readonly Button create = new() { Content = "创建并编辑", Background = Brushes.RoyalBlue, Foreground = Brushes.White };
    private IStorageFile? source;
    private bool busy;

    public NewTemplateWindow(WMNativeTemplateLibraryHost library)
    {
        Title = "新建模板"; Width = 400; SizeToContent = SizeToContent.Height; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        content.Children.Add(new TextBlock { Text = "Template", Foreground = Brushes.SlateGray, FontSize = 10 });
        content.Children.Add(new TextBlock { Text = "新建模板", FontSize = 18, FontWeight = FontWeight.SemiBold });
        AutomationProperties.SetName(name, "模板名称"); AutomationProperties.SetName(mode, "画布策略"); AutomationProperties.SetName(ratio, "画布比例");
        mode.ItemsSource = new[] { new Option<WMCanvasSizingMode>(WMCanvasSizingMode.FollowPrimary, "跟随主图"), new Option<WMCanvasSizingMode>(WMCanvasSizingMode.Fixed, "固定比例") }; mode.SelectedIndex = 0;
        ratio.ItemsSource = new[] { "1:1", "4:3", "3:4", "3:2", "2:3", "16:9", "9:16" }; ratio.SelectedIndex = 0;
        content.Children.Add(name); content.Children.Add(new TextBlock { Text = "画布策略" }); content.Children.Add(mode); content.Children.Add(ratio); content.Children.Add(primary); content.Children.Add(choose); content.Children.Add(message);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消" }; cancel.Click += (_, _) => Close(); actions.Children.Add(cancel); actions.Children.Add(create); content.Children.Add(actions); Content = content;
        mode.SelectionChanged += (_, _) => Refresh(); name.TextChanged += (_, _) => Refresh();
        choose.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "选择默认主图", FileTypeFilter = [FilePickerFileTypes.ImageAll] });
            if (files.FirstOrDefault() is { } selected) { source = selected; primary.IsChecked = true; Refresh(); }
        };
        create.Click += async (_, _) =>
        {
            if (busy) return; busy = true; message.Text = "正在创建模板…"; Refresh();
            try
            {
                var sizing = new WMCanvasSizing { Mode = mode.SelectedItem is Option<WMCanvasSizingMode> option ? option.Value : WMCanvasSizingMode.FollowPrimary };
                var parsed = WMAspectRatio.Parse(ratio.SelectedItem?.ToString() ?? "1:1")!; sizing.SetRatio(parsed.Width, parsed.Height);
                await using var photo = source is null ? null : new WMPhotoImportSource(source.Name, async token => { token.ThrowIfCancellationRequested(); return await source.OpenReadAsync(); });
                var result = await library.Local.CreateLocalAsync(new WMNewPosterTemplateOptions(name.Text ?? "", sizing, sizing.Mode == WMCanvasSizingMode.FollowPrimary || primary.IsChecked == true || photo is not null, photo));
                if (!result.IsSuccess) { message.Text = result.Message ?? "模板创建失败。"; return; }
                Close(result.TemplateId);
            }
            catch (Exception ex) { message.Text = ex.Message; }
            finally { busy = false; Refresh(); }
        };
        Refresh();
    }

    private void Refresh()
    {
        var fixedCanvas = mode.SelectedItem is Option<WMCanvasSizingMode> { Value: WMCanvasSizingMode.Fixed };
        ratio.IsVisible = primary.IsVisible = fixedCanvas;
        create.IsEnabled = !busy && !string.IsNullOrWhiteSpace(name.Text) && (fixedCanvas || source is not null);
        choose.Content = source?.Name ?? (fixedCanvas ? "选择默认主图（可选）" : "选择默认主图（必选）");
        choose.IsEnabled = mode.IsEnabled = ratio.IsEnabled = primary.IsEnabled = name.IsEnabled = !busy;
    }
}
