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

            foreach (var id in new[] { "input0", "input1", "input2", "input3", "consent", "cancel" })
            {
                Press(PhysicalKey.Tab);
                Assert.True(Part(form, id).IsKeyboardFocusWithin, $"Expected focus on {id}.");
                if (id == "input2") Assert.IsType<TextBox>(window.FocusManager?.GetFocusedElement());
            }
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            var consent = Assert.IsType<CheckBox>(Part(form, "consent"));
            Assert.True(consent.IsFocused);
            Press(PhysicalKey.Space);
            Assert.True(consent.IsChecked);
            Assert.True(Part(form, "submit").IsEnabled);
            Press(PhysicalKey.Tab);
            Press(PhysicalKey.Tab);
            Assert.True(Part(form, "submit").IsFocused);
            Assert.Equal(0, service.UploadCalls);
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
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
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
            Assert.False(Assert.Single(window.GetVisualDescendants().OfType<DesktopTemplateUploadDialog>()).GetVisualDescendants().OfType<FKDialogTitleBar>().Single().CanClose);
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

}
