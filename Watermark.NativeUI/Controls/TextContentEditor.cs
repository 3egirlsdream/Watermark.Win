using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Detached native version of ExifConfig. Preview text uses the shared resolver, never an image render.</summary>
public sealed partial class TextContentEditor : Grid, IDisposable
{
    private readonly List<WMExifConfigInfo> entries;
    private readonly IReadOnlyList<WMTextField> fields = WMTextContentFields.Build();
    private readonly Grid panes = new() { ColumnDefinitions = new ColumnDefinitions("1.12*,.88*") };
    private readonly StackPanel composition = new() { Spacing = 0 };
    private readonly StackPanel settings = new() { Spacing = 12 };
    private readonly StackPanel fieldList = new() { Spacing = 8 };
    private readonly Dictionary<WMExifConfigInfo, Control> tokens = [];
    private readonly Dictionary<WMTextFieldCategory, Button> categoryButtons = [];
    private TextBlock preview = new() { FontSize = 17, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock count;
    private readonly TextBox search = new() { Watermark = "搜索字段名称、英文标识或示例值", MinHeight = 34, FontSize = 11 };
    private readonly ScrollViewer composeScroll;
    private readonly DesktopChoicePopupHost? desktopChoices;
    private readonly Border library;
    private readonly NativeToast toast = new();
    private readonly string[] fonts;
    private WMExifConfigInfo? selected;
    private WMTextFieldCategory category = WMTextFieldCategory.Common;
    private bool syncing, libraryOpen, showStyles, disposed;
    private readonly bool mobileStyle;
    private readonly Func<NativeNumericRequest, INativeNumericPresentation>? numericFactory;
    private readonly List<IDisposable> settingEditors = [];
    private readonly List<NativeSelect> settingChoices = [],persistentChoices = [];
    private long settingsVersion;
    private readonly List<TextBlock> settingErrors = [];
    private bool? reportedLibrary;
    public bool IsFieldLibraryOpen => libraryOpen;
    public bool CloseOnEscape { get; set; } = true;
    public event Action<bool>? FieldLibraryChanged;
    public bool TryHandleBack()
    {
        foreach(var choice in settingChoices.Concat(persistentChoices))if(choice.TryHandleBack())return true;
        foreach(var card in settingEditors.OfType<DesktopFontStyleEditor>())if(card.TryHandleBack())return true;
        if (!libraryOpen) return false;
        CloseFieldLibrary(); return true;
    }
    public string BoundContainerId { get; private set; }
    public IReadOnlyList<WMExifConfigInfo> Entries => entries;
    public string PreviewText => WMTextContentPreview.Resolve(entries);
    public event Action? Completed;
    public event Action? Cancelled;

    public TextContentEditor(WMText text, IReadOnlyDictionary<string, string>? sources = null, IEnumerable<string>? fontNames = null, bool mobileStyle = false,
        Func<NativeNumericRequest, INativeNumericPresentation>? numericFactory = null)
    {
        this.mobileStyle = mobileStyle; this.numericFactory = numericFactory;
        entries = (text.Exifs ?? []).Select(WMTextContentFields.CloneEntry).ToList(); selected = entries.FirstOrDefault();
        BoundContainerId = text.BindedContainerId ?? "";
        if (string.IsNullOrWhiteSpace(BoundContainerId) && sources?.Count > 0) BoundContainerId = sources.First().Key;
        // The resource manager generates font preview bitmaps; this editor only needs filenames.
        var localFonts = fontNames ?? (Directory.Exists(Global.AppPath.FontFolder)
            ? Directory.EnumerateFiles(Global.AppPath.FontFolder).Select(Path.GetFileName).OfType<string>() : []);
        fonts = localFonts.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        RowDefinitions = new RowDefinitions("56,*"); Background = Brush("#F7F8FA");
        AutomationProperties.SetName(this, "编辑文字内容");
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(16, 0) };
        Button? cancel = null;
        if (mobileStyle)
        {
            cancel = Command("取消", null, () => Cancelled?.Invoke());
            cancel.HorizontalAlignment = HorizontalAlignment.Left;
            header.Children.Add(cancel);
        }
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (mobileStyle)
        {
            var titleText = new TextBlock { Text = "编辑文字内容", FontWeight = FontWeight.Bold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
            title.Children.Add(titleText);
        }
        count = mobileStyle ? Caption("", 9, "#98A2B0") : DesktopCopy("", 11, 16, "#59606B");
        count.HorizontalAlignment = HorizontalAlignment.Center; title.Children.Add(count); Grid.SetColumn(title, 1); header.Children.Add(title);
        var done = Command("完成", null, Complete);
        if (mobileStyle)
        {
            done.Foreground = Brush("#176FD1");
            done.FontWeight = FontWeight.Bold;
        }
        done.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(done, 2); header.Children.Add(done);
        if(!mobileStyle)DesktopHeaderCommand(done,true);
        var headerFrame=new Border { Child = header, Background = mobileStyle?Brushes.White:Brush("#FAFFFFFF"), BorderBrush = Brush("#DDE3EA"), BorderThickness = new Thickness(0, 0, 0, 1) };
        AutomationProperties.SetAutomationId(headerFrame,"text-content-header");Children.Add(headerFrame);

        var compose = new StackPanel { Spacing = mobileStyle ? 18 : 16, Margin = new Thickness(20, 18, mobileStyle?20:30, 24) };
        composeScroll = new ScrollViewer { Content = compose, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        if (!mobileStyle) desktopChoices = new DesktopChoicePopupHost(this, composeScroll, SetDesktopChoicePopupBottom);
        var previewSection = new StackPanel { Spacing = 8 }; previewSection.Children.Add(mobileStyle?Heading("实际效果", "使用模板示例数据"):DesktopSectionHeading("实际效果", "使用模板示例数据"));
        if(mobileStyle){var previewBody = new StackPanel { Spacing = 10 }; previewBody.Children.Add(Caption("LIVE PREVIEW", 8, "#8C9AAC")); previewBody.Children.Add(preview);previewSection.Children.Add(Card(previewBody, 16));}
        else previewSection.Children.Add(DesktopPreview());
        compose.Children.Add(previewSection);
        var contentSection = new StackPanel { Spacing = mobileStyle ? 9 : 8 }; contentSection.Children.Add(mobileStyle?Heading("内容", "固定文字与照片信息可以混排"):DesktopSectionHeading("内容", "固定文字与照片信息可以混排"));
        composerSurface = Card(composition, 12);
        if (!mobileStyle)
        {
            composerSurface.MinHeight = 112;
            composerSurface.CornerRadius = new(10);
            composerSurface.Classes.Add("text-composer-surface");
            composerSurface.ClearValue(Border.BorderBrushProperty);
            AutomationProperties.SetAutomationId(composerSurface, "text-composer");
        }
        contentSection.Children.Add(composerSurface);
        var actions = new WrapPanel();
        if (!mobileStyle)
        {
            actions.ItemSpacing = actions.LineSpacing = 7;
            actions.Margin = new(0, 1, 0, 0);
            AutomationProperties.SetAutomationId(actions, "text-composer-actions");
        }
        actions.Children.Add(ComposerCommand("自定义文字", "text-t", AddLiteral));
        actions.Children.Add(ComposerCommand("插入照片信息", "database", () => { libraryOpen = true; ResizePanes(); search.Focus(); }, accent: true));
        actions.Children.Add(ComposerCommand("换行", "arrow-right", () => Insert(new() { Prefix = "\n", SeparatorAfter = "" })));
        contentSection.Children.Add(actions);
        if (sources?.Count > 1)
        {
            var options = sources.Select(pair => (pair.Key, pair.Value));
            contentSection.Children.Add(mobileStyle
                ? Choice("照片来源", BoundContainerId, options, value => BoundContainerId = value, persistent: true)
                : DesktopPhotoSource(options));
        }
        compose.Children.Add(contentSection); compose.Children.Add(settings);
        panes.Children.Add(composeScroll);

        if(!mobileStyle)library=DesktopFieldLibrary();
        else
        {
        var fieldPane = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), Margin = new Thickness(16, 18, 16, 16), RowSpacing = 12 };
        var fieldHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        fieldHeading.Children.Add(Heading("照片信息", "插入到当前片段之后"));
        var back = Command("返回内容编辑", "arrow-left", () => { libraryOpen = false; ResizePanes(); });
        back.Width = 28; back.Content = new PhosphorIcon("arrow-left") { Width = 15, Height = 15 }; Grid.SetColumn(back, 1); fieldHeading.Children.Add(back);
        fieldPane.Children.Add(fieldHeading); AutomationProperties.SetName(search, "搜索照片信息");
        search.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) RenderFields(); }; Grid.SetRow(search, 1); fieldPane.Children.Add(search);
        var categories = new WrapPanel();
        foreach (var (key, label) in new[] { (WMTextFieldCategory.Common, "常用"), (WMTextFieldCategory.Camera, "相机与镜头"), (WMTextFieldCategory.Exposure, "曝光"),
            (WMTextFieldCategory.Date, "日期"), (WMTextFieldCategory.Location, "位置"), (WMTextFieldCategory.All, "全部") })
        {
            var button = Command(label, null, () => { category = key; RenderFields(); }); button.FontSize = 10; button.Margin = new Thickness(0, 0, 3, 4);
            categoryButtons[key] = button; categories.Children.Add(button);
        }
        Grid.SetRow(categories, 2); fieldPane.Children.Add(categories);
        var fieldScroll = new ScrollViewer { Content = fieldList, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(fieldScroll, "照片信息字段"); Grid.SetRow(fieldScroll, 3); fieldPane.Children.Add(fieldScroll);
        library = new Border { Child = fieldPane, Background = Brushes.White, BorderBrush = Brush("#DDE3EA"), BorderThickness = new Thickness(1, 0, 0, 0) };
        }
        if (!mobileStyle) PrepareDesktopLayout(header, cancel, done, compose, contentSection, actions);
        Grid.SetColumn(library, 1); panes.Children.Add(library); Grid.SetRow(panes, 1); Children.Add(panes);
        Grid.SetRowSpan(toast, 2); Children.Add(toast);
        SizeChanged += (_, _) => ResizePanes();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { if(TryHandleBack()) { e.Handled=true;return; } if (CloseOnEscape) Cancelled?.Invoke(); e.Handled = true; }
            else if (e.Key == Key.Enter && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))) { Complete(); e.Handled = true; }
        };
        RebuildComposer(); RenderSettings(); RenderFields(); UpdatePreview();
    }

    public bool CommitPendingInputs()
    {
        foreach (var card in settingEditors.OfType<DesktopFontStyleEditor>()) card.CommitPendingInputs();
        foreach (var field in settingEditors.OfType<InspectorColorField>()) field.CommitPendingText(force: true);
        foreach (var field in settingEditors.OfType<INativeNumericPresentation>()) field.CloseEditor();
        if (!settingErrors.Any(error => error.IsVisible)) return true;
        if (libraryOpen) { libraryOpen = false; ResizePanes(); }
        return false;
    }
    private void Complete() { if (!disposed && CommitPendingInputs()) Completed?.Invoke(); }
    public List<WMExifConfigInfo> CopyEntries() => entries.Select(WMTextContentFields.CloneEntry).ToList();
    private void ResizePanes()
    {
        UpdateDesktopPreview();
        if (mobileStyle)
        {
            panes.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetColumn(library, 0); library.IsVisible = libraryOpen; composeScroll.IsVisible = !libraryOpen;
        }
        else ResizeDesktopPanes();
        if (reportedLibrary != libraryOpen) { reportedLibrary = libraryOpen; FieldLibraryChanged?.Invoke(libraryOpen); }
    }
    private void CloseFieldLibrary()
    {
        libraryOpen = false; ResizePanes();
        if (compactDesktop) desktopActions[1].Focus();
    }
    private void AddLiteral() => Insert(new() { Prefix = entries.Count == 0 ? "文字" : "自定义文字", SeparatorAfter = " " });
    private void Insert(WMExifConfigInfo entry)
    {
        if (disposed) return;
        entries.Insert(selected is null ? entries.Count : entries.IndexOf(selected) + 1, entry); selected = entry;
        if (mobileStyle) CloseFieldLibrary();
        RebuildComposer(); RenderSettings(); RenderFields(); UpdatePreview();
    }
    private void Select(WMExifConfigInfo entry)
    {
        if (ReferenceEquals(selected, entry)) return;
        selected = entry; RefreshTokens(); RenderSettings();
    }
    private void Move(int delta)
    {
        if (selected is { } entry) MoveEntry(entry, delta);
    }
    private void MoveEntry(WMExifConfigInfo entry, int delta)
    {
        var index = entries.IndexOf(entry); var target = index + delta;
        if (index < 0 || target < 0 || target >= entries.Count) return;
        (entries[index], entries[target]) = (entries[target], entries[index]); RebuildComposer(); RenderSettings(); UpdatePreview();
    }
    private void Remove()
    {
        if (selected is null) return;
        var index = entries.IndexOf(selected); entries.RemoveAt(index); selected = entries.Count == 0 ? null : entries[Math.Min(index, entries.Count - 1)];
        RebuildComposer(); RenderSettings(); RenderFields(); UpdatePreview();
    }
    private void RebuildComposer()
    {
        composition.Children.Clear(); tokens.Clear();
        if (!mobileStyle) composerSurface.Padding = new(compactDesktop ? 11 : entries.Count == 0 ? 8 : 13);
        WrapPanel Row()
        {
            var row = new WrapPanel();
            if (!mobileStyle) { row.ItemSpacing = 6; row.LineSpacing = 7; }
            composition.Children.Add(row);
            return row;
        }
        var current = Row();
        if (entries.Count == 0)
        {
            if (mobileStyle) current.Children.Add(Command("输入自定义文字", "text-t", AddLiteral));
            else { composition.Children.Clear(); composition.Children.Add(DesktopEmptyComposer()); }
            RenderCompactSegments();
            return;
        }
        foreach (var entry in entries)
        {
            Control token;
            if (IsLiteral(entry) && !IsBreak(entry))
            {
                var input = new TextBox { Text = entry.Prefix ?? "", Watermark = "输入文字", MinWidth = 70, MaxWidth = 260, MinHeight = 32, FontSize = 12, Padding = new Thickness(8, 0), VerticalContentAlignment = VerticalAlignment.Center };
                if (!mobileStyle) ConfigureDesktopLiteral(input);
                AutomationProperties.SetName(input, "自定义文字");
                bool IsCurrent() => !disposed && tokens.TryGetValue(entry, out var currentToken) && ReferenceEquals(currentToken, input);
                if (mobileStyle) input.GotFocus += (_, _) => { if (IsCurrent()) Select(entry); };
                else input.AddHandler(PointerReleasedEvent, (_, args) =>
                {
                    if (args.InitialPressMouseButton == MouseButton.Left && input.IsPointerOver && IsCurrent()) Select(entry);
                }, RoutingStrategies.Bubble, handledEventsToo: true);
                input.PropertyChanged += (_, change) =>
                {
                    if (change.Property != TextBox.TextProperty || syncing || !IsCurrent()) return;
                    entry.Prefix = input.Text ?? ""; UpdatePreview();
                    if (!mobileStyle) UpdateDesktopLiteralWidth(input);
                    if (ReferenceEquals(selected, entry)) RenderSettings();
                };
                token = input;
            }
            else token = mobileStyle
                ? Command(TokenText(entry), IsBreak(entry) ? "arrow-right" : "database", () => Select(entry))
                : DesktopToken(entry);
            if (mobileStyle) token.Margin = new Thickness(0, 0, 6, 6);
            tokens[entry] = token;
            current.Children.Add(mobileStyle ? token : DesktopOutlinedControl(token));
            if (IsBreak(entry) || entry.SeparatorAfter == "\n")
            {
                if (!mobileStyle) current.Margin = new(0, 0, 0, 14);
                current = Row();
            }
        }
        RefreshTokens();
        RenderCompactSegments();
    }
    private void RefreshTokens()
    {
        syncing = true;
        try
        {
            foreach (var (entry, token) in tokens)
            {
                var active = ReferenceEquals(entry, selected);
                if (!mobileStyle) { RefreshDesktopToken(entry, token, active); continue; }
                if (token is TextBox input) { if (input.Text != entry.Prefix) input.Text = entry.Prefix ?? ""; input.BorderBrush = Brush(active ? "#176FD1" : "#DDE3EA"); }
                else if (token is Button button)
                {
                    button.Content = CommandContent(TokenText(entry), IsBreak(entry) ? "arrow-right" : "database");
                    button.Background = Brush(active ? "#DCEBFF" : "#EDF5FF"); button.Foreground = Brush("#176FD1");
                }
            }
        }
        finally { syncing = false; }
        RefreshCompactSegments();
    }
    private void UpdatePreview()
    {
        try
        {
            var text = PreviewText;
            previewEmpty = string.IsNullOrWhiteSpace(text);
            preview.Text = previewEmpty ? "尚未添加文字" : mobileStyle ? text : DesktopPreviewDisplayText(text);
            UpdateDesktopPreview();
        }
        catch (Exception ex) { toast.Show(ex.Message, true); }
        count.Text = $"{entries.Count} 个内容片段";
    }
    private void RenderFields()
    {
        if(!mobileStyle){RenderDesktopFields();return;}
        fieldList.Children.Clear();
        foreach (var (key, button) in categoryButtons) { button.Background = Brush(key == category ? "#EDF5FF" : "#F5F7F9"); button.Foreground = Brush(key == category ? "#176FD1" : "#6B788B"); }
        foreach (var field in WMTextContentFields.Filter(fields, category, search.Text))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            void Add() => Insert(new() { Key = field.Key, Value = field.Value, Prefix = "", Suffix = "", SeparatorAfter = " " });
            var text = new StackPanel { Spacing = 4 }; text.Children.Add(Caption(field.Name, 12, "#344256")); text.Children.Add(Caption(field.Key, 9, "#98A2B0"));
            text.Children.Add(new TextBlock { Text = field.Value, FontSize = 11, Foreground = Brush("#748197"), TextTrimming = TextTrimming.CharacterEllipsis });
            var main = new Button { Content = text, Classes = { "tool" }, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0) }; main.Click += (_, _) => Add();
            AutomationProperties.SetName(main, "插入 " + field.Name); row.Children.Add(main);
            var action = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center }; var used = entries.Count(entry => entry.Key == field.Key);
            if (used > 0) action.Children.Add(Caption($"已使用 {used} 次", 9, "#98A2B0"));
            var plus = Command("插入 " + field.Name, "plus", Add); plus.Width = 28; plus.Content = new PhosphorIcon("plus") { Width = 15, Height = 15 }; action.Children.Add(plus);
            Grid.SetColumn(action, 1); row.Children.Add(action); fieldList.Children.Add(Card(row, 12));
        }
        if (fieldList.Children.Count == 0) fieldList.Children.Add(Caption("没有匹配的照片信息", 11, "#98A2B0"));
    }
    private static bool IsLiteral(WMExifConfigInfo entry) => string.IsNullOrWhiteSpace(entry.Key);
    private static bool IsBreak(WMExifConfigInfo entry) => IsLiteral(entry) && entry.Prefix == "\n";
    private static string TokenText(WMExifConfigInfo entry) => IsBreak(entry) ? "换行" : WMTextContentFields.Name(entry.Key) + " · " + WMTextContentPreview.ResolveEntry(entry);
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static TextBlock Caption(string text, double size, string color) => new() { Text = text, FontSize = size, Foreground = Brush(color), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private static Control Heading(string title, string detail)
    { var panel = new StackPanel { Spacing = 4 }; panel.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brush("#4D5A6C") }); panel.Children.Add(Caption(detail, 9, "#98A2B0")); return panel; }
    private static Border Card(Control content, double padding) => new() { Child = content, Padding = new Thickness(padding), Background = Brushes.White, BorderBrush = Brush("#DDE3EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
    private static Control CommandContent(string label, string? icon)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) content.Children.Add(new PhosphorIcon(icon) { Width = 15, Height = 15 });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 11, TextWrapping = TextWrapping.Wrap }); return content;
    }
    private static Button Command(string label, string? icon, Action action)
    {
        var button = new Button { Content = CommandContent(label, icon), Classes = { "tool" }, Padding = new Thickness(8, 0), MinHeight = 32, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label); button.Click += (_, _) => action(); return button;
    }
    public void Dispose() { if (disposed) return; disposed = true; foreach(var choice in settingChoices.Concat(persistentChoices))choice.IsDropDownOpen=false; settingChoices.Clear(); persistentChoices.Clear(); foreach (var field in settingEditors) field.Dispose(); settingEditors.Clear(); toast.Dispose(); }
}
