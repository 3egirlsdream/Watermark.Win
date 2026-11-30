using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class NativeLayerTreeTests
{
    [AvaloniaFact]
    public async Task DesktopLayerControls_MatchTheWebViewHeaderRowsAndRenameBox()
    {
        using var fixture = ReadLayerFixture();
        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            DrainLayout(window);
            var header = tree.Children.OfType<Border>().Single();
            var expected = fixture.RootElement.GetProperty("header");
            MatchBox(expected.GetProperty("header"), header, tree);
            var titles = header.GetVisualDescendants().OfType<TextBlock>().ToArray();
            MatchBox(expected.GetProperty("title"), titles.Single(text => text.Text == "图层"), tree);
            MatchBox(expected.GetProperty("count"), titles.Single(text => text.Text == "4"), tree);
            var add = ByName(window, "添加图层");
            MatchBox(expected.GetProperty("add"), add, tree);
            MatchBox(expected.GetProperty("addIcon"), add.GetVisualDescendants().OfType<PhosphorIcon>().Single(), tree);

            var editor = surface.Editor!;
            var metrics = renderer.Metrics;
            var history = editor.HistoryCount;
            foreach (var row in fixture.RootElement.GetProperty("rows").EnumerateArray())
            {
                var id = row.GetProperty("id").GetString()!;
                var view = Row(tree, id);
                var grid = Assert.IsType<Grid>(view.Child);
                MatchBox(row.GetProperty("row"), view, tree);
                MatchBox(row.GetProperty("name"), grid.Children.OfType<TextBlock>().Single(), tree);
                MatchBox(row.GetProperty("type"), grid.Children.OfType<PhosphorIcon>().Single(), tree);
                if (row.GetProperty("toggle").ValueKind != JsonValueKind.Null)
                {
                    var toggle = Button(tree, "collapse-" + id);
                    MatchBox(row.GetProperty("toggle"), toggle, tree);
                    MatchBox(row.GetProperty("toggleIcon"), toggle.GetVisualDescendants().OfType<PhosphorIcon>().Single(), tree);
                }
                var commands = new[] { "copy", "delete", "visible", "lock" };
                foreach (var (action, index) in row.GetProperty("actions").EnumerateArray().Select((value, index) => (value, index)))
                {
                    var button = Button(tree, commands[index] + "-" + id);
                    MatchBox(action.GetProperty("button"), button, tree);
                    MatchBox(action.GetProperty("icon"), button.GetVisualDescendants().OfType<PhosphorIcon>().Single(), tree);
                }
            }
            tree.BeginRename("TARGET");
            DrainLayout(window);
            var input = Row(tree, "TARGET").GetVisualDescendants().OfType<TextBox>().Single();
            Assert.True(input.IsFocused);
            MatchBox(fixture.RootElement.GetProperty("rename"), input, tree);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(input.Text!.Length, input.CaretIndex);
                Assert.Equal(input.CaretIndex, input.SelectionStart);
                Assert.Equal(input.CaretIndex, input.SelectionEnd);
            }
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerNamesRenderAndEditOnOneLineWithoutLosingLegacyWhitespace()
    {
        if (!OperatingSystem.IsWindows()) return;

        const string sourceName = "AB \t\r\n CD";
        const string childName = "  子图 \t\t 层名\n跨行  ";
        const string targetName = "原图\u00A0\u00A0底座";
        var document = BrowserLayerDocument();
        WMControlTree.Find(document, "SOURCE")!.Name = sourceName;
        WMControlTree.Find(document, "CHILD")!.Name = childName;
        WMControlTree.Find(document, "TARGET")!.Name = targetName;
        WMControlTree.Find(document, "LAST")!.Name = "Canon R5 ＋ 御花园 Nikon Z8 🙂 长名称";
        var window = CreateLegacyWindow(Global.ReadConfig(Global.CanvasSerialize(document)));
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics;
            DrainLayout(window);

            var caption = Caption("SOURCE");
            Assert.Equal("AB CD", caption.Text);
            Assert.Equal(sourceName, ToolTip.GetTip(caption));
            Assert.Equal(childName, ToolTip.GetTip(Caption("CHILD")));
            Assert.Equal("子图 层名 跨行", Caption("CHILD").Text);
            Assert.Equal(targetName, Caption("TARGET").Text);
            Assert.True(Assert.Single(Caption("LAST").TextLayout.TextLines).HasCollapsed);

            var input = BeginKeyboardRename("SOURCE");
            Assert.Equal("AB \t CD", input.Text);
            Assert.Equal(caption.FontFamily, input.FontFamily);
            Assert.Equal("AB \t CD".Length, input.CaretIndex);
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            Assert.Equal(0, input.CaretIndex);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));

            BeginKeyboardRename("SOURCE");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);

            var updatedName = BeginKeyboardRename("LAST");
            var previousName = updatedName.Text;
            updatedName.SelectAll();
            window.KeyTextInput("原图\r\n底座\n校准 ");
            Assert.Equal("原图 底座 校准 ", updatedName.Text);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal(previousName, updatedName.Text);
            updatedName.SelectAll();
            await window.Clipboard!.SetTextAsync("  优先 \r\n焦点 ＋ Canon  ");
            window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
            await Until(() => updatedName.Text == "  优先  焦点 ＋ Canon  ");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("优先 焦点 ＋ Canon", Caption("LAST").Text);
            var restored = Global.ReadConfig(Global.CanvasSerialize(editor.Draft));
            Assert.Equal("优先  焦点 ＋ Canon", WMControlTree.Find(restored, "LAST")?.Name);
            Assert.Equal(sourceName, WMControlTree.Find(restored, "SOURCE")?.Name);
            Assert.Equal("TARGET", WMControlTree.FindParent(restored, "CHILD")?.ID);
            Assert.Equal(history + 1, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);

            TextBlock Caption(string id) => Row(tree, id).GetVisualDescendants().OfType<TextBlock>().Single();

            TextBox BeginKeyboardRename(string id)
            {
                var row = Row(tree, id);
                Assert.True(row.Focus(NavigationMethod.Tab));
                window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
                DrainLayout(window);
                var field = Row(tree, id).GetVisualDescendants().OfType<TextBox>().Single();
                Assert.True(field.IsFocused);
                return field;
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerRenameRightClickOpensLayerCommandsWithoutCommittingTheDraft()
    {
        if (!OperatingSystem.IsWindows()) return;

        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var initialCount = editor.Draft.Children.Count;
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics;
            tree.BeginRename("LAST");
            DrainLayout(window);
            var input = Row(tree, "LAST").GetVisualDescendants().OfType<TextBox>().Single();
            input.Text = "待提交的图层名称";
            input.SelectionStart = 1;
            input.SelectionEnd = 3;

            var menu = OpenMenu();
            Assert.Equal(new[] { "重命名", "复制", "删除" }, menu.Items.OfType<MenuItem>().Select(item => item.Header));
            Assert.Same(input, Row(tree, "LAST").GetVisualDescendants().OfType<TextBox>().Single());
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);

            menu.Close();
            DrainLayout(window);
            Assert.True(input.IsFocused);
            Assert.Equal("待提交的图层名称", input.Text);
            Assert.Equal(1, input.SelectionStart);
            Assert.Equal(3, input.SelectionEnd);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));

            menu = OpenMenu();
            var copy = menu.Items.OfType<MenuItem>().Single(item => (string?)item.Header == "复制");
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal("待提交的图层名称", WMControlTree.Find(editor.Draft, "LAST")?.Name);
            Assert.Equal(initialCount + 1, editor.Draft.Children.Count);
            Assert.Equal(history + 2, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.Equal(initialCount, editor.Draft.Children.Count);
            Assert.Equal("待提交的图层名称", WMControlTree.Find(editor.Draft, "LAST")?.Name);
            Assert.True(editor.Undo());
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));

            ContextMenu OpenMenu()
            {
                var position = input.TranslatePoint(new Point(25, 12), window)!.Value;
                window.MouseDown(position, MouseButton.Right);
                window.MouseUp(position, MouseButton.Right);
                DrainLayout(window);
                var popup = Assert.IsType<ContextMenu>(Row(tree, "LAST").ContextMenu);
                Assert.True(popup.IsOpen);
                return popup;
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerRenameRevealsTheCaretInsteadOfTheNextGlyph()
    {
        if (!OperatingSystem.IsWindows()) return;

        var document = BrowserLayerDocument();
        WMControlTree.Find(document, "LAST")!.Name = "海报边框名称版本留白与阴影";
        var window = CreateLegacyWindow(document);
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            tree.BeginRename("LAST");
            DrainLayout(window);
            var input = Row(tree, "LAST").GetVisualDescendants().OfType<TextBox>().Single();
            var scroll = input.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var presenter = input.GetVisualDescendants().OfType<TextPresenter>().Single();
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            DrainLayout(window);
            Assert.Equal(0, scroll.Offset.X);

            for (var index = 1; index <= 10; index++)
            {
                window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
                DrainLayout(window);
                Assert.Equal(index, input.CaretIndex);
                var insertion = presenter.TextLayout.HitTestTextPosition(index).X;
                var lowerBound = Math.Max(0, insertion - scroll.Viewport.Width);
                Assert.InRange(scroll.Offset.X, lowerBound - .01, lowerBound + 1.99);
            }

            window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
            DrainLayout(window);
            Assert.Equal(input.Text!.Length, input.CaretIndex);
            Assert.Equal(presenter.TextLayout.WidthIncludingTrailingWhitespace - scroll.Viewport.Width, scroll.Offset.X, 6);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData("0\t123456789", 13.921875, 73.71875)]
    [InlineData("012\t34567\t89", 27.84375, 84.0859375)]
    [InlineData("宽度\t包含\t两处制表符", 27.84375, 115.6875)]
    public async Task WindowsLayerRenameUsesTheOriginalTabStopsWithoutChangingTheName(string name, double firstTabStop, double width)
    {
        if (!OperatingSystem.IsWindows()) return;

        var document = BrowserLayerDocument();
        WMControlTree.Find(document, "LAST")!.Name = name;
        var window = CreateLegacyWindow(document);
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            tree.BeginRename("LAST");
            DrainLayout(window);
            var input = Row(tree, "LAST").GetVisualDescendants().OfType<TextBox>().Single();
            var presenter = input.GetVisualDescendants().OfType<TextPresenter>().Single();
            Assert.Equal(name.Length, input.CaretIndex);
            Assert.Equal(name, input.Text);
            Assert.InRange(Math.Abs(presenter.TextLayout.WidthIncludingTrailingWhitespace - width), 0, .02);

            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            var tabIndex = name.IndexOf('\t');
            for (var index = 1; index <= tabIndex + 1; index++)
            {
                window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
                Assert.Equal(index, input.CaretIndex);
            }
            Assert.InRange(Math.Abs(presenter.TextLayout.HitTestTextPosition(input.CaretIndex).X - firstTabStop), 0, .02);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
            Assert.Equal("\t", input.SelectedText);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerRenameRevealsATextCaretScrolledOutOfTheLayerList()
    {
        if (!OperatingSystem.IsWindows()) return;

        var document = BrowserLayerDocument();
        for (var index = 0; index < 34; index++)
            document.Children.Add(new WMLine { ID = $"LINE-{index}", Name = $"分割线 {index}", Style = new() { Position = WMPosition.Absolute } });
        var window = new MainWindow(document) { Height = 640 };
        NativeDesignerTestAccess.SetLegacyLayout(window, document);
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics;
            var scroll = tree.Children.OfType<ScrollViewer>().Single();

            var input = Begin("SOURCE");
            var top = input.TranslatePoint(default, scroll)!.Value.Y + scroll.Offset.Y;
            ScrollTo(top + 110);
            Assert.True(input.TranslatePoint(default, scroll)!.Value.Y < -input.Bounds.Height);
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            DrainLayout(window);
            Assert.Equal(-4, input.TranslatePoint(default, scroll)!.Value.Y, 6);
            Assert.Equal(0, input.CaretIndex);

            ScrollTo(top + 10);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            DrainLayout(window);
            Assert.Equal(-4, input.TranslatePoint(default, scroll)!.Value.Y, 6);
            Assert.Equal(1, input.CaretIndex);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            DrainLayout(window);

            input = Begin("LINE-30");
            var bottom = input.TranslatePoint(new Point(0, input.Bounds.Height), scroll)!.Value.Y + scroll.Offset.Y;
            ScrollTo(bottom - scroll.Viewport.Height - 100);
            Assert.True(input.TranslatePoint(default, scroll)!.Value.Y > scroll.Viewport.Height);
            window.KeyTextInput("字");
            DrainLayout(window);
            Assert.Equal(4, input.TranslatePoint(new Point(0, input.Bounds.Height), scroll)!.Value.Y - scroll.Viewport.Height, 6);
            Assert.Equal("分割线 30字", input.Text);
            Assert.True(input.IsFocused);

            ScrollTo(0);
            var grip = Row(tree, "SOURCE").GetVisualDescendants().OfType<Border>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "drag-SOURCE");
            var pointer = grip.TranslatePoint(new Point(8, 5), window)!.Value;
            window.MouseDown(pointer, MouseButton.Left);
            Assert.NotNull(tree.Cursor);
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            DrainLayout(window);
            Assert.Equal(0, scroll.Offset.Y);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.MouseUp(pointer, MouseButton.Left);
            Assert.True(input.IsFocused);
            window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
            DrainLayout(window);
            Assert.Equal(4, input.TranslatePoint(new Point(0, input.Bounds.Height), scroll)!.Value.Y - scroll.Viewport.Height, 6);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);

            TextBox Begin(string id)
            {
                tree.BeginRename(id);
                DrainLayout(window);
                var field = Row(tree, id).GetVisualDescendants().OfType<TextBox>().Single();
                Assert.True(field.IsFocused);
                return field;
            }

            void ScrollTo(double offset)
            {
                scroll.Offset = new Vector(0, offset);
                DrainLayout(window);
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerGripUsesTheCenteredHitAreaAndRestoresTheCursorOnCancellation()
    {
        if (!OperatingSystem.IsWindows()) return;

        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            DrainLayout(window);
            var row = Row(tree, "SOURCE");
            var grip = Assert.Single(row.GetVisualDescendants().OfType<Border>(), control =>
                AutomationProperties.GetAutomationId(control) == "drag-SOURCE");
            Assert.Equal(new Size(16, 10), grip.Bounds.Size);
            Assert.Equal(11, grip.TranslatePoint(default, row)!.Value.Y);
            Assert.Equal("拖动图层", ToolTip.GetTip(grip));
            var center = grip.TranslatePoint(new Point(8, 5), window)!.Value;

            var outside = center + new Vector(0, -7);
            window.MouseMove(outside);
            window.MouseDown(outside, MouseButton.Left);
            Assert.Null(tree.Cursor);
            window.MouseUp(outside, MouseButton.Left);
            Assert.Equal("SOURCE", editor.SelectedControlId);
            var original = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            var history = editor.HistoryCount;

            window.MouseMove(center);
            var openHand = Assert.IsType<Cursor>(grip.Cursor);
            window.MouseDown(center, MouseButton.Left);
            var closedHand = Assert.IsType<Cursor>(tree.Cursor);
            Assert.NotSame(openHand, closedHand);
            Assert.Same(closedHand, grip.Cursor);
            var target = Row(tree, "TARGET").TranslatePoint(new Point(120, 16), window)!.Value;
            window.MouseMove(target, RawInputModifiers.LeftMouseButton);
            Assert.Same(closedHand, tree.Cursor);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Null(tree.Cursor);
            Assert.Same(openHand, grip.Cursor);
            window.MouseUp(target, MouseButton.Left);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerDragKeepsTheFocusedRowThroughCancellationAndReparenting()
    {
        if (!OperatingSystem.IsWindows()) return;

        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics;
            var target = Row(tree, "TARGET");
            Assert.True(target.Focus(NavigationMethod.Tab));
            var blank = tree.TranslatePoint(new Point(125, 345), window)!.Value;
            StartDrag(tree, window, "SOURCE", blank);
            Assert.True(target.IsFocused);
            window.MouseUp(blank, MouseButton.Left);
            Assert.True(target.IsFocused);
            Assert.Contains(":focus-visible", target.Classes);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);

            var center = target.TranslatePoint(new Rect(target.Bounds.Size).Center, window)!.Value;
            var save = ByName(window, "保存");
            Assert.True(save.Focus(NavigationMethod.Tab));
            StartDrag(tree, window, "SOURCE", center);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.MouseUp(center, MouseButton.Left);
            Assert.True(save.IsFocused);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);

            Assert.True(target.Focus(NavigationMethod.Tab));
            StartDrag(tree, window, "SOURCE", center);
            window.MouseUp(center, MouseButton.Left);
            Assert.Equal("SOURCE", editor.SelectedControlId);
            Assert.Equal("TARGET", WMControlTree.FindParent(editor.Draft, "SOURCE")?.ID);
            Assert.Equal(history + 1, editor.HistoryCount);
            target = Row(tree, "TARGET");
            Assert.True(target.IsFocused);
            Assert.Contains(":focus-visible", target.Classes);

            window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            DrainLayout(window);
            var input = Row(tree, "TARGET").GetVisualDescendants().OfType<TextBox>().Single();
            Assert.True(input.IsFocused);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerDragEscapeKeepsTheInlineRenameDraftAndFocus()
    {
        if (!OperatingSystem.IsWindows()) return;

        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            Click(Button(tree, "collapse-TARGET"));
            DrainLayout(window);
            Assert.DoesNotContain(tree.GetVisualDescendants(), control => AutomationProperties.GetAutomationId(control) == "layer-row-CHILD");
            tree.BeginRename("TARGET");
            DrainLayout(window);
            var input = Row(tree, "TARGET").GetVisualDescendants().OfType<TextBox>().Single();
            input.Text = "保留名称草稿";
            input.SelectionStart = 1;
            input.SelectionEnd = 4;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics;
            var target = Row(tree, "TARGET");
            var center = target.TranslatePoint(new Rect(target.Bounds.Size).Center, window)!.Value;

            StartDrag(tree, window, "SOURCE", center);
            Assert.NotNull(tree.Cursor);
            Assert.True(input.IsFocused);
            await Until(() => tree.GetVisualDescendants().Any(control => AutomationProperties.GetAutomationId(control) == "layer-row-CHILD"));
            input = Row(tree, "TARGET").GetVisualDescendants().OfType<TextBox>().Single();
            Assert.True(input.IsFocused);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Null(tree.Cursor);
            window.MouseUp(center, MouseButton.Left);
            Assert.True(input.IsFocused);
            Assert.Equal("保留名称草稿", input.Text);
            Assert.Equal(1, input.SelectionStart);
            Assert.Equal(4, input.SelectionEnd);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Empty(Row(tree, "TARGET").GetVisualDescendants().OfType<TextBox>());
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task DesktopLayerMenus_MatchTheWebViewAndRunExistingCommands()
    {
        using var fixture = ReadLayerFixture();
        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            DrainLayout(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics;
            var add = ByName(window, "添加图层");
            Click(add);
            DrainLayout(window);
            var menu = Assert.IsType<ContextMenu>(add.ContextMenu);
            Assert.True(menu.IsOpen);
            var expected = fixture.RootElement.GetProperty("addMenu");
            var panel = MenuPanel(menu, "desktop-layer-add-menu");
            MatchBox(expected.GetProperty("panel"), panel, tree, 1);
            var items = menu.Items.Cast<MenuItem>().ToArray();
            Assert.Equal(new[] { "卡片", "文字", "图标", "分割线" }, items.Select(item => item.Header));
            foreach (var (row, index) in expected.GetProperty("rows").EnumerateArray().Select((value, index) => (value, index)))
            {
                var item = items[index];
                MatchBox(row.GetProperty("row"), item, tree, 1);
                MatchBox(row.GetProperty("icon"), item.GetVisualDescendants().OfType<PhosphorIcon>().Single(), tree, 1);
                MatchBox(row.GetProperty("text"), item.GetVisualDescendants().OfType<TextBlock>().Single(), tree, 1);
            }
            menu.Close();
            var contextPoint = Row(tree, "TARGET").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(contextPoint, MouseButton.Right);
            window.MouseUp(contextPoint, MouseButton.Right);
            DrainLayout(window);
            menu = Assert.IsType<ContextMenu>(Row(tree, "TARGET").ContextMenu);
            Assert.True(menu.IsOpen);
            expected = fixture.RootElement.GetProperty("contextMenu");
            MatchBox(expected.GetProperty("panel"), MenuPanel(menu, "desktop-layer-context-menu"), tree, 1);
            items = menu.Items.Cast<MenuItem>().ToArray();
            Assert.Equal(new[] { "重命名", "复制", "添加文字到此容器", "添加图片到此容器", "添加线条到此容器", "删除" }, items.Select(item => item.Header));
            foreach (var (row, index) in expected.GetProperty("rows").EnumerateArray().Select((value, index) => (value, index)))
            {
                MatchBox(row, items[index], tree, 1);
                Assert.Empty(items[index].GetVisualDescendants().OfType<PhosphorIcon>());
            }
            menu.Close();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);

            NativeLayerTestActions.AddLine(window);
            Assert.Equal(history + 1, editor.HistoryCount);
            Assert.IsType<WMLine>(editor.Draft.Children.Last());
            editor.Undo();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopLayerRows_MatchTheWebViewEmptyAndOverflowWidths(bool overflow)
    {
        using var fixture = ReadLayerFixture();
        var document = BrowserLayerDocument();
        if (overflow)
            for (var index = 0; index < 30; index++)
                document.Children.Add(new WMLine { ID = "EXTRA-" + index, Style = new() { Position = WMPosition.Absolute } });
        else document.Children.Clear();
        var window = new MainWindow(document) { Height = 670 };
        NativeDesignerTestAccess.SetLegacyLayout(window, document);
        window.Show();
        try
        {
            var (tree, _, _) = await Ready(window);
            DrainLayout(window);
            if (overflow)
            {
                var expected = fixture.RootElement.GetProperty("long");
                Assert.Equal(expected.GetProperty("width").GetDouble(), tree.Children.OfType<ScrollViewer>().Single().Viewport.Width);
                MatchBox(expected.GetProperty("firstRow"), Row(tree, "TARGET"), tree);
            }
            else
            {
                var expected = fixture.RootElement.GetProperty("empty");
                var label = tree.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "暂无图层");
                var panel = label.GetVisualAncestors().OfType<Border>().First();
                MatchBox(expected.GetProperty("empty"), panel, tree);
                MatchBox(expected.GetProperty("emptyIcon"), panel.GetVisualDescendants().OfType<PhosphorIcon>().Single(), tree);
                MatchBox(expected.GetProperty("emptyText"), label, tree);
                Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(), border => AutomationProperties.GetAutomationId(border)?.StartsWith("layer-drop-slot-") == true);
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryShortcutDuringLayerDrag_CancelsTheOldDropWithoutAddingAnotherEdit(bool redo)
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            editor.Mutate("预备名称", () => WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name = "另一个名称", WMTemplateChangeKind.Selection);
            if (redo) editor.Undo();
            await Settled(window, renderer);
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value;
            var target = Row(tree, "ROOT").TranslatePoint(new Point(100, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(target);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | (redo ? RawInputModifiers.Shift : RawInputModifiers.None));
            await Settled(window, renderer);
            Assert.Equal(redo ? "另一个名称" : "", WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name ?? "");
            var expected = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount; var cursor = editor.HistoryCursor;
            var metrics = renderer.Metrics;
            window.MouseUp(target, MouseButton.Left);
            Assert.Equal(expected, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount); Assert.Equal(cursor, editor.HistoryCursor);
            Assert.Equal(metrics, renderer.Metrics); Assert.False(tree.TryHandleBack());
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task Tree_ShowsTheRealDepthAndCollapseDoesNotEditOrRender()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            var metrics = renderer.Metrics; var history = editor.HistoryCount;
            Assert.Equal(32, Row(tree, "INNER-LINE").Bounds.Height);
            Assert.Equal(28, Row(tree, "INNER-LINE").Padding.Left - Row(tree, "ROOT").Padding.Left);
            Click(Button(tree, "collapse-ROOT")); Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "layer-row-INNER-LINE");
            Click(Button(tree, "collapse-ROOT")); Assert.NotNull(Row(tree, "INNER-LINE"));
            editor.Select("INNER-LINE"); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            editor.BeginTransaction("空事务"); editor.CommitTransaction();
            Assert.Equal(editor.CanUndo, ByName(window, "撤销").IsEnabled);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task RenameVisibilityLockAndUndoUseTheCanonicalHistory()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            tree.BeginRename("OUTSIDE"); await Until(() => tree.GetVisualDescendants().OfType<TextBox>().Any());
            var input = Assert.Single(tree.GetVisualDescendants().OfType<TextBox>()); input.Text = "  改名后的线  "; input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("改名后的线", WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name); Assert.Equal(history + 1, editor.HistoryCount);
            tree.BeginRename("OUTSIDE"); input = Assert.Single(tree.GetVisualDescendants().OfType<TextBox>()); input.Text = "取消的名称";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.Equal("改名后的线", WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name); Assert.Equal(history + 1, editor.HistoryCount);
            Click(Button(tree, "visible-OUTSIDE")); Assert.False(WMControlTree.Find(editor.Draft, "OUTSIDE")!.Enabled);
            await Settled(window, renderer); var paint = renderer.Metrics;
            Click(Button(tree, "lock-OUTSIDE")); Assert.True(WMControlTree.Find(editor.Draft, "OUTSIDE")!.IsLocked); Assert.Equal(paint, renderer.Metrics);
            editor.Undo(); Assert.False(WMControlTree.Find(editor.Draft, "OUTSIDE")!.IsLocked);
            editor.Undo(); Assert.True(WMControlTree.Find(editor.Draft, "OUTSIDE")!.Enabled);
            editor.Redo(); Assert.False(WMControlTree.Find(editor.Draft, "OUTSIDE")!.Enabled);
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RealPointerReparenting_MatchesTheCanonicalPixelsWithOneTransactionAndOneComposite(bool sameSize)
    {
        var document = Document(); document.Children.RemoveAt(0); // Use an empty transparent destination.
        document.Children.Insert(0, new WMContainer { ID = "TARGET", Style = new() { Position = WMPosition.Absolute,
            Left = WMStyleLength.Percent(sameSize ? 0 : 20), Top = WMStyleLength.Percent(sameSize ? 0 : 20),
            Width = WMStyleLength.Percent(sameSize ? 100 : 60), Height = WMStyleLength.Percent(sameSize ? 100 : 60), Overflow = WMOverflow.Visible } });
        var window = CreateLegacyWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            var before = renderer.Metrics!; var history = editor.HistoryCount;
            var original = await renderer.FlushAsync(); using var expected = SKBitmap.Decode(original!.ImageBytes);
            before = renderer.Metrics!;
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value; var target = Row(tree, "TARGET").TranslatePoint(new Point(100, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(start + new Vector(6, 0)); window.MouseMove(target); window.MouseUp(target, MouseButton.Left);
            Assert.Equal("TARGET", WMControlTree.FindParent(editor.Draft, "OUTSIDE")?.ID); Assert.Equal(history + 1, editor.HistoryCount);
            await Settled(window, renderer); Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(before.CompositeCount + 1, renderer.Metrics.CompositeCount);
            var result = await renderer.FlushAsync(); using var actual = SKBitmap.Decode(result!.ImageBytes);
            if (sameSize) Assert.Equal(expected.Pixels, actual.Pixels);
            var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
            using var reference = SKBitmap.Decode(canonical.ImageBytes); Assert.Equal(reference.Pixels, actual.Pixels);
            Assert.Equal(30, WMControlTree.Find(editor.Draft, "OUTSIDE")!.Style.Width.Value);
            editor.Undo(); Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE"));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task DesktopNestedDropSlot_UsesOriginalFullWidthAndIndentedLine()
    {
        using var fixture = ReadDropFixture();
        var original = fixture.RootElement.GetProperty("nestedSlot");
        var window = CreateLegacyWindow(Document());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var initial = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics!;
            var slot = tree.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "layer-drop-slot-ROOT-0");
            var line = Assert.IsType<Border>(slot.Child);
            MatchRect(slot, original.GetProperty("bounds"));
            MatchRect(line, original.GetProperty("line"));
            var edge = slot.TranslatePoint(new Point(3, slot.Bounds.Height / 2), window)!.Value;
            var markerOrigin = line.TranslatePoint(default, window)!.Value;
            Assert.True(edge.X < markerOrigin.X);

            StartDrag(tree, window, "OUTSIDE", edge);
            var marker = Color.Parse(fixture.RootElement.GetProperty("markerColor").GetString()!);
            Assert.Equal(marker, Assert.IsAssignableFrom<ISolidColorBrush>(line.Background).Color);
            Assert.Equal(initial, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics, renderer.Metrics);
            DrainLayout(window);
            using var snapshot = window.CaptureRenderedFrame()!;
            using var bytes = new MemoryStream(); snapshot.Save(bytes);
            using var raster = SKBitmap.Decode(bytes.ToArray());
            var y = (int)Math.Floor(markerOrigin.Y + line.Bounds.Height / 2);
            var color = new SKColor(marker.R, marker.G, marker.B, marker.A);
            Assert.Equal(color, raster.GetPixel((int)Math.Floor(markerOrigin.X + 24), y));
            Assert.NotEqual(color, raster.GetPixel((int)Math.Floor(edge.X), y));

            window.MouseUp(edge, MouseButton.Left);
            var target = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, "ROOT"));
            Assert.Equal("OUTSIDE", target.Controls[0].ID);
            Assert.Equal("INNER", target.Controls[1].ID);
            Assert.Equal(history + 1, editor.HistoryCount);
            await Settled(window, renderer);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics.CompositeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            editor.Undo();
            Assert.Equal(initial, Global.CanvasSerialize(editor.Draft));

            void MatchRect(Control control, JsonElement expected)
            {
                var origin = control.TranslatePoint(default, tree)!.Value;
                Assert.Equal(expected.GetProperty("x").GetDouble(), origin.X, 3);
                Assert.Equal(expected.GetProperty("y").GetDouble(), origin.Y, 3);
                Assert.Equal(expected.GetProperty("width").GetDouble(), control.Bounds.Width, 3);
                Assert.Equal(expected.GetProperty("height").GetDouble(), control.Bounds.Height, 3);
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData("before", 2)]
    [InlineData("after", 30)]
    [InlineData("target", 16)]
    public async Task DesktopRowDropCue_MatchesOriginalInsetAndKeepsIconsCentered(string kind, double y)
    {
        using var fixture = ReadDropFixture();
        var expected = fixture.RootElement.GetProperty("rowCues").GetProperty(kind);
        var window = CreateLegacyWindow(Document());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var initial = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            var row = Row(tree, "OTHER");
            var icon = row.GetVisualDescendants().OfType<PhosphorIcon>().First();
            var original = icon.TranslatePoint(default, row);
            var destination = row.TranslatePoint(new Point(100, y), window)!.Value;
            StartDrag(tree, window, "CHILD-LINE", destination);
            DrainLayout(window);

            var shadow = new BoxShadow { Color = Color.Parse(expected.GetProperty("color").GetString()!), IsInset = true,
                OffsetY = expected.GetProperty("offsetY").GetDouble(), Spread = expected.GetProperty("spread").GetDouble() };
            Assert.Equal(new BoxShadows(shadow), row.BoxShadow);
            Assert.Equal(new Thickness(0), row.BorderThickness);
            Assert.Equal(original, icon.TranslatePoint(default, row));
            var fill = Assert.IsAssignableFrom<ISolidColorBrush>(row.Background).Color;
            Assert.Equal(kind == "target" ? Color.Parse("#E4EEFC") : Colors.Transparent, fill);

            var blank = tree.TranslatePoint(new Point(100, tree.Bounds.Height - 100), window)!.Value;
            window.MouseMove(blank); window.MouseUp(blank, MouseButton.Left);
            Assert.Equal(default, row.BoxShadow);
            Assert.Equal(initial, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task AThinRootLine_RemainsVisibleAfterMovingIntoANewShortContainer()
    {
        var document = Document(); document.Children.Clear();
        document.CanvasSizing.ReferenceWidth = 1080; document.CanvasSizing.ReferenceHeight = 1080;
        WMControlTree.Add(document, new WMLine { ID = "THIN", Thickness = 1 }, null);
        var lineId = document.Children[0].ID;
        var window = CreateLegacyWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            WMContainer? target = null;
            editor.Mutate("添加图层", () => target = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null), WMTemplateChangeKind.All);
            await Settled(window, renderer);
            var original = await renderer.FlushAsync(); using var before = SKBitmap.Decode(original!.ImageBytes);
            Assert.Contains(before.Pixels, pixel => pixel.Red < 100 && pixel.Alpha > 0);
            var metrics = renderer.Metrics!;
            Assert.True(tree.MoveLayer(lineId, target!.ID, 0)); await Settled(window, renderer);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics.CompositeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            var result = await renderer.FlushAsync(); using var after = SKBitmap.Decode(result!.ImageBytes);
            var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
            using var reference = SKBitmap.Decode(canonical.ImageBytes);
            Assert.Equal(reference.Pixels, after.Pixels);
            Assert.Contains(after.Pixels, pixel => pixel.Red < 100 && pixel.Alpha > 0);
            Assert.Contains(surface.CurrentFrame!.Layers, layer => layer.NodeId == target.ID && layer.IsVisible);
            Assert.Contains(surface.CurrentFrame!.Layers, layer => layer.NodeId == lineId && layer.IsVisible && layer.ParentId == target.ID);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task InvalidMovesAndCancelledPointerDrags_DoNotChangeHistoryOrRender()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount; var metrics = renderer.Metrics;
            Assert.False(tree.MoveLayer("ROOT", "ROOT", 0)); Assert.False(tree.MoveLayer("ROOT", "INNER", 0));
            Assert.False(tree.MoveLayer("OTHER", "INNER", 0)); Assert.False(tree.MoveLayer("OUTSIDE", null, -1));
            Assert.False(tree.MoveLayer("OUTSIDE", null, 100)); Assert.False(tree.MoveLayer("OUTSIDE", null, 1));
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value; var target = Row(tree, "ROOT").TranslatePoint(new Point(100, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(target); window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.MouseUp(target, MouseButton.Left);
            Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE")); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            Click(Button(tree, "lock-OUTSIDE")); history = editor.HistoryCount; metrics = renderer.Metrics;
            Assert.False(tree.MoveLayer("OUTSIDE", "ROOT", 0)); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task CopyAndConfirmedContainerDeletion_RemainUndoableAndBlockCloseWhilePending()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            tree.Duplicate("ROOT"); Assert.Equal(history + 1, editor.HistoryCount);
            var flattened = WMControlTree.Flatten(editor.Draft); Assert.Equal(flattened.Count, flattened.Select(node => node.ID).Distinct().Count());
            var copied = Assert.IsType<WMContainer>(editor.Draft.Children[1]); Assert.Equal(2, copied.Controls.Count); Assert.Equal(copied.ID, copied.Controls[0].PNode.PID);
            var confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            tree.ConfirmDeleteAsync = (_, count) => { Assert.Equal(3, count); return confirm.Task; };
            var deleting = tree.DeleteAsync(copied.ID); Assert.True(tree.IsBusy); Assert.False(await window.RequestCloseAsync());
            window.Close(); Assert.True(window.IsVisible); confirm.SetResult(false); await deleting; Assert.NotNull(WMControlTree.Find(editor.Draft, copied.ID));
            tree.ConfirmDeleteAsync = (_, _) => Task.FromResult(true); await tree.DeleteAsync(copied.ID);
            Assert.Null(WMControlTree.Find(editor.Draft, copied.ID)); editor.Undo(); Assert.NotNull(WMControlTree.Find(editor.Draft, copied.ID));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task InspectorCommands_ShareLayerDeletionStateAndDuplication()
    {
        var document = Document(); document.Children[0].Name = null!;
        var window = CreateLegacyWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            editor.Select("ROOT");
            var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
            await Until(() => inspector.GetVisualDescendants().OfType<TextBox>().Any(input => input.Text == "卡片"));
            Click(Assert.Single(inspector.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "删除"));
            window.UpdateLayout();
            var form = Assert.Single(window.GetVisualDescendants().OfType<DesktopLayerDeleteForm>());
            Assert.Contains(form.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("3 个子图层") == true);
            Assert.True(tree.IsBusy); Assert.False(await window.RequestCloseAsync());
            Assert.NotNull(WMControlTree.Find(editor.Draft, "ROOT")); Click(form.Commands[0]);
            await Until(() => !tree.IsBusy);
            Click(Assert.Single(inspector.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "复制"));
            var copy = Assert.IsType<WMContainer>(editor.Draft.Children[1]);
            Assert.Equal(copy.ID, editor.SelectedControlId); Assert.Equal("未命名容器 副本", copy.Name);
        }
        finally { await window.Designer.DisposeAsync(); }
    }

    [AvaloniaFact]
    public async Task ADelayedDeleteDecision_CannotDeleteFromAReplacementDocument()
    {
        using var tree = new DesignerLayerTree(); var first = WMTemplateEditorState.Create(Document(), trackDefaultPrimary: false, upgradeLayoutToV3: false); tree.Present(first);
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        tree.ConfirmDeleteAsync = (_, _) => pending.Task; var deleting = tree.DeleteAsync("ROOT"); Assert.True(tree.IsBusy);
        var replacement = WMTemplateEditorState.Create(Document(), trackDefaultPrimary: false, upgradeLayoutToV3: false); tree.Present(replacement); pending.SetResult(true); await deleting;
        Assert.NotNull(WMControlTree.Find(replacement.Draft, "ROOT")); Assert.Equal(1, replacement.HistoryCount);
    }

    [AvaloniaFact]
    public async Task ASelectionOnlyLock_ImmediatelyBlocksCanvasResizeWithoutRendering()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; editor.Select("OUTSIDE");
            Click(Button(tree, "lock-OUTSIDE")); var history = editor.HistoryCount; var metrics = renderer.Metrics;
            var frame = surface.CurrentFrame!; var bounds = frame.Layers.Single(layer => layer.NodeId == "OUTSIDE").Bounds;
            var endpoint = new Point(bounds.X + bounds.Width, bounds.Y + bounds.Height / 2).Transform(surface.ViewTransform);
            // Stay inside the line while still targeting its resize handle.
            var local = endpoint - new Vector(.25, 0);
            var point = surface.TranslatePoint(local, window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseMove(point + new Vector(40, 0)); window.MouseUp(point + new Vector(40, 0), MouseButton.Left);
            Assert.False(editor.IsTransactionActive); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            Assert.Equal(30, WMControlTree.Find(editor.Draft, "OUTSIDE")!.Style.Width.Value);
            editor.BeginTransaction("未修改的参数"); Assert.False(ByName(window, "撤销").IsEnabled); editor.CommitTransaction(); Assert.True(ByName(window, "撤销").IsEnabled);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task ContextCommands_JoinFlowAndAddToTheChosenContainer()
    {
        var document = Document(); var child = ((WMContainer)document.Children[0]).Controls[1];
        child.Style.Position = WMPosition.Absolute; child.Style.Left = WMStyleLength.Percent(5); child.Style.Transform.ScaleX = 1.2;
        var window = CreateLegacyWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            var point = Row(tree, "CHILD-LINE").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(point, MouseButton.Right); window.MouseUp(point, MouseButton.Right);
            var menu = Assert.IsType<ContextMenu>(Row(tree, "CHILD-LINE").ContextMenu);
            var join = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == "加入自动布局"); join.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
            var joined = WMControlTree.Find(editor.Draft, "CHILD-LINE")!;
            Assert.Equal(WMPosition.Static, joined.Style.Position); Assert.Null(joined.Style.Left); Assert.Equal(1, joined.Style.Transform.ScaleX); Assert.Equal(history + 1, editor.HistoryCount);
            await Settled(window, renderer);
            point = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(point, MouseButton.Right); window.MouseUp(point, MouseButton.Right);
            menu = Assert.IsType<ContextMenu>(Row(tree, "ROOT").ContextMenu);
            var add = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == "添加线条到此容器"); add.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
            var root = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, "ROOT")); Assert.Equal(3, root.Controls.Count);
            Assert.Equal(root.ID, root.Controls[^1].PNode.PID); Assert.Equal(WMPosition.Static, root.Controls[^1].Style.Position); Assert.Equal(history + 2, editor.HistoryCount);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task PointerHover_ExpandsCollapsedContainerAndTheFinalDropStaysOneEdit()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            Click(Button(tree, "collapse-ROOT")); await Task.Delay(30);
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value; var target = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(target);
            await Until(() => tree.GetVisualDescendants().OfType<Border>().Any(item => AutomationProperties.GetAutomationId(item) == "layer-row-INNER-LINE"));
            await Until(() => Row(tree, "ROOT").BoxShadow.Count == 1);
            Assert.Equal(Color.Parse("#6D9DE0"), Row(tree, "ROOT").BoxShadow[0].Color);
            Assert.Equal(history, editor.HistoryCount); Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE"));
            window.MouseUp(target, MouseButton.Left); Assert.Equal("ROOT", WMControlTree.FindParent(editor.Draft, "OUTSIDE")?.ID); Assert.Equal(history + 1, editor.HistoryCount);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task WindowsLayerQuickDropPreservesTheCollapsedDestination()
    {
        if (!OperatingSystem.IsWindows()) return;

        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var before = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics!;
            Click(Button(tree, "collapse-TARGET"));
            DrainLayout(window);
            var toggle = Button(tree, "collapse-TARGET");
            Assert.True(toggle.Focus(NavigationMethod.Tab));
            var center = Row(tree, "TARGET").TranslatePoint(new Point(100, 16), window)!.Value;

            StartDrag(tree, window, "SOURCE", center);
            var cue = Row(tree, "TARGET").BoxShadow;
            Assert.Equal(1, cue.Count);
            Assert.Equal(Color.Parse("#6D9DE0"), cue[0].Color);
            window.MouseUp(center, MouseButton.Left);
            DrainLayout(window);

            Assert.Equal("SOURCE", editor.SelectedControlId);
            Assert.Equal("TARGET", WMControlTree.FindParent(editor.Draft, "SOURCE")?.ID);
            Assert.Equal(new[] { "CHILD", "SOURCE" }, ((WMContainer)editor.Draft.Children[0]).Controls.Select(node => node.ID));
            Assert.Equal(history + 1, editor.HistoryCount);
            await Settled(window, renderer);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics!.CompositeCount);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics.DecodeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.DoesNotContain(tree.GetVisualDescendants(), control => AutomationProperties.GetAutomationId(control) == "layer-row-SOURCE");
            Assert.DoesNotContain(tree.GetVisualDescendants(), control => AutomationProperties.GetAutomationId(control) == "layer-row-CHILD");
            toggle = Button(tree, "collapse-TARGET");
            Assert.Equal("展开容器", AutomationProperties.GetName(toggle));
            Assert.True(toggle.IsFocused);

            var committed = renderer.Metrics;
            Click(toggle);
            DrainLayout(window);
            Assert.True(Row(tree, "SOURCE").Bounds.Height > 0);
            Assert.Equal(committed, renderer.Metrics);
            Assert.True(editor.Undo());
            Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData("same")]
    [InlineData("fallback")]
    [InlineData("blank")]
    [InlineData("different")]
    public async Task WindowsLayerReleaseUsesTheCurrentOrLastIndicatedDestination(string scenario)
    {
        if (!OperatingSystem.IsWindows()) return;

        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            editor.Select("TARGET");
            DrainLayout(window);
            var before = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var metrics = renderer.Metrics!;
            var slot = Assert.Single(tree.GetVisualDescendants().OfType<Border>(),
                item => AutomationProperties.GetAutomationId(item) == "layer-drop-slot-root-1");
            var slotCenter = slot.TranslatePoint(new Rect(slot.Bounds.Size).Center, window)!.Value;
            var center = Row(tree, "TARGET").TranslatePoint(new Point(100, 16), window)!.Value;
            var blank = tree.TranslatePoint(new Point(tree.Bounds.Width + 30, center.Y), window)!.Value;
            var different = Row(tree, "LAST").TranslatePoint(new Point(100, 28), window)!.Value;

            StartDrag(tree, window, "SOURCE", scenario == "same" ? slotCenter : center);
            if (scenario == "same")
                Assert.Equal(Color.Parse("#2F73CF"), Assert.IsType<SolidColorBrush>(Assert.IsType<Border>(slot.Child).Background).Color);
            else
                Assert.Equal(1, Row(tree, "TARGET").BoxShadow.Count);
            if (scenario == "blank")
            {
                window.MouseMove(blank);
                Assert.Equal(0, Row(tree, "TARGET").BoxShadow.Count);
            }

            window.MouseUp(scenario == "same" ? slotCenter : scenario == "different" ? different : blank, MouseButton.Left);
            DrainLayout(window);
            await Settled(window, renderer);

            Assert.Equal(0, Row(tree, "TARGET").BoxShadow.Count);
            Assert.Equal(scenario == "blank" ? "TARGET" : "SOURCE", editor.SelectedControlId);
            Assert.Equal(scenario == "fallback" ? "TARGET" : null, WMControlTree.FindParent(editor.Draft, "SOURCE")?.ID);
            if (scenario is "same" or "blank")
            {
                Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
                Assert.Equal(history, editor.HistoryCount);
                Assert.Equal(metrics, renderer.Metrics);
            }
            else
            {
                if (scenario == "different")
                    Assert.Equal(new[] { "TARGET", "LAST", "SOURCE" }, editor.Draft.Children.Select(node => node.ID));
                Assert.Equal(history + 1, editor.HistoryCount);
                Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics!.CompositeCount);
                Assert.Equal(metrics.DecodeCount, renderer.Metrics.DecodeCount);
                Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task DragAfterAnInlineRenameCommitsBothEditsInOrderWithoutASecondDrag()
    {
        var window = CreateLegacyWindow(Document());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var initial = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics!;
            var history = editor.HistoryCount;
            tree.BeginRename("ROOT");
            var input = tree.GetVisualDescendants().OfType<TextBox>().Single();
            await Until(() => input.IsFocused);
            input.Text = "拖动前的容器名";
            var target = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;

            StartDrag(tree, window, "OUTSIDE", target);
            window.MouseUp(target, MouseButton.Left);
            await Settled(window, renderer);

            Assert.Equal("ROOT", WMControlTree.FindParent(editor.Draft, "OUTSIDE")?.ID);
            Assert.Equal("拖动前的容器名", WMControlTree.Find(editor.Draft, "ROOT")?.Name);
            Assert.Equal(history + 2, editor.HistoryCount);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics!.CompositeCount);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics!.EncodeCount);
            Assert.True(editor.Undo());
            Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE"));
            Assert.Equal("拖动前的容器名", WMControlTree.Find(editor.Draft, "ROOT")?.Name);
            Assert.True(editor.Undo());
            Assert.Equal(initial, Global.CanvasSerialize(editor.Draft));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task PointerAtTheScrollEdge_ScrollsTheTreeAndEscapeCancelsTheDrop()
    {
        var document = Document(); for (var index = 0; index < 40; index++) document.Children.Add(new WMLine { ID = "SCROLL-" + index, Thickness = 2,
            Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(20) } });
        var window = CreateLegacyWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var history = surface.Editor!.HistoryCount;
            var viewport = tree.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value;
            var edge = viewport.TranslatePoint(new Point(100, viewport.Bounds.Height - 5), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(edge); await Until(() => viewport.Offset.Y > 20);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.MouseUp(edge, MouseButton.Left);
            Assert.Equal(history, surface.Editor.HistoryCount); Assert.Null(WMControlTree.FindParent(surface.Editor.Draft, "OUTSIDE"));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task DesktopLayerRow_ShowsAnInsetOutlineOnlyForKeyboardFocus()
    {
        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            var row = Row(tree, "TARGET");
            var origin = row.TranslatePoint(default, window)!.Value;
            var caret = Button(tree, "collapse-TARGET").TranslatePoint(default, row);
            var outline = new SKColor(45, 108, 223);

            Assert.False(tree.IsTabStop);
            var add = ByName(window, "添加图层");
            Assert.True(add.Focus(NavigationMethod.Tab));
            Assert.Null(add.FocusAdorner);
            var tint = Assert.Single(add.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_InteractionTint");
            await Until(() => Math.Abs(tint.Opacity - .12) < .001);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.True(row.IsFocused);
            Assert.Contains(":focus-visible", row.Classes);
            Assert.Equal(outline, ReadPixel(0));
            Assert.Equal(outline, ReadPixel(1));
            Assert.NotEqual(outline, ReadPixel(2));
            Assert.Equal(caret, Button(tree, "collapse-TARGET").TranslatePoint(default, row));

            Button(tree, "collapse-TARGET").Focus(NavigationMethod.Tab);
            var caretOrigin = Button(tree, "collapse-TARGET").TranslatePoint(default, window)!.Value;
            Assert.Equal(new SKColor(16, 16, 16), PixelAt((int)caretOrigin.X + 9, (int)caretOrigin.Y - 1));
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            var copy = Button(tree, "copy-TARGET");
            Assert.True(copy.IsFocused);
            var copyOrigin = copy.TranslatePoint(default, window)!.Value;
            Assert.Equal(new SKColor(16, 16, 16), PixelAt((int)copyOrigin.X + 12, (int)copyOrigin.Y - 1));
            var name = row.TranslatePoint(new Point(94, 16), window)!.Value;
            window.MouseDown(name, MouseButton.Left);
            window.MouseUp(name, MouseButton.Left);

            Assert.True(row.IsFocused);
            Assert.Equal("TARGET", editor.SelectedControlId);
            Assert.DoesNotContain(":focus-visible", row.Classes);
            Assert.Equal(new SKColor(223, 234, 250), ReadPixel(0));
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics, renderer.Metrics);

            SKColor ReadPixel(int y) => PixelAt((int)origin.X + 90, (int)origin.Y + y);

            SKColor PixelAt(int x, int y)
            {
                DrainLayout(window);
                using var captured = window.CaptureRenderedFrame()!;
                using var bytes = new MemoryStream();
                captured.Save(bytes);
                using var bitmap = SKBitmap.Decode(bytes.ToArray());
                return bitmap.GetPixel(x, y);
            }
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task DesktopCollapseAndExpand_KeepFocusOnTheRowOrTheCaretThatActed()
    {
        var window = CreateLegacyWindow(BrowserLayerDocument());
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var original = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            var row = Row(tree, "TARGET");
            Assert.True(row.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.Same(row, Row(tree, "TARGET"));

            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "layer-row-CHILD");
            row = Row(tree, "TARGET");
            Assert.True(row.IsFocused);
            Assert.Contains(":focus-visible", row.Classes);
            Assert.Equal("展开容器", AutomationProperties.GetName(Button(tree, "collapse-TARGET")));

            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.True(Button(tree, "collapse-TARGET").IsFocused);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            var caret = Button(tree, "collapse-TARGET");
            Assert.True(caret.IsFocused);
            Assert.Contains(":focus-visible", caret.Classes);
            Assert.Equal("收起容器", AutomationProperties.GetName(caret));
            Assert.NotNull(Row(tree, "CHILD"));

            var area = caret.TranslatePoint(new Point(9, 12), window)!.Value;
            window.MouseDown(area, MouseButton.Left);
            window.MouseUp(area, MouseButton.Left);
            caret = Button(tree, "collapse-TARGET");
            Assert.True(caret.IsFocused);
            Assert.Contains(":focus-visible", caret.Classes);
            Assert.Equal("展开容器", AutomationProperties.GetName(caret));

            Row(tree, "TARGET").Focus(NavigationMethod.Tab);
            area = caret.TranslatePoint(new Point(9, 12), window)!.Value;
            window.MouseDown(area, MouseButton.Left);
            window.MouseUp(area, MouseButton.Left);
            caret = Button(tree, "collapse-TARGET");
            Assert.True(caret.IsFocused);
            Assert.DoesNotContain(":focus-visible", caret.Classes);
            Assert.Equal("收起容器", AutomationProperties.GetName(caret));
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(1, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task DesktopScrollDrag_ReparentsToAnInitiallyOffscreenContainerAndSavesItsOrder()
    {
        var document = BrowserLayerDocument();
        document.ID = Guid.NewGuid().ToString("N");
        for (var index = 0; index < 22; index++)
            document.Children.Add(new WMLine { ID = $"FILLER-{index}", Thickness = 1, Enabled = false,
                Style = new() { Position = WMPosition.Absolute } });
        document.Children.Add(new WMContainer { ID = "BOTTOM", Style = new()
        {
            Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100)
        }});
        var output = Path.Combine(Path.GetTempPath(), "watermark-desktop-scroll-drag", document.ID);
        var window = new MainWindow(document, defaultTemplatesRoot: output) { Height = 640 };
        NativeDesignerTestAccess.SetLegacyLayout(window, document);
        window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            var editor = surface.Editor!;
            var initial = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics!;
            var viewport = tree.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var lastRow = Row(tree, "BOTTOM");
            Assert.True(lastRow.TranslatePoint(default, viewport)!.Value.Y > viewport.Viewport.Height);
            Assert.True(Row(tree, "TARGET").Focus(NavigationMethod.Tab));
            var edge = viewport.TranslatePoint(new Point(105, viewport.Bounds.Height - 2), window)!.Value;
            StartDrag(tree, window, "SOURCE", edge);
            // The row becomes visible before the last autoscroll tick. Wait
            // for its final position before translating the release point.
            await Until(() => viewport.Offset.Y >= viewport.Extent.Height - viewport.Viewport.Height
                && lastRow.TranslatePoint(new Point(0, lastRow.Bounds.Height), viewport)!.Value.Y < viewport.Viewport.Height);
            DrainLayout(window);
            var drop = lastRow.TranslatePoint(new Point(105, 16), window)!.Value;
            window.MouseMove(drop);
            window.MouseUp(drop, MouseButton.Left);
            await Settled(window, renderer);

            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal("BOTTOM", WMControlTree.FindParent(editor.Draft, "SOURCE")?.ID);
            Assert.Equal(0, WMControlTree.Find(editor.Draft, "SOURCE")!.PNode.SEQ);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics!.CompositeCount);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics.DecodeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            var edited = Global.CanvasSerialize(editor.Draft);
            Assert.True(editor.Undo());
            Assert.Equal(initial, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            Assert.Equal(edited, Global.CanvasSerialize(editor.Draft));

            var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            window.TemplateSaved += id => saved.TrySetResult(id);
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            Assert.Equal(document.ID, await saved.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            var config = await File.ReadAllTextAsync(Path.Combine(output, document.ID, "config.json"));
            var reopened = Global.ReadConfig(config);
            Assert.Equal(2, reopened.LayoutSchemaVersion);
            Assert.Equal(editor.Draft.Children.Select(node => node.ID), reopened.Children.Select(node => node.ID));
            var moved = Assert.Single(WMControlTree.FindParent(reopened, "SOURCE")!.Controls);
            Assert.Equal("BOTTOM", moved.PNode.PID);
            Assert.Equal(0, moved.PNode.SEQ);
            Assert.Equal(WMPosition.Absolute, moved.Style.Position);
        }
        finally
        {
            await Close(window);
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task SelectingStableRows_PreservesKeyboardFocusAndDoubleClickRename()
    {
        var window = CreateLegacyWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var row = Row(tree, "OUTSIDE");
            var name = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "未命名分割线");
            var point = name.TranslatePoint(new Point(Math.Min(12, name.Bounds.Width / 2), 12), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.Same(row, Row(tree, "OUTSIDE")); Assert.True(row.IsKeyboardFocusWithin);
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            await Until(() => tree.GetVisualDescendants().OfType<TextBox>().Any());
            var input = Assert.Single(tree.GetVisualDescendants().OfType<TextBox>()); input.Text = "双击重命名";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("双击重命名", WMControlTree.Find(surface.Editor!.Draft, "OUTSIDE")!.Name);
            point = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); Assert.True(Row(tree, "ROOT").IsKeyboardFocusWithin);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "layer-row-INNER-LINE");
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); Assert.NotNull(Row(tree, "INNER-LINE"));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task EmptyDocument_ShowsTheOriginalEmptyStateAndRootAddMenu()
    {
        var document = Document(); document.Children.Clear(); var window = CreateLegacyWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "暂无图层");
            NativeLayerTestActions.AddLine(window);
            var added = Assert.IsType<WMLine>(Assert.Single(surface.Editor!.Draft.Children)); Assert.Equal("0", added.PNode.PID);
            Assert.Equal(WMPosition.Absolute, added.Style.Position); Assert.Equal("新分割线", added.Name);
            surface.Editor.Undo(); Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "暂无图层");
        }
        finally { await Close(window); }
    }

    private static MainWindow CreateLegacyWindow(WMCanvas document)
    {
        var window = new MainWindow(document);
        NativeDesignerTestAccess.SetLegacyLayout(window, document);
        return window;
    }

    private static Border Row(DesignerLayerTree tree, string id) => Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "layer-row-" + id);
    private static JsonDocument ReadDropFixture() => JsonDocument.Parse(typeof(NativeLayerTreeTests).Assembly
        .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopLayerDropBrowserBaseline.json")!);
    private static JsonDocument ReadLayerFixture()
    {
        using var stream = typeof(NativeLayerTreeTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopLayerTreeBrowserBaseline.json")!;
        return JsonDocument.Parse(stream);
    }
    private static Border MenuPanel(ContextMenu menu, string id) => menu.GetVisualDescendants().OfType<Border>().Single(panel => AutomationProperties.GetAutomationId(panel) == id);
    private static void MatchBox(JsonElement expected, Control control, Control origin, double tolerance = .06)
    {
        var point = control.TranslatePoint(default, origin);
        if (point is null)
        {
            var pixels = control.PointToScreen(default) - origin.PointToScreen(default);
            var scale = TopLevel.GetTopLevel(origin)!.RenderScaling;
            point = new Point(pixels.X / scale, pixels.Y / scale);
        }
        var actual = new[] { point.Value.X, point.Value.Y, control.Bounds.Width, control.Bounds.Height };
        Assert.All(actual.Select((value, index) => (value, expected: expected[index].GetDouble())),
            coordinate => Assert.InRange(coordinate.value, coordinate.expected - tolerance, coordinate.expected + tolerance));
    }
    private static WMCanvas BrowserLayerDocument()
    {
        var document = Document();
        document.Children.Clear();
        var container = new WMContainer { ID = "TARGET", Name = "目标容器",
            Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) } };
        container.Controls.Add(new WMLine { ID = "CHILD", Name = "子图层", Thickness = 2 });
        document.Children.Add(container);
        document.Children.Add(new WMLine { ID = "SOURCE", Name = "拖动图层", Thickness = 2,
            Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(30) } });
        document.Children.Add(new WMLine { ID = "LAST", Name = "尾部图层", Thickness = 2, Style = new() { Position = WMPosition.Absolute } });
        return document;
    }
    private static void StartDrag(DesignerLayerTree tree, Window window, string id, Point destination)
    {
        var grip = tree.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "drag-" + id);
        var start = grip.TranslatePoint(new Rect(grip.Bounds.Size).Center, window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(destination);
    }
    private static void DrainLayout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }
    private static Button Button(DesignerLayerTree tree, string id) => Assert.Single(tree.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetAutomationId(button) == id);
    private static Button ByName(Window window, string label) => Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == label);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task<(DesignerLayerTree, TemplateCanvas, WMNativeDesignerSession)> Ready(MainWindow window)
    {
        var surface = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
        await Until(() => surface.CurrentFrame is not null); await Settled(window, renderer);
        return (window.GetVisualDescendants().OfType<DesignerLayerTree>().Single(), surface, renderer);
    }
    private static async Task Settled(MainWindow window, WMNativeDesignerSession renderer)
    { await Until(() => (Task)NativeDesignerTestAccess.Field(window, "renderTask") is { IsCompleted: true }); }
    private static async Task Until(Func<bool> ready)
    { var end = DateTime.UtcNow.AddSeconds(10); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static async Task Close(MainWindow window)
    { window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved(); window.Close(); await Until(() => !window.IsVisible); }
    private static WMCanvas Document()
    {
        var canvas = new WMCanvas { Name = "原生图层树", LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF" };
        var root = new WMContainer { ID = "ROOT", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(60), Height = WMStyleLength.Percent(60), Overflow = WMOverflow.Visible } };
        var inner = new WMContainer { ID = "INNER", Style = new() { Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(30) } };
        inner.Controls.Add(new WMLine { ID = "INNER-LINE", Thickness = 2 }); root.Controls.Add(inner); root.Controls.Add(new WMLine { ID = "CHILD-LINE", Thickness = 2 }); canvas.Children.Add(root);
        canvas.Children.Add(new WMLine { ID = "OUTSIDE", Thickness = 2, Color = "#222222FF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(30) } });
        canvas.Children.Add(new WMContainer { ID = "OTHER", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(10), Height = WMStyleLength.Percent(10) } });
        return canvas;
    }
}
