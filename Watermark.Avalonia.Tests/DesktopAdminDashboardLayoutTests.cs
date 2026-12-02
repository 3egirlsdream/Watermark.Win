using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAdminDashboardTests
{
    [AvaloniaFact]
    public async Task DesktopDashboard_ChangingAdministratorsClearsTheOldDataAndCancelsTheOldRequest()
    {
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "watermark-admin-account-tests")).CreateSubdirectory(Guid.NewGuid().ToString("N"));
        var accounts = new SignedOut();
        accounts.SetAccount("first-fixture-admin");
        var service = new Service();
        var window = new PhotoWorkspaceWindow(workingRoot: directory.FullName, accounts: accounts, adminDashboard: service);
        window.Show();
        try
        {
            Click("我的模板");
            Click("运营看板");
            var dashboard = window.GetVisualDescendants().OfType<AdminDashboardControls>().Single();
            Assert.Equal(1234, dashboard.Session.Data!.Summary.TotalUsers);

            service.Blocking = true;
            var previousLoad = dashboard.Session.LoadAsync(true);
            accounts.SetAccount("second-fixture-admin");
            Assert.True(service.Calls[1].Token.IsCancellationRequested);
            Assert.Null(dashboard.Session.Data);
            Pump(window);
            Assert.Equal(3, service.Calls.Count);
            service.Calls[1].Result.SetResult(Data(100));
            await previousLoad;
            Assert.Null(dashboard.Session.Data);
            service.Calls[2].Result.SetResult(Data(200));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (dashboard.Session.IsLoading && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.Equal(200, dashboard.Session.Data!.Summary.TotalUsers);
        }
        finally
        {
            foreach (var call in service.Calls) call.Result.TrySetResult(null);
            window.Close();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.False(window.IsVisible);
            if (directory.Exists) directory.Delete(true);
        }

        void Click(string name)
        {
            Pump(window);
            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
        }
    }
}
