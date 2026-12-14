using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateLibraryControls
{
    private static readonly IBrush ActiveSidebarCardBorder = Brush("#3B82F6");
    private static readonly IBrush IdleSidebarCardBorder = Brush("#2964748B");
    private static readonly BoxShadows ActiveSidebarCardShadow = new(new BoxShadow { Spread = 1, Color = global::Avalonia.Media.Color.Parse("#593B82F6") });
    private readonly Dictionary<(string Id, string Path), SidebarCard> sidebarCards = new();
    private (string Id, string Path)? selectedSidebarKey;
    private ScrollViewer? sidebarScroll;

    private void CreateSidebar()
    {
        UseLayoutRounding = false; ClipToBounds = true;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto") };
        var copy = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
        var kicker = SidebarText("TEMPLATES", 11, 16.5, "#7B8492", 760);
        var title = SidebarText("预设", 16, 19.2, "#182131", 760); copy.Children.Add(kicker); copy.Children.Add(title);
        var createIcon = Icon("plus", 16, "#253247");
        var create = SidebarButton("新建水印模板", createIcon, () => CreateRequested?.Invoke()); create.Width = create.Height = 28; create.Background = Brush("#EEF2F7"); create.CornerRadius = new(7); SidebarHover(create);
        ToolTip.SetTip(create, "新建水印模板");
        create.IsVisible = showSidebarActions;
        var heading = new Grid { ColumnDefinitions = new("*,Auto") }; heading.Children.Add(copy); Grid.SetColumn(create,1); heading.Children.Add(create);
        var header = new Border { Child = heading, Padding = showSidebarActions ? new Thickness(14,16,14,10) : new Thickness(14,12,14,8) }; root.Children.Add(header);
        var commands = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Height = 32 };
        commands.Children.Add(SidebarAction("我的模板", "grid-four", () => OpenLibraryRequested?.Invoke())); var market = SidebarAction("模板市场", "shopping-bag", () => OpenMarketRequested?.Invoke()); Grid.SetColumn(market,1); commands.Children.Add(market);
        var actions = new Border { Child = commands, Padding = new Thickness(12,0,12,10), IsVisible = showSidebarActions }; Grid.SetRow(actions,1); root.Children.Add(actions);
        search.Classes.Add("template-library-search"); search.Classes.Add("template-sidebar-search-input");
        search.FocusAdorner = null; search.MinWidth = search.MinHeight = 0; search.Height = 18; search.FontSize = 12; search.Padding = new(0); search.BorderThickness = new(0); search.Background = Brushes.Transparent; search.Foreground = Brush("#1F2937"); search.VerticalContentAlignment = VerticalAlignment.Center; search.VerticalAlignment = VerticalAlignment.Center;
        // Preserve the original search glyph's advance while using the required Phosphor icon.
        var searchIcon = Icon("magnifying-glass", 9.2265625, "#7B8492");
        var searchGlyph = new Grid { Width = 9.2265625, Height = 24 }; searchGlyph.Children.Add(searchIcon);
        var searchBody = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 }; searchBody.Children.Add(searchGlyph); Grid.SetColumn(search,1); searchBody.Children.Add(search);
        var field = new Border { Child = searchBody, CornerRadius = new(8), Height = 34, Padding = new Thickness(10,0), Margin = new Thickness(12,0,12,10), Classes = { "template-sidebar-search-shell" } };
        field.PointerPressed += (_, _) => search.Focus();
        Grid.SetRow(field,2); root.Children.Add(field);
        var section = new Grid { ColumnDefinitions = new("*,Auto"), Height = 18 };
        var sectionTitle = SidebarText("海报模板",12,18,"#3B4658",760); sectionTitle.HorizontalAlignment = HorizontalAlignment.Left; section.Children.Add(sectionTitle);
        count.UseLayoutRounding = false; count.FontSize = 11; count.LineHeight = 16.5; count.FontWeight = (FontWeight)760; count.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(count,1); section.Children.Add(count);
        cards.ColumnDefinitions = new("*,*");
        var asset = new Grid { RowDefinitions = new("18,8,Auto"), Margin = new Thickness(12,0,12,34), VerticalAlignment = VerticalAlignment.Top }; asset.Children.Add(section); Grid.SetRow(cards,2); asset.Children.Add(cards);
        sidebarScroll = new ScrollViewer { Content = asset, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, AllowAutoHide = false };
        sidebarScroll.Styles.Add(new Style(s=>s.OfType<ScrollBar>()) { Setters = { new Setter(WidthProperty,10d), new Setter(MinWidthProperty,0d), new Setter(MaxWidthProperty,10d) } }); Grid.SetRow(sidebarScroll,3); root.Children.Add(sidebarScroll);
        undo.Margin = new Thickness(12,0,12,10); undo.Height = 28; Grid.SetRow(undo,4); root.Children.Add(undo);
        Content = new Border { Child = root, Background = StudioTheme.CardSurface, BorderThickness = default };
        SidebarId(this,"template-sidebar"); SidebarId(header,"template-sidebar-header"); SidebarId(kicker,"template-sidebar-kicker"); SidebarId(title,"template-sidebar-title"); SidebarId(create,"template-sidebar-create"); SidebarId(createIcon,"template-sidebar-create-icon"); SidebarId(actions,"template-sidebar-actions"); SidebarId(field,"template-sidebar-search"); SidebarId(searchGlyph,"template-sidebar-search-glyph"); SidebarId(search,"template-sidebar-input"); SidebarId(sidebarScroll,"template-sidebar-scroll"); SidebarId(asset,"template-sidebar-asset"); SidebarId(section,"template-sidebar-section"); SidebarId(sectionTitle,"template-sidebar-section-title"); SidebarId(count,"template-sidebar-count"); SidebarId(cards,"template-sidebar-grid");
        search.TextChanged += (_,_) => RefreshSidebar(); cards.SizeChanged += (_,_) => ResizeSidebar();
    }

    private void RefreshSidebar()
    {
        filteredTemplates = templates.Where(item => string.IsNullOrWhiteSpace(search.Text) || (item.Canvas.Name ?? "").Contains(search.Text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Canvas.Name).ToArray();
        count.Text = filteredTemplates.Length.ToString();
        ResizeSidebar();
    }

    private void RealizeSidebarCards(int first, int end)
    {
        var visible = filteredTemplates[first..end].Select(item => (item.ID, item.Path)).ToHashSet();
        foreach (var key in sidebarCards.Keys.Where(key => !visible.Contains(key)).ToArray())
        {
            var card = sidebarCards[key];
            card.Thumbnail.Clear();
            cards.Children.Remove(card.Root);
            sidebarCards.Remove(key);
        }
        var imageWidth = SidebarImageWidth();
        for (var i = first; i < end; i++)
        {
            var item = filteredTemplates[i];
            var key = (item.ID, item.Path);
            if (!sidebarCards.TryGetValue(key, out var row))
            {
                row = CreateSidebarCard(item);
                sidebarCards.Add(key, row);
                cards.Children.Insert(i - first, row.Root);
            }
            if (!ReferenceEquals(row.Item.Canvas, item.Canvas) || string.IsNullOrEmpty(row.Name.Text))
            {
                row.Name.Text = item.Canvas.Name;
                var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
                row.Capability.Text = (item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布")
                    + (slots == 0 ? " · 无照片槽" : $" · {slots} 个照片槽");
                AutomationProperties.SetName(row.Apply, "应用模板 " + item.Canvas.Name);
                AutomationProperties.SetName(row.Edit, "编辑模板 " + item.Canvas.Name);
            }
            row.Item = item;
            PresentThumbnail(row.Thumbnail, item);
            row.SetSelected(key == selectedSidebarKey);
            PositionCard(row.Root, i, first, columns: 2);
            row.Preview.Height = imageWidth / 1.45;
            if (row.Preview.Clip is not RectangleGeometry clip || clip.Rect.Width != imageWidth)
                row.Preview.Clip = new RectangleGeometry(new Rect(0, 0, imageWidth, imageWidth / 1.45), 6, 6);
        }
    }

    public void UpdateSidebarSelection(string? selected, string? configPath = null)
    {
        if (!sidebar) return;
        var next = SidebarKeyForSelection(selected, configPath);
        if (selectedSidebarKey == next) return;
        if (selectedSidebarKey is { } previous && sidebarCards.TryGetValue(previous, out var previousCard))
            previousCard.SetSelected(false);
        selectedSidebarKey = next;
        if (next is { } key && sidebarCards.TryGetValue(key, out var selectedCard))
            selectedCard.SetSelected(true);
    }

    private (string Id, string Path)? SidebarKeyForSelection(string? selected, string? configPath)
    {
        if (selected is null) return null;
        if (configPath is not null) return (selected, configPath);
        return templates.Where(item => item.ID == selected).Take(2).ToArray() is [{ } match]
            ? (match.ID, match.Path) : null;
    }

    private SidebarCard CreateSidebarCard(WMTemplateList item)
    {
        var photo = new Image { Stretch = Stretch.UniformToFill, IsVisible = false };
        var placeholder = Icon("image", 16, "#7B8492");
        var preview = new Border
        {
            Background = Brush("#EEF1F5"), CornerRadius = new(6), ClipToBounds = true,
            Child = placeholder
        };
        var name = SidebarText("",12,24,"#263247",640); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var capability = SidebarText("",10,14,"#6F7B8D"); capability.TextTrimming = TextTrimming.CharacterEllipsis;
        var body = new Grid { RowDefinitions = new("Auto,24,14"), RowSpacing = 6 }; body.Children.Add(preview); Grid.SetRow(name,1); body.Children.Add(name); Grid.SetRow(capability,2); body.Children.Add(capability);
        SidebarCard? row = null;
        bool Current() => row is not null && row.Root.IsEffectivelyVisible && row.Root.IsEffectivelyEnabled
            && sidebarCards.TryGetValue((item.ID, item.Path), out var current) && ReferenceEquals(row, current);
        var apply = SidebarButton("应用模板",body,()=> { if(Current()) ApplyRequested?.Invoke(row!.Item); }); apply.HorizontalContentAlignment = HorizontalAlignment.Stretch; apply.Background = Brushes.Transparent; apply.CornerRadius = new(6);
        apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        apply.VerticalAlignment = VerticalAlignment.Stretch;
        apply.Classes.Remove("color-action");
        apply.Classes.Add("template-sidebar-apply-command");
        var editIcon = Icon("pencil",12,"#155FCF");
        var editText = SidebarText("编辑模板",11,11,"#155FCF",760); editText.VerticalAlignment = VerticalAlignment.Center; editText.ClipToBounds = false; editText.CenterTightLineBox = true;
        var editCopy = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center }; editCopy.Children.Add(editIcon); editCopy.Children.Add(editText);
        var edit = SidebarButton("编辑模板",editCopy,()=> { if(Current()) EditRequested?.Invoke(row!.Item); }); edit.Height = 24; edit.MinWidth = 66; edit.Padding = new Thickness(7,0); edit.BorderThickness = new(1); edit.BorderBrush = StudioTheme.AccentBorder; edit.Background = Brush("#F2FFFFFF"); edit.CornerRadius = new(6); edit.HorizontalAlignment = HorizontalAlignment.Right; edit.VerticalAlignment = VerticalAlignment.Top; edit.Margin = new Thickness(0,5,5,0); edit.Opacity = 0;
        ToolTip.SetTip(edit, "在主界面直接编辑模板源文件");
        var layout = new Grid(); layout.Children.Add(apply); layout.Children.Add(edit);
        var card = new Border { Child = layout, Padding = new(7), BorderThickness = new(1), CornerRadius = new(8), Background = Brushes.White };
        card.PointerEntered += (_,_)=> { card.Background = Brush("#F8FAFC"); edit.Opacity = 1; edit.Background = StudioTheme.Accent; edit.BorderBrush = StudioTheme.Accent; editText.Foreground = Brushes.White; global::Avalonia.Controls.Documents.TextElement.SetForeground(editIcon,Brushes.White); };
        card.PointerExited += (_,_)=> { card.Background = Brushes.White; edit.Opacity = edit.IsFocused ? 1 : 0; edit.Background = Brush("#F2FFFFFF"); edit.BorderBrush = StudioTheme.AccentBorder; editText.Foreground = Brush("#155FCF"); global::Avalonia.Controls.Documents.TextElement.SetForeground(editIcon,Brush("#155FCF")); };
        edit.GotFocus += (_, _) => edit.Opacity = 1;
        edit.LostFocus += (_, _) => { if (!card.IsPointerOver) edit.Opacity = 0; };
        SidebarId(card,"template-sidebar-card"); SidebarId(apply,"template-sidebar-apply"); SidebarId(preview,"template-sidebar-preview"); SidebarId(name,"template-sidebar-name"); SidebarId(capability,"template-sidebar-capability"); SidebarId(edit,"template-sidebar-edit"); SidebarId(editIcon,"template-sidebar-edit-icon"); SidebarId(editText,"template-sidebar-edit-text");
        row = new SidebarCard(item,card,apply,edit,preview,new CardThumbnail(photo, placeholder, preview),name,capability); return row;
    }

    private double SidebarImageWidth()
    {
        var width = cards.Bounds.Width > 0 ? cards.Bounds.Width : Math.Max(0, Bounds.Width - 24);
        return Math.Max(0, (width - cards.ColumnSpacing) / 2 - 16);
    }

    private void ResizeSidebar() => UpdateCardRows(2, SidebarImageWidth() / 1.45 + 66);
    private Button SidebarAction(string text, string iconName, Action action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Icon(iconName, 14, "#475569"));
        var copy = SidebarText(text,12,18,"#334155",600); copy.TextAlignment = TextAlignment.Center; copy.ClipToBounds = false;
        row.Children.Add(copy);
        var button = SidebarButton(text,row,action); button.Height = 32; button.Padding = new Thickness(8,0); button.CornerRadius = new(7); button.Background = StudioTheme.ChromeSurface; button.BorderBrush = StudioTheme.Border; button.BorderThickness = new Thickness(1); button.ClipToBounds = true; SidebarHover(button); SidebarId(button,"template-sidebar-action"); return button;
    }
    private Button SidebarButton(string name, Control content, Action action)
    {
        var button = new Button { Content = content, MinWidth = 0, MinHeight = 0, Padding = new(0), BorderThickness = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" } };
        AutomationProperties.SetName(button,name); button.Click += (_,_)=> { if (button.IsEffectivelyVisible && button.IsEffectivelyEnabled) action(); }; return button;
    }
    private static void SidebarHover(Button button)
    {
        var background = button.Background; button.ClearValue(BackgroundProperty);
        button.Styles.Add(new Style(s=>s.OfType<Button>()) { Setters = { new Setter(BackgroundProperty,background) } });
        button.Styles.Add(new Style(s=>s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty,Brush("#F0F5FF")) } });
    }
    private static NativeCssTextBlock SidebarText(string text,double size,double line,string color,int weight=400) => new() { Text=text,FontSize=size,LineHeight=line,Foreground=Brush(color),FontWeight=(FontWeight)weight };
    private static void SidebarId(Control control,string id) => AutomationProperties.SetAutomationId(control,id);
    private sealed class SidebarCard(WMTemplateList item,Border root,Button apply,Button edit,Border preview,CardThumbnail thumbnail,TextBlock name,TextBlock capability)
    {
        public WMTemplateList Item = item;
        public Border Root = root; public Button Apply = apply, Edit = edit; public Border Preview = preview; public CardThumbnail Thumbnail = thumbnail; public TextBlock Name = name, Capability = capability;

        public void SetSelected(bool selected)
        {
            Root.BorderBrush = selected ? ActiveSidebarCardBorder : IdleSidebarCardBorder;
            Root.BoxShadow = selected ? ActiveSidebarCardShadow : default;
        }
    }
}
