using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Docked left studio sidebar for Collage template designing and previewing, keeping the canvas completely unobstructed.</summary>
public sealed class DesktopCollageSidebar : Border
{
    private readonly StackPanel designHeader;
    private readonly StackPanel previewHeader;
    private readonly Button previewBatchPickButton;
    private readonly TextBlock previewSlotSummary;
    private readonly Border layersHost;
    private bool dragging;

    public Func<Type, Task>? AddRequested { get; set; }
    public Func<WMCollageTemplate.LayoutPreset, Task>? PresetRequested { get; set; }
    public Func<Task>? BatchPickRequested { get; set; }
    public Action<string>? ReportError { get; set; }

    public DesktopCollageSidebar()
    {
        Width = 252;
        Background = StudioTheme.PanelSurface;
        BorderBrush = StudioTheme.Border;
        BorderThickness = new Thickness(0, 0, 1, 0);
        ClipToBounds = true;
        TextElement.SetFontFamily(this, StudioTheme.UiFont);
        AutomationProperties.SetAutomationId(this, "collage-studio-sidebar");

        designHeader = BuildDesignHeader();
        previewHeader = BuildPreviewHeader(out previewSlotSummary, out previewBatchPickButton);
        previewHeader.IsVisible = false;

        var topContainer = new Grid { Children = { designHeader, previewHeader } };
        var divider = new Border { Height = 1, Background = StudioTheme.Border };
        Grid.SetRow(divider, 1);
        layersHost = new Border();
        Grid.SetRow(layersHost, 2);

        Child = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            Children = { topContainer, divider, layersHost }
        };
    }

    public void AttachLayers(DesignerLayerTree layers)
    {
        if (!ReferenceEquals(layersHost.Child, layers))
            layersHost.Child = layers;
    }

    public void DetachLayers(DesignerLayerTree layers)
    {
        if (ReferenceEquals(layersHost.Child, layers))
            layersHost.Child = null;
    }

    public void Present(WMTemplateEditorState? state, bool previewMode)
    {
        designHeader.IsVisible = !previewMode;
        previewHeader.IsVisible = previewMode;
        if (state is null) return;
        var frames = WMCollageTemplate.Frames(state.Draft);
        var filled = frames.Count(f => !string.IsNullOrEmpty(f.Path));
        previewSlotSummary.Text = frames.Count == 0
            ? "当前拼图暂无照片框"
            : $"已填充 {filled} / {frames.Count} 张照片 · 拖动下方列表可调整顺序";
        previewBatchPickButton.IsEnabled = frames.Any(f => !f.IsLocked && string.IsNullOrEmpty(f.Path));
    }

    private StackPanel BuildDesignHeader()
    {
        var root = new StackPanel { Spacing = 0 };

        // 1. Add Components section
        var componentsBlock = new StackPanel { Spacing = 8, Margin = new Thickness(12, 12, 12, 12) };
        componentsBlock.Children.Add(SectionLabel("添加组件", "点击添加或拖入画布"));
        componentsBlock.Children.Add(new HeroPhotoFrameButton(this));

        var decoGrid = new UniformGrid { Columns = 4, ColumnSpacing = 6, RowSpacing = 6 };
        foreach (var component in new[]
        {
            TemplateComponentDrag.Components.First(c => c.Type == typeof(WMText)),
            TemplateComponentDrag.Components.First(c => c.Type == typeof(WMLogo)),
            TemplateComponentDrag.Components.First(c => c.Type == typeof(WMLine)),
            TemplateComponentDrag.Components.First(c => c.Type == typeof(WMContainer))
        })
        {
            decoGrid.Children.Add(new CompactComponentTile(this, component));
        }
        componentsBlock.Children.Add(decoGrid);
        root.Children.Add(componentsBlock);

        root.Children.Add(new Border { Height = 1, Background = StudioTheme.Border });

        // 2. Quick Layout Presets section
        var presetsBlock = new StackPanel { Spacing = 8, Margin = new Thickness(12, 10, 12, 12) };
        presetsBlock.Children.Add(SectionLabel("快速版式", "一键排布照片框"));
        var presetGrid = new UniformGrid { Columns = 3, ColumnSpacing = 6, RowSpacing = 6 };
        foreach (var preset in WMCollageTemplate.Presets)
            presetGrid.Children.Add(CreatePresetButton(preset));
        presetsBlock.Children.Add(presetGrid);
        root.Children.Add(presetsBlock);

        return root;
    }

    private StackPanel BuildPreviewHeader(out TextBlock summary, out Button batchButton)
    {
        var title = new TextBlock
        {
            Text = "拼图照片",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary
        };
        summary = new TextBlock
        {
            Text = "点击槽位选择照片",
            FontSize = 11,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        };
        var icon = new PhosphorIcon("images") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, StudioTheme.Accent);
        batchButton = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = "批量选择照片", FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }
                }
            },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 34,
            MinHeight = 0,
            Padding = new Thickness(10, 0),
            Background = StudioTheme.AccentSoft,
            Foreground = StudioTheme.Accent,
            BorderBrush = StudioTheme.AccentBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusInteraction,
            Cursor = new Cursor(StandardCursorType.Hand),
            Classes = { "color-action" }
        };
        AutomationProperties.SetName(batchButton, "批量选择照片");
        batchButton.Click += async (_, _) =>
        {
            if (BatchPickRequested is { } pick)
            {
                try { await pick(); }
                catch (Exception ex) { ReportError?.Invoke(ex.Message); }
            }
        };

        return new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(12, 12, 12, 12),
            Children = { title, summary, batchButton }
        };
    }

    private Button CreatePresetButton(WMCollageTemplate.LayoutPreset preset)
    {
        var diagram = new Canvas { Width = 34, Height = 24, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var slot in preset.Slots)
        {
            var box = new Border
            {
                Width = Math.Max(4, slot.Width / 100.0 * diagram.Width),
                Height = Math.Max(4, slot.Height / 100.0 * diagram.Height),
                Background = StudioTheme.Brush("#DCE9FD"),
                BorderBrush = StudioTheme.Brush("#8AB0EC"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2)
            };
            Canvas.SetLeft(box, slot.Left / 100.0 * diagram.Width);
            Canvas.SetTop(box, slot.Top / 100.0 * diagram.Height);
            diagram.Children.Add(box);
        }

        var label = new TextBlock
        {
            Text = preset.Name,
            FontSize = 10,
            Foreground = StudioTheme.InkSecondary,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };

        var button = new Button
        {
            Content = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { diagram, label }
            },
            Height = 52,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(4, 5),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            Cursor = new Cursor(StandardCursorType.Hand),
            Classes = { "color-action" }
        };
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(BorderBrushProperty, StudioTheme.AccentBorder)
            }
        });
        AutomationProperties.SetAutomationId(button, "collage-preset-" + preset.Id);
        AutomationProperties.SetName(button, "应用版式 " + preset.Name);
        ToolTip.SetTip(button, $"应用「{preset.Name}」版式（保留已选照片）");
        button.Click += async (_, _) =>
        {
            if (PresetRequested is { } apply)
            {
                try { await apply(preset); }
                catch (Exception ex) { ReportError?.Invoke(ex.Message); }
            }
        };
        return button;
    }

    private static Grid SectionLabel(string title, string hint)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6 };
        row.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkSecondary,
            VerticalAlignment = VerticalAlignment.Center
        });
        var caption = new TextBlock
        {
            Text = hint,
            FontSize = 10,
            Foreground = StudioTheme.InkSubtle,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(caption, 1);
        row.Children.Add(caption);
        return row;
    }

    private async Task DragAsync(Type type, PointerPressedEventArgs e)
    {
        dragging = true;
        try { await DragDrop.DoDragDropAsync(e, TemplateComponentDrag.Create(type), DragDropEffects.Copy); }
        catch (Exception ex) { ReportError?.Invoke(ex.Message); }
        finally { dragging = false; }
    }

    private sealed class HeroPhotoFrameButton : DraggableComponentButton
    {
        public HeroPhotoFrameButton(DesktopCollageSidebar owner)
            : base(owner, TemplateComponentDrag.PhotoFrame)
        {
            var icon = new PhosphorIcon(TemplateComponentDrag.PhotoFrame.Icon)
            {
                Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            TextElement.SetForeground(icon, StudioTheme.Accent);
            var iconBadge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(6),
                Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.AccentBorder, BorderThickness = new Thickness(1),
                Child = icon
            };
            var copy = new StackPanel
            {
                Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "照片框", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Accent },
                    new TextBlock { Text = "添加可替换照片槽位", FontSize = 10, Foreground = StudioTheme.Brush("#5274B8") }
                }
            };
            var plus = new PhosphorIcon("plus") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(plus, StudioTheme.Accent);

            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 9 };
            layout.Children.Add(iconBadge);
            Grid.SetColumn(copy, 1); layout.Children.Add(copy);
            Grid.SetColumn(plus, 2); layout.Children.Add(plus);

            Content = layout;
            Height = 44;
            Padding = new Thickness(8, 0, 10, 0);
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Background = StudioTheme.AccentSoft;
            Foreground = StudioTheme.Accent;
            BorderBrush = StudioTheme.AccentBorder;
            BorderThickness = new Thickness(1);
            CornerRadius = StudioTheme.RadiusInteraction;
            Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
            {
                Setters = { new Setter(BackgroundProperty, StudioTheme.AccentSoftHover) }
            });
            AutomationProperties.SetAutomationId(this, "collage-component-photo-frame");
        }
    }

    private sealed class CompactComponentTile : DraggableComponentButton
    {
        public CompactComponentTile(DesktopCollageSidebar owner, TemplateComponentDrag.Component component)
            : base(owner, component)
        {
            var icon = new PhosphorIcon(component.Icon)
            {
                Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center
            };
            TextElement.SetForeground(icon, ComponentTint(component.Type));
            Content = new StackPanel
            {
                Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = component.Name, FontSize = 11, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkPrimary, TextAlignment = TextAlignment.Center }
                }
            };
            Height = 50;
            Padding = default;
            HorizontalContentAlignment = HorizontalAlignment.Center;
            Background = StudioTheme.CardSurface;
            Foreground = StudioTheme.InkPrimary;
            BorderBrush = StudioTheme.Border;
            BorderThickness = new Thickness(1);
            CornerRadius = StudioTheme.RadiusMd;
            Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                    new Setter(BorderBrushProperty, StudioTheme.AccentBorder)
                }
            });
            AutomationProperties.SetAutomationId(this, "collage-component-" + component.Key);
        }

        private static IBrush ComponentTint(Type type) => type switch
        {
            var t when t == typeof(WMContainer) => StudioTheme.ContainerTint,
            var t when t == typeof(WMText) => StudioTheme.TextTint,
            var t when t == typeof(WMLogo) => StudioTheme.LogoTint,
            _ => StudioTheme.LineTint
        };
    }

    private abstract class DraggableComponentButton : Button
    {
        private readonly DesktopCollageSidebar owner;
        private readonly Type type;
        private IPointer? pressedPointer;
        private PointerPressedEventArgs? pressedArgs;
        private Point pressPoint;
        private bool dragged;
        protected override Type StyleKeyOverride => typeof(Button);

        protected DraggableComponentButton(DesktopCollageSidebar owner, TemplateComponentDrag.Component component)
        {
            this.owner = owner;
            type = component.Type;
            MinWidth = 0;
            MinHeight = 0;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Center;
            Cursor = new Cursor(StandardCursorType.Hand);
            Classes.Add("color-action");
            AutomationProperties.SetName(this, "添加" + component.Name);
            ToolTip.SetTip(this, $"点击或拖动添加{component.Name}");
            Click += async (_, _) =>
            {
                if (!owner.dragging && owner.AddRequested is { } add) await add(type);
            };
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                pressedPointer = e.Pointer;
                pressedArgs = e;
                pressPoint = e.GetPosition(this);
                dragged = false;
            }
            base.OnPointerPressed(e);
        }

        protected override async void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!ReferenceEquals(pressedPointer, e.Pointer) || pressedArgs is not { } startArgs || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
                || ((Vector)(e.GetPosition(this) - pressPoint)).Length < 5) return;
            pressedPointer = null;
            pressedArgs = null;
            dragged = true;
            e.Handled = true;
            await owner.DragAsync(type, startArgs);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            pressedPointer = null;
            pressedArgs = null;
            base.OnPointerReleased(e);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            pressedPointer = null;
            pressedArgs = null;
            base.OnPointerCaptureLost(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key is Key.Enter or Key.Space) dragged = false;
            base.OnKeyDown(e);
        }

        protected override void OnClick()
        {
            if (!dragged) base.OnClick();
        }
    }
}
