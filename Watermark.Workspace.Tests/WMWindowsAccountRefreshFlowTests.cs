using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

[Collection(WMMembershipPaymentCollection.CollectionName)]
public sealed class WMWindowsAccountRefreshFlowTests
{
    [Theory]
    [InlineData("sign-out")]
    [InlineData("switch")]
    [InlineData("cancel")]
    [InlineData("normal")]
    [InlineData("startup")]
    public async Task WindowsRefresh_UpdatesOnlyTheAccountThatStillOwnsTheRequest(string action)
    {
        const string oldEmail = "old-account@example.test";
        const string newUserName = "legacy-user";
        const string oldId = "OLD-ACCOUNT";
        const string newId = "NEW-ACCOUNT";
        const string password = "synthetic test password";
        var oldHost = APIHelper.HOST;
        var oldDevice = Global.DeviceType;
        var oldUser = Global.CurrentUser;
        var oldBasePath = Global.AppPath.BasePath;
        var folder = Path.Combine(Path.GetTempPath(), "wm-account-refresh-" + Guid.NewGuid().ToString("N"));
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replySent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapPost("/api/Watermark/Login", async (HttpContext context) =>
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body);
            var userName = body.RootElement.GetProperty("user").GetString();
            if (userName == oldEmail)
            {
                context.Response.OnCompleted(() => { replySent.TrySetResult(); return Task.CompletedTask; });
                began.TrySetResult();
                await release.Task;
                return LoginReply(oldId, oldEmail, DateTime.Now.AddYears(1));
            }
            Assert.Equal(newUserName, userName);
            return LoginReply(newId, newUserName, null);
        });

        try
        {
            await app.StartAsync();
            APIHelper.HOST = app.Urls.Single();
            Global.DeviceType = DeviceType.Win;
            Global.AppPath.BasePath = folder + Path.DirectorySeparatorChar;
            Global.CurrentUser = action == "startup"
                ? new WMLoginChildModel()
                : new WMLoginChildModel { ID = oldId, USER_NAME = oldEmail, DISPLAY_NAME = "Old account" };
            var api = new APIHelper();
            await Global.WriteAccount2LocalAsync(oldEmail, api.GetMD5(password));
            var service = new WMAccountService(api, () => "fixture-device");
            var notifications = 0;
            service.Changed += () => Interlocked.Increment(ref notifications);
            var refresh = service.RefreshAsync(cancellation.Token);
            var timeout = TimeSpan.FromSeconds(5);
            await began.Task.WaitAsync(timeout);
            switch (action)
            {
                case "sign-out":
                    await service.SignOutAsync().WaitAsync(timeout);
                    Assert.False(service.State.IsAuthenticated);
                    break;
                case "switch":
                    Assert.True((await service.LoginAsync(new WMLoginRequest($" {newUserName} ", password), CancellationToken.None).WaitAsync(timeout)).Succeeded);
                    Assert.Equal(newId, service.State.UserId);
                    break;
                case "cancel":
                    cancellation.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.WaitAsync(timeout));
                    Assert.False(replySent.Task.IsCompleted);
                    break;
            }
            release.TrySetResult();
            await replySent.Task.WaitAsync(timeout);
            if (action != "cancel") await refresh.WaitAsync(timeout);

            var state = service.State;
            var stored = await Global.ReadLocalAsync();
            Assert.Equal(action == "switch" ? newId : action == "sign-out" ? null : oldId, state.UserId);
            Assert.Equal(action != "sign-out", state.IsAuthenticated);
            Assert.Equal(action is "normal" or "startup", state.IsVip);
            Assert.Equal(action == "switch" ? newUserName : action == "sign-out" ? string.Empty : oldEmail, stored.Item1);
            Assert.Equal(action == "cancel" ? 0 : 1, Volatile.Read(ref notifications));
        }
        finally
        {
            release.TrySetResult();
            APIHelper.HOST = oldHost;
            Global.DeviceType = oldDevice;
            Global.CurrentUser = oldUser;
            Global.AppPath.BasePath = oldBasePath;
            await app.StopAsync();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private static IResult LoginReply(string id, string userName, DateTime? expiry) => Results.Json(new API<WMLoginModel>
    {
        success = true,
        data = new WMLoginModel
        {
            data = new WMLoginChildModel { ID = id, USER_NAME = userName, DISPLAY_NAME = id, EXPIRE_DATE = expiry }
        }
    });
}
