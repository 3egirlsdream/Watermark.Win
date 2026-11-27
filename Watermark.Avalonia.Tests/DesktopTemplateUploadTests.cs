using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAccountMarketTests
{
    [AvaloniaTheory]
    [InlineData(625)]
    [InlineData(480)]
    public async Task TemplateUpload_TabReachesTheEditablePointsFieldAndEnablesSubmitAfterConsent(int height)
    {
        var trigger = new Button { Content = "上传入口" };
        var surface = new Grid { Children = { trigger } };
        var window = new Window { Width = 982, Height = height, Content = surface };
        window.Show();
        Assert.True(trigger.Focus());
        var service = new Market { Defaults = new("样本名称", "样本描述", 5, "样本") };
        using var form = new DesktopTemplateUploadForm(service, new WMTemplateList { ID = "KEYBOARD-UPLOAD" });
        await using var dialog = new DesktopTemplateUploadDialog(window, trigger, form);
        surface.Children.Add(dialog);
        try
        {
            await WaitAsync(() => Field(form, "模板名称").IsEnabled);
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(Part(form, "submit").IsEnabled);

            string[] order = ["close", "input0", "input1", "input2", "input3", "consent", "cancel"];
            foreach (var id in order)
            {
                var control = Part(form, id);
                var icon = control.GetVisualDescendants().OfType<PhosphorIcon>().SingleOrDefault();
                var iconPosition = icon?.TranslatePoint(default, control);
                Press(PhysicalKey.Tab);
                Assert.True(control.IsKeyboardFocusWithin, $"Expected focus on {id}.");
                Assert.Equal(iconPosition, icon?.TranslatePoint(default, control));
                if (id == "input2")
                {
                    var editor = Assert.IsType<TextBox>(window.FocusManager?.GetFocusedElement());
                    Assert.Contains(control, editor.GetVisualAncestors());
                }
            }
            Press(PhysicalKey.Tab);
            Assert.True(Part(form, "close").IsFocused);
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Part(form, "cancel").IsFocused);
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            var consent = Assert.IsType<CheckBox>(Part(form, "consent"));
            Assert.True(consent.IsFocused);
            var mark = Assert.Single(consent.GetVisualDescendants().OfType<Border>(), item => item.Name == "mark");
            var tint = Assert.Single(consent.GetVisualDescendants().OfType<Border>(), item => item.Name == "consentFocus");
            Assert.True(tint.IsVisible);
            Assert.Equal(new Size(40, 40), tint.Bounds.Size);
            Assert.Equal(new Point(mark.Bounds.Width / 2, mark.Bounds.Height / 2),
                tint.TranslatePoint(new Point(20, 20), mark));
            Assert.Equal(Color.Parse("#1F000000"), Assert.IsAssignableFrom<ISolidColorBrush>(tint.Background).Color);
            Press(PhysicalKey.Space);
            Assert.True(consent.IsChecked);
            Assert.Equal(Color.Parse("#1F4318FF"), Assert.IsAssignableFrom<ISolidColorBrush>(tint.Background).Color);
            Assert.True(Part(form, "submit").IsEnabled);
            Press(PhysicalKey.Tab);
            Press(PhysicalKey.Tab);
            var submit = Part(form, "submit");
            Assert.True(submit.IsFocused);
            var presenter = Assert.Single(submit.GetVisualDescendants().OfType<ContentPresenter>());
            Assert.Equal(Color.Parse("#5A34FF"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
            Assert.Equal(default, presenter.BorderThickness);
            Assert.Equal(0, service.UploadCalls);

            var scroll = Assert.Single(dialog.GetVisualDescendants().OfType<ScrollViewer>(), viewer => ReferenceEquals(viewer.Content, form));
            Assert.Equal(height == 480, scroll.Offset.Y > 0);
            Press(PhysicalKey.Escape);
            Assert.False(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(trigger.IsFocused);
        }
        finally { window.Close(); }

        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            window.UpdateLayout();
        }
    }

    [AvaloniaTheory]
    [InlineData(625)]
    [InlineData(365)]
    public async Task TemplateUpload_MatchesOriginalFieldCentersAndScrollsToTheFooter(int height)
    {
        var surface = new Grid();
        var background = new Border();
        surface.Children.Add(background);
        var window = new Window { Width = 982, Height = height, Content = surface };
        using var form = new DesktopTemplateUploadForm(new Market { Defaults = new("夏日海报", "拍摄日期和相机信息", 5, "风景;海报") },
            new WMTemplateList { ID = "UPLOAD", Canvas = new WMCanvas { Name = "本地模板" } });
        await using var dialog = new DesktopTemplateUploadDialog(window, background, form);
        surface.Children.Add(dialog);
        window.Show();
        try
        {
            await WaitAsync(() => Field(form, "模板名称").IsEnabled);
            window.UpdateLayout();
            var frame = Part(dialog, "frame");
            // Windows WebView2 at 982x625 and 982x365, recorded at 200% display scale.
            var frameHeight = Math.Min(557.09375, height * .9);
            CheckRect(Part(form, "header"), form, 0, 0, 420, 66.5);
            CheckRect(Part(form, "close"), form, 354, 19.75, 50, 28);
            Assert.Equal(new Size(16, 16), ((Control)((Button)Part(form, "close")).Content!).Bounds.Size);
            for (var index = 0; index < 4; index++)
            {
                var y = 113.09375 + index * 78;
                CheckRect(Part(form, $"slot{index}"), form, 18, y, 384, 40);
                CheckRect(Part(form, $"input{index}"), form, 30, y + 4, 360, 32);
                CheckRect(Part(form, $"label{index}"), form, 30, y - 6, index == 3 ? 24 : 48, 15);
            }
            Assert.Equal(global::Avalonia.Media.TextAlignment.Left, ((NumericUpDown)Part(form, "input2")).TextAlignment);
            CheckRect(Part(form, "consent"), form, 18, 433.09375, 384, 58);
            CheckRect(Part(form, "cancel"), form, 238.5, 513.09375, 64, 36);
            var button = (Button)Part(form, "submit");
            CheckRect(button, form, 310.5, 513.09375, 93.5, 36);
            Assert.False(button.IsEnabled);
            Assert.Equal(1, button.Opacity);
            Assert.Equal(global::Avalonia.Layout.HorizontalAlignment.Center, button.HorizontalContentAlignment);
            CheckRect(frame, surface, 281, (height - frameHeight) / 2, 420, frameHeight);

            if (height == 365)
            {
                var scroll = Assert.IsType<ScrollViewer>(((Border)frame).Child);
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                scroll.Offset = new Vector(0, scroll.Extent.Height);
                window.UpdateLayout();
                Assert.True(button.TranslatePoint(default, scroll)!.Value.Y + button.Bounds.Height <= scroll.Bounds.Height + .1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task WorkspaceUpload_RequiresConsentBlocksDuplicateSubmitAndRestoresFocusAfterRetry()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-upload-tests", Guid.NewGuid().ToString("N"));
        var library = Path.Combine(root, "library");
        var config = Path.Combine(library, "Templates", "UPLOAD", "config.json");
        await new WMTemplateStore().SaveAsync(new WMCanvas
        {
            ID = "UPLOAD", Name = "上传验收模板", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
        }, Path.GetDirectoryName(Path.GetDirectoryName(config))!);
        var original = await File.ReadAllBytesAsync(config);
        var result = new TaskCompletionSource<WMTemplateMarketplaceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Market { Defaults = new("原发布名称", "原说明", 5, "风景；海报;风景 "), Upload = () => result.Task };
        var account = new Accounts { State = new(true, "fixture-user", "验收账号", null, null, false, 0, null) };
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: library, accounts: account, marketplace: service);
        window.Show();
        try
        {
            await WaitAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "我的模板"));
            Click(window, "我的模板");
            await WaitAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "上传模板 上传验收模板"));
            var trigger = FindButton(window, "上传模板 上传验收模板");
            Assert.True(trigger.Focus());
            Click(window, "上传模板 上传验收模板");
            await WaitAsync(() => window.GetVisualDescendants().OfType<DesktopTemplateUploadForm>().Any());
            var form = Assert.Single(window.GetVisualDescendants().OfType<DesktopTemplateUploadForm>());
            Assert.Empty(window.OwnedWindows);
            await WaitAsync(() => Field(form, "模板名称").IsEnabled);
            Assert.Equal("原发布名称", Field(form, "模板名称").Text);
            Assert.Equal("风景;海报", Field(form, "标签").Text);
            Click(form, "上传到市场");
            Assert.Equal(0, service.UploadCalls);
            Assert.IsType<CheckBox>(Part(form, "consent")).IsChecked = true;
            Click(form, "上传到市场"); Click(form, "上传到市场");
            Assert.Equal(1, service.UploadCalls);
            Assert.Equal(new WMTemplateUploadRequest("UPLOAD", "原发布名称", 5, "原说明", "风景;海报"), service.Uploaded);
            Assert.True(Part(form, "progress").IsEffectivelyVisible);
            Assert.False(Part(form, "close").IsEnabled);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.True(form.IsEffectivelyVisible);

            result.SetResult(new(WMTemplateMarketplaceStatus.Failed, "合成上传失败"));
            await WaitAsync(() => Part(form, "submit").IsEnabled);
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>(), toast => toast.IsEffectivelyVisible);
            Assert.Contains(toast.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "合成上传失败");
            Assert.False(Part(form, "progress").IsEffectivelyVisible);
            service.Upload = () => Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));
            Click(form, "上传到市场");
            await WaitAsync(() => !form.IsEffectivelyVisible);
            Assert.Equal(2, service.UploadCalls);
            Assert.True(trigger.IsFocused);
            Assert.Equal(original, await File.ReadAllBytesAsync(config));
        }
        finally
        {
            result.TrySetResult(new(WMTemplateMarketplaceStatus.Cancelled));
            if (window.GetVisualDescendants().OfType<DesktopTemplateUploadForm>().FirstOrDefault() is { } form)
            {
                await WaitAsync(() => !form.IsBusy);
                form.RequestClose();
            }
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static Control Part(Control parent, string id) => Assert.Single(parent.GetVisualDescendants().OfType<Control>(),
        control => AutomationProperties.GetAutomationId(control) == "desktop-template-upload-" + id);

    private static void CheckRect(Control control, Visual target, double x, double y, double width, double height)
    {
        var rect = new Rect(control.TranslatePoint(default, target)!.Value, control.Bounds.Size);
        foreach (var (actual, expected) in new[] { (rect.X, x), (rect.Y, y), (rect.Width, width), (rect.Height, height) })
            Assert.True(Math.Abs(actual - expected) <= .12, $"{AutomationProperties.GetAutomationId(control)} expected {expected} but measured {actual}. Rect {rect}");
    }
}
