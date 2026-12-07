using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly CollagePhotoPicker collagePhotos;
    private bool? mediaPaneBeforeCollage;
    private bool previewCollage;
    private bool returnCollageToLibrary;
    private bool returnCollageToGallery;

    private bool IsEditingCollage => directTemplateEditor?.Draft.PosterManifest.Kind == WMTemplateKind.Collage;

    private Task OpenCollageDesignerAsync(WMTemplateList? item, bool use, bool pickFirst = false,
        IReadOnlyList<string>? initialPhotoPaths = null, bool fromGallery = false) =>
        OpenLibraryTemplateEditorAsync(item?.ID, item?.Path, collage: true, use: use, pickFirst: pickFirst,
            initialPhotoPaths: initialPhotoPaths, fromGallery: fromGallery);

    private async Task ExitDirectTemplateAsync()
    {
        var returnToLibrary = returnCollageToLibrary;
        var returnToGallery = returnCollageToGallery;
        if (await ConfirmCloseDirectTemplateEditorAsync())
        {
            if (returnToLibrary) ShowLibrary(true);
            else if (returnToGallery) await ReturnToGalleryAsync();
        }
    }

    private Task ApplyCollagePresetAsync(WMCollageTemplate.LayoutPreset preset)
    {
        if (!CanEditApplied || ActiveTemplateEditor is not { } editor
            || editor.Draft.PosterManifest.Kind != WMTemplateKind.Collage)
            return Task.CompletedTask;

        IReadOnlyList<WMContainer>? created = null;
        editor.Mutate($"应用版式：{preset.Name}", () =>
        {
            created = WMCollageTemplate.ApplyPreset(editor.Draft, preset);
        }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
        if (created is { Count: > 0 })
            editor.Select(created[0].ID);
        return Task.CompletedTask;
    }

    private readonly StackPanel canvasPhotoActions;
    private readonly Border canvasPhotoActionsBar;

    private bool photoActionsQueued;

    private Border CreateCanvasPhotoActionsBar(out StackPanel actions)
    {
        actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        return new Border
        {
            IsVisible = false,
            Child = actions,
            Background = Brush("#F5FFFFFF"),
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(6, 4),
            Margin = new Thickness(8, 8, 8, 16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            BoxShadow = StudioTheme.FloatingShadow
        };
    }

    private void OnCanvasPhotoActionsChanged(WMTemplateChangeSet change)
    {
        if (photoActionsQueued || change.Phase is WMTemplateChangePhase.Begin or WMTemplateChangePhase.Update) return;
        photoActionsQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            photoActionsQueued = false;
            if (closed || closing) return;
            var editor = ActiveTemplateEditor;
            if (appliedComponents.IsExpanded || collageSidebar.IsVisible) appliedLayers.Present(editor);
            if (collageSidebar.IsVisible) collageSidebar.Present(editor, previewCollage);
            RefreshCanvasPhotoActions();
        });
    }

    private void RefreshCanvasPhotoActions()
    {
        canvasPhotoActions.Children.Clear();
        canvasPhotoActionsBar.IsVisible = canvasPhotoActions.IsVisible = false;
        var editor = ActiveTemplateEditor;
        if (editor?.SelectedControlId is not { } id || WMControlTree.Find(editor.Draft, id) is not WMContainer { IsLocked: false } container) return;
        bool Current() => CanEditApplied && ReferenceEquals(editor, ActiveTemplateEditor) && editor.SelectedControlId == id
            && ReferenceEquals(WMControlTree.Find(editor.Draft, id), container) && !container.IsLocked;
        if (WMCollageTemplate.IsFrame(editor.Draft, container))
        {
            var filled = !string.IsNullOrEmpty(container.Path);
            Add(filled ? "更换照片" : "选择照片", "images", primary: !filled, danger: false, () => collagePhotos.PickAsync(id));
            if (filled)
            {
                var slot = WMPosterAssetSlots.Find(editor.Draft, container);
                var hasCropOrPan = slot is not null && (slot.Crop.Settings is not null || slot.ContainedPhotoView is not null);
                if (hasCropOrPan)
                {
                    Add("重置取景", "arrow-counter-clockwise", primary: false, danger: false, () =>
                    {
                        editor.Mutate("重置取景", () =>
                        {
                            slot!.Crop.Settings = null;
                            slot.ContainedPhotoView = null;
                        }, WMTemplateChangeKind.Paint, [id]);
                        return Task.CompletedTask;
                    });
                }
                Add("清除照片", "trash", primary: false, danger: true, () =>
                {
                    editor.Mutate("清除照片", () => WMCollageTemplate.Assign(editor.Draft, container, null),
                        WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, [id]);
                    return Task.CompletedTask;
                });
            }
        }
        else
        {
            var hasImage = !string.IsNullOrEmpty(container.Path);
            Add(hasImage ? "更换背景图片" : "选择背景图片", "image", primary: !hasImage, danger: false, appliedInspector.ChooseContainerBackgroundAsync);
            if (hasImage)
                Add("清除背景图片", "trash", primary: false, danger: true, () => { appliedInspector.ClearContainerBackground(); return Task.CompletedTask; });
        }
        var visible = (appliedComponents.IsVisible || collageSidebar.IsVisible) && appliedAssetEditor is null && canvasPhotoActions.Children.Count > 0;
        canvasPhotoActionsBar.IsVisible = canvasPhotoActions.IsVisible = visible;

        void Add(string label, string iconName, bool primary, bool danger, Func<Task> action)
        {
            var foreground = primary ? StudioTheme.Accent : danger ? StudioTheme.Danger : StudioTheme.InkPrimary;
            var icon = new PhosphorIcon(iconName) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(icon, foreground);
            var text = new TextBlock
            {
                Text = label,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = foreground,
                VerticalAlignment = VerticalAlignment.Center
            };
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { icon, text }
                },
                Height = 28,
                MinHeight = 0,
                MinWidth = 0,
                Padding = new Thickness(11, 0),
                CornerRadius = new CornerRadius(999),
                Background = primary ? StudioTheme.AccentSoft : Brushes.Transparent,
                BorderBrush = primary ? StudioTheme.AccentBorder : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Classes = { "color-action" }
            };
            button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, primary ? StudioTheme.AccentSoftHover : danger ? StudioTheme.DangerSoft : StudioTheme.HoverSurface)
                }
            });
            AutomationProperties.SetName(button, label);
            button.Click += async (_, _) => { if (Current()) await RunAsync(action); };
            canvasPhotoActions.Children.Add(button);
        }
    }
}
