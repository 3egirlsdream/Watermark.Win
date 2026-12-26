using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI.Studios;

public abstract class MobileMediaStudioPage : MobileStudioPage
{
    private readonly MobileStudioLaunchContext context;
    private int statePosted;
    protected WMWorkspaceController Controller => Session!.Host.Controller;
    protected WMWorkspaceState State => Controller.State;
    protected MobileWorkspacePreview Preview { get; private set; } = null!;
    public bool HasPreview => Preview?.HasImage == true;
    public string? DisplayedPreviewUrl => Preview?.DisplayedUrl;

    protected MobileMediaStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, MobileStudioLaunchContext context,
        string exportName, bool showHistory, IReadOnlyList<Control>? toolbar = null)
        : base(services, gallery, preferences, exportName, toolbar, mediaStudio: true, showHistory: showHistory)
    {
        this.context = context;
    }

    protected void SetHeading(string label)
    {
        Heading.Child = new TextBlock
        {
            Text = label, FontSize = 17, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
    }

    protected void AttachPreview()
    {
        var cached = PlaceholderBitmap;
        Preview = new MobileWorkspacePreview(Session!.Host, studio: true, initialPlaceholder: cached);
        Preview.Notice += Gallery.ShowToast;
        Preview.DisplayedFrameChanged += OnPreviewDisplayedFrame;
        Stage.Children.Insert(1, Preview);
        if (cached is not null)
        {
            void HandoffOuter()
            {
                if (Disposing) return;
                if (Preview.HasDisplayedFrame) ReleasePlaceholder();
                else SetOuterPlaceholderVisible(false);
            }
            if (TopLevel.GetTopLevel(this) is { } top)
                top.RequestAnimationFrame(_ => HandoffOuter());
            else
                HandoffOuter();
        }
        Controller.Changed += QueueState;
        PresentState();
    }

    private void OnPreviewDisplayedFrame()
    {
        if (!Disposing && Preview.HasDisplayedFrame)
            ReleasePlaceholder();
    }

    private void QueueState(WMWorkspaceState _)
    {
        if (Interlocked.Exchange(ref statePosted, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref statePosted, 0);
            if (!Disposing) PresentState();
        });
    }

    protected void PresentState()
    {
        if (Disposing || Preview is null) return;
        var state = State;
        Preview.Present(state);
        PresentMediaState(state);
        RefreshCommands();
    }

    protected abstract void PresentMediaState(WMWorkspaceState state);

    protected async Task<IReadOnlyList<IWMPhotoImportSource>> PickGallerySourcesAsync(string title, bool multiple,
        IReadOnlySet<string>? exclude = null, IReadOnlySet<string>? excludePaths = null)
    {
        var entries = Gallery.StudioPhotoEntries.Concat(context.Entries)
            .DistinctBy(item => item.SourceUriOrPath)
            .Where(item => exclude?.Contains(item.EntryId) != true && excludePaths?.Contains(item.SourceUriOrPath) != true)
            .ToArray();
        var selected = new Dictionary<string, MobilePhotoEntry>(StringComparer.Ordinal);
        var rows = new StackPanel { Spacing = 4 };
        var scroll = Vertical(rows);
        var body = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new(14), RowSpacing = 8 };
        body.Children.Add(MobileVisuals.Text(title, 18, CurrentInk, FontWeight.SemiBold));
        Grid.SetRow(scroll, 1);
        body.Children.Add(scroll);
        var dialog = Gallery.ShowSheet<IReadOnlyList<MobilePhotoEntry>>(body);
        var confirm = ActionButton("添加所选", () => { dialog.Close(selected.Values.ToArray()); return Task.CompletedTask; }, primary: true);
        confirm.IsEnabled = false;
        var useSystemPicker = false;
        var actions = Row(4,
            ActionButton("取消", () => { dialog.Close([]); return Task.CompletedTask; }),
            ActionButton("系统相册", () => { useSystemPicker = true; dialog.Close(); return Task.CompletedTask; }), confirm);
        Grid.SetRow(actions, 2);
        body.Children.Add(actions);

        foreach (var entry in entries)
        {
            var button = ActionButton(entry.DisplayName, () =>
            {
                if (!multiple) dialog.Close([entry]);
                else
                {
                    if (!selected.Remove(entry.EntryId)) selected.Add(entry.EntryId, entry);
                    foreach (var row in rows.Children.OfType<Button>())
                        row.Background = row.Tag is string id && selected.ContainsKey(id) ? StudioTheme.AccentSoft : Brushes.Transparent;
                    confirm.IsEnabled = selected.Count > 0;
                }
                return Task.CompletedTask;
            });
            button.Tag = entry.EntryId;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            rows.Children.Add(button);
        }
        if (entries.Length == 0) rows.Children.Add(MobileVisuals.Text("当前图库没有可选照片", 13, CurrentInk));
        var result = await dialog.Result.WaitAsync(Token);
        if (useSystemPicker) return await Services.Photos.PickMultipleAsync(Token);
        if (result is null) return [];

        var sources = new List<IWMPhotoImportSource>(result.Count);
        try
        {
            foreach (var entry in result)
                sources.Add(await MobileGalleryImportSources.AcquireAsync(Services.Storage!, entry, Token));
            return sources;
        }
        catch
        {
            await WMNativePhotoSelection.DisposeSourcesAsync(sources);
            throw;
        }
    }

    protected ToggleSwitch Toggle(string label, bool value, Func<bool, Task> change)
    {
        var check = new ToggleSwitch { Content = label, OnContent = null, OffContent = null,
            MinHeight = 44, MinWidth = 44, IsChecked = value };
        AutomationProperties.SetName(check, label);
        check.IsCheckedChanged += async (_, _) => await change(check.IsChecked == true);
        return check;
    }

    protected NativeSelect Select(string label, IEnumerable<object> items, object? selected)
    {
        var select = new NativeSelect { TouchStyle = true, MinHeight = 44, MinWidth = 44, Height = 44,
            ItemsSource = items, SelectedItem = selected };
        AutomationProperties.SetName(select, label);
        return select;
    }

    protected override void ReleaseFeatureControls()
    {
        if (Session is not null) Controller.Changed -= QueueState;
        if (Preview is not null)
        {
            Preview.Notice -= Gallery.ShowToast;
            Preview.DisplayedFrameChanged -= OnPreviewDisplayedFrame;
            Preview.Dispose();
        }
    }
}
