using Avalonia.Controls;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private Control? workspaceReturnFocus;

    private void ShowLibrary(bool visible)
    {
        if (closed || closing) return;
        PresentAuxiliary(visible ? DesktopAuxiliarySection.Templates : null);
        RefreshLibrary();
    }

    private Task ShowMarketAsync() => NavigateAuxiliaryAsync(DesktopAuxiliarySection.Market);
    private Task ShowMarketFavoritesAsync()
    {
        if (closed || closing) return Task.CompletedTask;
        PresentAuxiliary(DesktopAuxiliarySection.Market);
        return marketPage.ShowFavoritesAsync();
    }
    private Task ShowResourcesAsync() => NavigateAuxiliaryAsync(DesktopAuxiliarySection.Resources);
    private Task ShowPreferencesAsync() => NavigateAuxiliaryAsync(DesktopAuxiliarySection.Settings);
    private Task ShowDiagnosticsAsync() => NavigateAuxiliaryAsync(DesktopAuxiliarySection.Diagnostics);
    private Task ShowAdminAsync() => NavigateAuxiliaryAsync(DesktopAuxiliarySection.Admin);

    private async Task NavigateAuxiliaryAsync(DesktopAuxiliarySection section)
    {
        if (closed || closing) return;
        if (section == DesktopAuxiliarySection.Admin)
        {
            adminPage.RefreshAuthorization();
            if (!adminPage.Session.IsAuthorized) { ShowToast("当前账号没有管理员权限。", true); return; }
        }

        PresentAuxiliary(section);
        switch (section)
        {
            case DesktopAuxiliarySection.Templates:
                RefreshLibrary();
                break;
            case DesktopAuxiliarySection.Market:
                await marketPage.ShowFeedAsync();
                break;
            case DesktopAuxiliarySection.Resources: await resourcesPage.ActivateAsync(); break;
            case DesktopAuxiliarySection.Settings: await preferencesPage.LoadAsync(); break;
            case DesktopAuxiliarySection.Diagnostics: await diagnosticsPage.ActivateAsync(); break;
            case DesktopAuxiliarySection.Admin: await adminPage.ActivateAsync(); break;
        }
    }

    private void PresentAuxiliary(DesktopAuxiliarySection? section)
    {
        var wasVisible = libraryPage.IsVisible;
        if (!wasVisible && section is null) return;
        HideAssetHover();
        var focused = FocusManager?.GetFocusedElement() as Control;
        if (!wasVisible)
        {
            workspaceReturnFocus = focused is { IsEffectivelyVisible: true } &&
                focused.GetVisualAncestors().Any(control => ReferenceEquals(control, workspacePage) || ReferenceEquals(control, workspaceToolbar)) ? focused : null;
            previewPane.EndComparison();
            moreMenu.Close(); accountButton.Close();
        }
        if (marketPage.IsVisible && section != DesktopAuxiliarySection.Market) marketPage.Deactivate();
        if (preferencesPage.IsVisible && section != DesktopAuxiliarySection.Settings) preferencesPage.Deactivate();
        if (resourcesPage.IsVisible && section != DesktopAuxiliarySection.Resources) resourcesPage.Deactivate();
        if (diagnosticsPage.IsVisible && section != DesktopAuxiliarySection.Diagnostics) diagnosticsPage.Deactivate();
        if (adminPage.IsVisible && section != DesktopAuxiliarySection.Admin) adminPage.Deactivate();

        templatePage.IsVisible = section == DesktopAuxiliarySection.Templates;
        marketPage.IsVisible = section == DesktopAuxiliarySection.Market;
        preferencesPage.IsVisible = section == DesktopAuxiliarySection.Settings;
        resourcesPage.IsVisible = section == DesktopAuxiliarySection.Resources;
        diagnosticsPage.IsVisible = section == DesktopAuxiliarySection.Diagnostics;
        adminPage.IsVisible = section == DesktopAuxiliarySection.Admin;
        workspacePage.IsVisible = section is null;
        libraryPage.IsVisible = section.HasValue;

        if (section is { } target)
        {
            var contentWidth = Math.Max(0, ClientSize.Width - mediaPane.Bounds.Width);
            templatePage.SetDesktopViewportWidth(contentWidth);
            resourcesPage.SetDesktopViewportWidth(contentWidth);
            marketPage.SetDesktopViewportWidth(contentWidth);
            libraryPage.Present(target);
            if (!wasVisible) libraryPage.Back.Focus();
            else if (focused is not { IsEffectivelyVisible: true }) libraryPage.FocusNavigation();
        }
        else
        {
            var restore = workspaceReturnFocus;
            workspaceReturnFocus = null;
            if (focused is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
                && focused.GetVisualAncestors().Any(control => ReferenceEquals(control, mediaPane))) return;
            if (restore is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } || !restore.Focus())
                workspaceToolbar.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.IsEffectivelyEnabled)?.Focus();
        }
    }
}
