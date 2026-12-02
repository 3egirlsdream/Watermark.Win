using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopExportBrowserGeometryTests
{
    [AvaloniaFact]
    public void DesktopExport_ResultWheelClampsBeforePassingTheNextNotchToTheSidebar()
    {
        var state = State("default");
        var results = Enumerable.Range(1, 8).Select(index => new WMExportItemResult(
            $"photo-{index}", WMExportItemStatus.Succeeded, null, $"saved-{index}.jpg", "saved", null)).ToArray();
        using var view = new DesktopExportControls();
        view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            var outer = (ScrollViewer)Find("desktop-export-scroll");
            var list = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => AutomationProperties.GetName(s) == "导出结果");
            var footer = Find("desktop-export-actions");
            outer.ScrollToEnd();
            Layout();
            var outerEnd = outer.ScrollBarMaximum.Y;
            var innerEnd = list.ScrollBarMaximum.Y;
            var lines = OperatingSystem.IsWindows() && GetWheelSettings(0x0068, 0, out var configured, 0) != 0 ? configured : 3;
            var innerStep = WheelStep(list);
            var outerStep = WheelStep(outer);
            Wheel(-1);
            Assert.Equal(Math.Min(innerEnd, innerStep), list.Offset.Y, 6);
            Assert.Equal(outerEnd, outer.Offset.Y);
            if (innerStep == 0) return;

            var nearOuterEnd = outerEnd - Math.Min(35, outerStep / 2);
            outer.Offset = new Vector(0, nearOuterEnd);
            list.Offset = new Vector(0, innerEnd - Math.Min(20, innerStep / 2));
            Wheel(-1);
            Assert.Equal(innerEnd, list.Offset.Y);
            Assert.Equal(nearOuterEnd, outer.Offset.Y);
            Wheel(-1);
            Assert.Equal(innerEnd, list.Offset.Y);
            Assert.Equal(outerEnd, outer.Offset.Y);

            list.Offset = new Vector(0, Math.Min(20, innerStep / 2));
            Wheel(1);
            Assert.Equal(0, list.Offset.Y);
            Assert.Equal(outerEnd, outer.Offset.Y);
            Wheel(1);
            Assert.Equal(0, list.Offset.Y);
            Assert.Equal(Math.Max(0, outerEnd - outerStep), outer.Offset.Y, 6);

            double WheelStep(ScrollViewer target) => !OperatingSystem.IsWindows() ? 50
                : lines == -1 ? target.Viewport.Height * .875 : lines * (100d / 3);

            void Wheel(double direction)
            {
                Layout();
                var top = list.TranslatePoint(default, window)!.Value;
                var footerTop = footer.TranslatePoint(default, window)!.Value.Y;
                var visibleBottom = Math.Min(top.Y + list.Viewport.Height, footerTop);
                Assert.True(visibleBottom > Math.Max(0, top.Y));
                window.MouseWheel(new Point(top.X + list.Viewport.Width / 2, (Math.Max(0, top.Y) + visibleBottom) / 2),
                    new Vector(0, direction));
                Layout();
            }
        }
        finally { window.Close(); }

        Control Find(string id) => view.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetAutomationId(c) == id);
        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern int GetWheelSettings(uint action, uint param, out int value, uint flags);

    [AvaloniaFact]
    public void DesktopExport_OuterScrollbarKeepsBrowserPageAndKeyboardNavigation()
    {
        using var view = new DesktopExportControls();
        view.Present(State("default"), true, true);
        var window = new Window { Content = view, Width = 340, Height = 380 };
        window.Show();
        try
        {
            Layout();
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            var bar = Assert.Single(scroll.GetVisualDescendants().OfType<ScrollBar>(), bar => bar.IsEffectivelyVisible);
            Assert.False(scroll.IsTabStop);
            Assert.Equal(10, bar.Bounds.Width);
            Assert.Equal(Color.Parse("#FCFCFC"), Assert.IsAssignableFrom<ISolidColorBrush>(bar.Background).Color);
            var fill = Assert.Single(bar.GetVisualDescendants().OfType<DesktopScrollThumbFill>());
            Assert.Equal(6, fill.Bounds.Width);
            Assert.Equal(332.5, bar.LargeChange);

            var close = Button("关闭导出设置");
            close.Focus(NavigationMethod.Tab);
            Key(PhysicalKey.ArrowDown);
            Assert.Equal(40, scroll.Offset.Y);
            Key(PhysicalKey.PageDown);
            Assert.Equal(372.5, scroll.Offset.Y);
            Key(PhysicalKey.End);
            Assert.Equal(scroll.ScrollBarMaximum.Y, scroll.Offset.Y);
            Key(PhysicalKey.Home);
            Assert.Equal(0, scroll.Offset.Y);
            Assert.True(close.IsFocused);

            PointerClick(new Point(65, 120));
            Assert.True(Assert.IsType<Border>(scroll.Content).IsFocused);
            Key(PhysicalKey.PageDown);
            Assert.Equal(332.5, scroll.Offset.Y);
            close.Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Home);
            var barOrigin = bar.TranslatePoint(default, window)!.Value;
            PointerClick(barOrigin + new Vector(5, 350));
            Assert.Equal(332.5, scroll.Offset.Y);
            Assert.True(close.IsFocused);
            Key(PhysicalKey.Home);
            PointerClick(barOrigin + new Vector(5, 250));
            Assert.Equal(332.5, scroll.Offset.Y);
            Assert.Equal(Color.Parse("#636363"), Assert.IsAssignableFrom<ISolidColorBrush>(fill.Background).Color);
            window.MouseMove(new Point(100, 100));
            Layout();
            Assert.Equal(Color.Parse("#8B8B8B"), Assert.IsAssignableFrom<ISolidColorBrush>(fill.Background).Color);

            var run = Button("导出选中图片");
            run.Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Home);
            Assert.Equal(0, scroll.Offset.Y);
            Assert.True(run.IsFocused);
            Key(PhysicalKey.ArrowDown);
            Assert.Equal(40, scroll.Offset.Y);
        }
        finally { window.Close(); }

        Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(button =>
            AutomationProperties.GetName(button) == name);
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Layout();
        }
        void PointerClick(Point point)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Layout();
        }
        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_ShiftTrackJumpContinuesDraggingUntilRelease()
    {
        var state = State("default");
        var results = Enumerable.Range(1, 8).Select(index => new WMExportItemResult(
            $"photo-{index}", WMExportItemStatus.Succeeded, null, $"saved-{index}.jpg", "saved", null)).ToArray();
        using var view = new DesktopExportControls();
        view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            Layout();
            var scroll = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            var bar = Assert.Single(scroll.GetVisualDescendants().OfType<ScrollBar>(), control =>
                control.TemplatedParent == scroll && control.IsEffectivelyVisible);
            var thumb = Assert.Single(bar.GetVisualDescendants().OfType<Thumb>());
            var close = Assert.Single(view.GetVisualDescendants().OfType<Button>(), button =>
                AutomationProperties.GetName(button) == "关闭导出设置");
            close.Focus(NavigationMethod.Tab);
            var point = bar.TranslatePoint(new Point(5, 275), window)!.Value;
            const double originalOffset = 25;
            scroll.Offset = new Vector(0, originalOffset);
            Layout();

            window.MouseDown(point, MouseButton.Left, RawInputModifiers.Shift);
            Layout();
            Assert.InRange(scroll.Offset.Y, 343, 346);
            Assert.True(close.IsFocused);
            AssertAtThumbCenter(point.Y);

            MoveHeld(point + new Vector(-35, 24));
            Assert.InRange(scroll.Offset.Y, 395, 399);
            AssertAtThumbCenter(point.Y + 24);

            MoveHeld(point + new Vector(-125, 30));
            Assert.Equal(originalOffset, scroll.Offset.Y);
            MoveHeld(point + new Vector(0, -18));
            Assert.InRange(scroll.Offset.Y, 302, 306);
            AssertAtThumbCenter(point.Y - 18);

            var end = point + new Vector(0, 235);
            MoveHeld(end);
            Assert.Equal(scroll.ScrollBarMaximum.Y, scroll.Offset.Y);
            window.MouseUp(end, MouseButton.Left);
            window.MouseMove(point + new Vector(0, 60));
            Layout();
            Assert.Equal(scroll.ScrollBarMaximum.Y, scroll.Offset.Y);

            window.MouseDown(new Point(point.X, 160), MouseButton.Left, RawInputModifiers.Shift);
            Layout();
            Assert.InRange(scroll.Offset.Y, 86, 90);
            AssertAtThumbCenter(160);
            view.IsVisible = false;
            Layout();
            view.IsVisible = true;
            Layout();
            var reopenedOffset = scroll.Offset.Y;
            MoveHeld(point);
            Assert.Equal(reopenedOffset, scroll.Offset.Y);
            window.MouseUp(point, MouseButton.Left);

            void AssertAtThumbCenter(double y)
            {
                var center = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
                Assert.InRange(center.Y, y - 1, y + 1);
            }
            void MoveHeld(Point target)
            {
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                Layout();
            }
        }
        finally { window.Close(); }

        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_DirectThumbDragKeepsTheGrabOffsetAndSnapsBackOutsideTheTrack()
    {
        if (!OperatingSystem.IsWindows()) return;

        var state = State("default");
        var results = Enumerable.Range(1, 8).Select(index => new WMExportItemResult(
            $"photo-{index}", WMExportItemStatus.Succeeded, null, $"saved-{index}.jpg", "saved", null)).ToArray();
        using var view = new DesktopExportControls();
        view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            Layout();
            var scroll = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            var bar = Assert.Single(scroll.GetVisualDescendants().OfType<ScrollBar>(), control =>
                control.TemplatedParent == scroll && control.IsEffectivelyVisible);
            var thumb = Assert.Single(bar.GetVisualDescendants().OfType<Thumb>());
            var point = bar.TranslatePoint(new Point(5, 100), window)!.Value;
            const double originalOffset = 25;
            scroll.Offset = new Vector(0, originalOffset);
            Layout();
            var origin = thumb.TranslatePoint(default, window)!.Value.Y;

            window.MouseDown(point, MouseButton.Left);
            Assert.Equal(originalOffset, scroll.Offset.Y);
            MoveHeld(point + new Vector(-35, 18));
            Assert.InRange(scroll.Offset.Y, 64, 66);
            Assert.InRange(thumb.TranslatePoint(default, window)!.Value.Y, origin + 17, origin + 19);

            MoveHeld(point + new Vector(-125, 30));
            Assert.Equal(originalOffset, scroll.Offset.Y);
            MoveHeld(point + new Vector(0, -18));
            Assert.Equal(0, scroll.Offset.Y);
            var outside = point + new Vector(-125, 60);
            MoveHeld(outside);
            Assert.Equal(originalOffset, scroll.Offset.Y);
            window.MouseUp(outside, MouseButton.Left);
            window.MouseMove(point + new Vector(0, 60));
            Layout();
            Assert.Equal(originalOffset, scroll.Offset.Y);

            void MoveHeld(Point target)
            {
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                Layout();
            }
        }
        finally { window.Close(); }

        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public async Task DesktopExport_HeldTrackPagesOnPressAndStopsAtThePointer()
    {
        if (!OperatingSystem.IsWindows()) return;

        var state = State("default");
        var results = Enumerable.Range(1, 8).Select(index => new WMExportItemResult(
            $"photo-{index}", WMExportItemStatus.Succeeded, null, $"saved-{index}.jpg", "saved", null)).ToArray();
        using var view = new DesktopExportControls();
        view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var scroll = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            var bar = Assert.Single(scroll.GetVisualDescendants().OfType<ScrollBar>(), control =>
                control.TemplatedParent == scroll && control.IsEffectivelyVisible);
            var thumb = Assert.Single(bar.GetVisualDescendants().OfType<Thumb>());
            var point = bar.TranslatePoint(new Point(5, 275), window)!.Value;

            window.MouseDown(point, MouseButton.Left);
            Assert.Equal(420, scroll.Offset.Y);
            await Task.Delay(350);
            Assert.Equal(420, scroll.Offset.Y);

            var nearEnd = point + new Vector(0, 155);
            window.MouseMove(nearEnd, RawInputModifiers.LeftMouseButton);
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (scroll.Offset.Y == 420 && timeout.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(15);
            Assert.InRange(scroll.Offset.Y, 420.01, scroll.ScrollBarMaximum.Y);
            await Task.Delay(150);
            window.UpdateLayout();
            var thumbEnd = thumb.TranslatePoint(new Point(5, thumb.Bounds.Height), window)!.Value.Y;
            Assert.True(thumbEnd >= nearEnd.Y - 1);

            window.MouseUp(nearEnd, MouseButton.Left);
            var releasedOffset = scroll.Offset.Y;
            window.MouseMove(point + new Vector(0, 175));
            await Task.Delay(300);
            Assert.Equal(releasedOffset, scroll.Offset.Y);

            scroll.ScrollToHome();
            window.UpdateLayout();
            window.MouseMove(nearEnd);
            window.MouseDown(nearEnd, MouseButton.Left);
            Assert.Equal(420, scroll.Offset.Y);
            var outside = nearEnd + new Vector(-35, 0);
            window.MouseMove(outside, RawInputModifiers.LeftMouseButton);
            await Task.Delay(350);
            Assert.Equal(420, scroll.Offset.Y);
            window.MouseUp(outside, MouseButton.Left);
            window.MouseMove(nearEnd);
            await Task.Delay(300);
            Assert.Equal(420, scroll.Offset.Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DesktopExport_ResultTrackRepeatsWholePagesWithoutScrollingTheSidebar()
    {
        if (!OperatingSystem.IsWindows()) return;

        var state = State("default");
        var results = Enumerable.Range(1, 8).Select(index => new WMExportItemResult(
            $"photo-{index}", WMExportItemStatus.Succeeded, null, $"saved-{index}.jpg", "saved", null)).ToArray();
        using var view = new DesktopExportControls();
        view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            var sidebar = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            var list = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetName(control) == "导出结果");
            sidebar.ScrollToEnd();
            window.UpdateLayout();
            var sidebarOffset = sidebar.Offset.Y;
            var bar = Assert.Single(list.GetVisualDescendants().OfType<ScrollBar>(), control =>
                control.TemplatedParent == list && control.IsEffectivelyVisible);
            Assert.Equal(126, bar.LargeChange);

            var firstPage = bar.TranslatePoint(new Point(5, 70), window)!.Value;
            window.MouseMove(firstPage);
            window.MouseDown(firstPage, MouseButton.Left);
            Assert.Equal(126, list.Offset.Y);
            await Task.Delay(350);
            Assert.Equal(126, list.Offset.Y);
            window.MouseUp(firstPage, MouseButton.Left);

            list.ScrollToHome();
            window.UpdateLayout();
            var secondPage = bar.TranslatePoint(new Point(5, 99), window)!.Value;
            window.MouseMove(secondPage);
            window.MouseDown(secondPage, MouseButton.Left);
            Assert.Equal(126, list.Offset.Y);
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (list.Offset.Y == 126 && timeout.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(15);
            Assert.Equal(252, list.Offset.Y);
            await Task.Delay(350);
            Assert.Equal(252, list.Offset.Y);
            window.MouseUp(secondPage, MouseButton.Left);
            Assert.Equal(sidebarOffset, sidebar.Offset.Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopExport_ResultThumbJumpAndDraggingStayInsideTheResultsList()
    {
        if (!OperatingSystem.IsWindows()) return;

        var state = State("default");
        var results = Enumerable.Range(1, 8).Select(index => new WMExportItemResult(
            $"photo-{index}", WMExportItemStatus.Succeeded, null, $"saved-{index}.jpg", "saved", null)).ToArray();
        using var view = new DesktopExportControls();
        view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            var sidebar = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            var list = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), control =>
                AutomationProperties.GetName(control) == "导出结果");
            sidebar.ScrollToEnd();
            Layout();
            var sidebarOffset = sidebar.Offset.Y;
            var bar = Assert.Single(list.GetVisualDescendants().OfType<ScrollBar>(), control =>
                control.TemplatedParent == list && control.IsEffectivelyVisible);
            var jump = bar.TranslatePoint(new Point(5, 98), window)!.Value;
            window.MouseDown(jump, MouseButton.Left, RawInputModifiers.Shift);
            Layout();
            Assert.InRange(list.Offset.Y, 220, 225);
            MoveHeld(jump + new Vector(-35, 18));
            Assert.InRange(list.Offset.Y, 273, 279);
            MoveHeld(jump + new Vector(-125, 30));
            Assert.Equal(0, list.Offset.Y);
            MoveHeld(jump + new Vector(0, 8));
            Assert.InRange(list.Offset.Y, 244, 248);
            window.MouseUp(jump, MouseButton.Left);

            const double originalOffset = 25;
            list.Offset = new Vector(0, originalOffset);
            Layout();
            var grab = bar.TranslatePoint(new Point(5, 30), window)!.Value;
            var outside = grab + new Vector(-125, 30);
            window.MouseDown(grab, MouseButton.Left);
            Assert.Equal(originalOffset, list.Offset.Y);
            MoveHeld(grab + new Vector(-35, 18));
            Assert.InRange(list.Offset.Y, 77, 80);
            MoveHeld(outside);
            Assert.Equal(originalOffset, list.Offset.Y);
            window.MouseUp(outside, MouseButton.Left);
            window.MouseMove(grab + new Vector(0, 8));
            Layout();
            Assert.Equal(originalOffset, list.Offset.Y);
            Assert.Equal(sidebarOffset, sidebar.Offset.Y);

            void MoveHeld(Point point)
            {
                window.MouseMove(point, RawInputModifiers.LeftMouseButton);
                Layout();
            }
        }
        finally { window.Close(); }

        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_OverviewKeepsItsEdgeAndPendingCopyFollowsSidebarWidth()
    {
        using var view = new DesktopExportControls();
        var state = State("default");
        view.Present(state, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            Layout();
            var overview = Find("desktop-export-overview");
            var pending = Find("desktop-export-pending");
            var run = view.GetVisualDescendants().OfType<Button>().Single(b =>
                AutomationProperties.GetName(b) == "导出选中图片");
            var settledY = overview.TranslatePoint(default, view)!.Value.Y;
            var labels = overview.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Equal(new[] { 15d, 22.5, 15d, 13.5 }, labels.Select(label => label.Bounds.Height));

            using var frame = new RenderTargetBitmap(new PixelSize(680, 960), new Vector(192, 192));
            frame.Render(view);
            using var png = new MemoryStream();
            frame.Save(png);
            using var pixels = SKBitmap.Decode(png.ToArray());
            var origin = overview.TranslatePoint(default, view)!.Value;
            var left = (int)Math.Round(origin.X * 2);
            var middle = (int)Math.Round((origin.Y + overview.Bounds.Height / 2) * 2);
            var border = pixels.GetPixel(left + 1, middle);
            var fill = pixels.GetPixel(left + 7, middle);
            Assert.InRange(border.Red - fill.Red, 10, 50);
            Assert.InRange(border.Blue, 48, 130);
            var below = (int)Math.Ceiling((origin.Y + overview.Bounds.Height) * 2) + 5;
            Assert.InRange(pixels.GetPixel(left + 110, below).Red, 210, 240);

            view.Present(state with { HasTransientEdits = true }, true, true);
            Layout();
            Assert.True(pending.IsEffectivelyVisible);
            Assert.False(run.IsEnabled);
            var warning = pending.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Equal(new[] { 19.5, 18d }, warning.Select(label => label.Bounds.Height));
            Assert.Single(warning[1].TextLayout.TextLines);
            Assert.Equal(settledY + 90.5, overview.TranslatePoint(default, view)!.Value.Y);

            window.Width = 310;
            Layout();
            Assert.Equal(new[] { 19.5, 36d }, warning.Select(label => label.Bounds.Height));
            Assert.Equal(2, warning[1].TextLayout.TextLines.Count);
            Assert.Equal(settledY + 108.5, overview.TranslatePoint(default, view)!.Value.Y);
            Assert.False(run.IsEnabled);

            view.Present(state, true, true);
            Layout();
            Assert.False(pending.IsEffectivelyVisible);
            Assert.Equal(settledY, overview.TranslatePoint(default, view)!.Value.Y);
            Assert.True(run.IsEnabled);
        }
        finally { window.Close(); }

        Control Find(string id) => view.GetVisualDescendants().OfType<Control>().Single(c =>
            AutomationProperties.GetAutomationId(c) == id);
        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_OverflowingResultsScrollIndependentlyAndRetainSavedNames()
    {
        var media = Enumerable.Range(0, 8).Select(index => new WMWorkspaceMedia
        {
            Id = $"media-{index}", DisplayName = $"source-{index}.jpg", OriginalReference = $"source-{index}.jpg",
            Artifact = new WMImageArtifact { Id = $"media-{index}", FilePath = $"source-{index}.jpg" }
        }).ToArray();
        const string longTitle = "长文件名-original-camera-file-name-more-than-one-row-example.jpg";
        var items = media.Select((item, index) => new WMExportItemResult(item.Id, WMExportItemStatus.Failed,
            null, index == 3 ? longTitle : item.DisplayName, null, "模拟导出错误：目标文件夹不可写，请检查权限后重试。")).ToArray();
        items[0] = Saved(items[0], "source-0 (2).jpg");
        var state = new WMWorkspaceState { Media = media, ExportTool = new(WMExportDraft.Default, items, false) };
        using var view = new DesktopExportControls();
        view.Present(state, true, true);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            Update();
            var outer = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => AutomationProperties.GetAutomationId(s) == "desktop-export-scroll");
            var list = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => AutomationProperties.GetName(s) == "导出结果");
            outer.ScrollToEnd();
            Update();
            Assert.Equal(new Size(270, 144), list.Viewport);
            Assert.Equal(430, list.Extent.Height);
            Assert.True(list.Focusable);
            var thumb = Assert.Single(list.GetVisualDescendants().OfType<ScrollBar>(), bar =>
                bar.IsEffectivelyVisible && bar.Orientation == global::Avalonia.Layout.Orientation.Vertical);
            Assert.Equal(11, thumb.Bounds.Width);

            var rows = Rows();
            Assert.Equal(8, rows.Length);
            Assert.All(rows, row => Assert.Equal(270, row.Bounds.Width));
            Assert.Equal("source-0 (2).jpg", Labels(rows[0])[0].Text);
            Assert.Equal("已保存", Labels(rows[0])[1].Text);
            Assert.True(Labels(rows[3])[0].TextLayout.TextLines.Single().HasCollapsed);
            Assert.All(rows, row => Assert.Equal(Color.Parse("#172033"),
                Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(Assert.Single(row.GetVisualDescendants().OfType<PhosphorIcon>()))).Color));

            var outerOffset = outer.Offset.Y;
            var center = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height / 2), window)!.Value;
            window.MouseWheel(center, new Vector(0, -1));
            Update();
            Assert.True(list.Offset.Y > 0);
            Assert.Equal(outerOffset, outer.Offset.Y);
            list.Offset = default;
            Button("仅重试失败的 7 张").Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Tab);
            Assert.True(list.IsFocused);
            var outline = view.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().Single(c => c.Name == "ExportResultsFocusOutline");
            Assert.True(outline.IsEffectivelyVisible);
            Key(PhysicalKey.ArrowDown);
            Assert.Equal(40, list.Offset.Y);
            Key(PhysicalKey.PageDown);
            Assert.Equal(166, list.Offset.Y);
            Key(PhysicalKey.End);
            Assert.Equal(286, list.Offset.Y);
            Key(PhysicalKey.Home);
            Assert.Equal(0, list.Offset.Y);
            Key(PhysicalKey.ArrowDown);

            var retried = items.ToArray();
            retried[3] = Saved(items[3], "saved-after-retry.jpg");
            view.Present(state with { ExportTool = state.ExportTool with { Results = retried } }, true, true);
            Update();
            Assert.Equal(40, list.Offset.Y);
            Assert.Equal("saved-after-retry.jpg", Labels(Rows()[3])[0].Text);
            Assert.Equal("已保存", Labels(Rows()[3])[1].Text);
            Assert.Equal(items[2].ErrorMessage, Labels(Rows()[2])[1].Text);
            Key(PhysicalKey.Tab);
            Assert.True(Button("导出选中图片").IsFocused);
            Assert.False(outline.IsEffectivelyVisible);

            view.Present(state with { ExportTool = state.ExportTool with { Results = items[..2] } }, true, true);
            Update();
            Assert.False(list.Focusable);
            Assert.Equal(281, list.Viewport.Width);
            Assert.Equal(0, list.Offset.Y);
            Button("仅重试失败的 1 张").Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Tab);
            Assert.True(Button("导出选中图片").IsFocused);

            view.Present(state, true, true);
            Update();
            var outerBar = VerticalBar(outer);
            var outerThumb = Assert.Single(outerBar.GetVisualDescendants().OfType<Thumb>());
            var resultThumb = Assert.Single(thumb.GetVisualDescendants().OfType<Thumb>());
            var arrows = outerBar.GetVisualDescendants().OfType<RepeatButton>()
                .Where(button => button.Name is "PART_LineUpButton" or "PART_LineDownButton").ToArray();
            Assert.Equal(2, arrows.Length);
            var cards = new[] { "文件格式", "图片质量", "输出尺寸", "保存位置" }.Select(title =>
                view.GetVisualDescendants().OfType<Border>().Single(card =>
                    AutomationProperties.GetAutomationId(card) == "desktop-export-" + title)).ToArray();
            var initialHeights = cards.Select(card => card.Bounds.Height).ToArray();
            var overview = view.GetVisualDescendants().OfType<Border>().Single(card =>
                AutomationProperties.GetAutomationId(card) == "desktop-export-overview");
            var initialOverviewHeight = overview.Bounds.Height;
            var initialExtent = outer.Extent.Height;
            var platform = window.PlatformImpl!;
            var notifyDpiChange = Assert.IsType<Action<double>>(
                platform.GetType().GetProperty(nameof(TopLevel.ScalingChanged))?.GetValue(platform));
            outer.Offset = new Vector(0, 300);
            list.Offset = new Vector(0, 40);
            Update();

            foreach (var (scale, outerPixels, innerPixels, borderPixels) in new[]
                     { (1.25, 13, 13, 1), (1.75, 18, 19, 1), (2.0, 20, 22, 2), (1.5, 15, 16, 1), (1.0, 10, 11, 1) })
            {
                notifyDpiChange(scale);
                Update();
                Assert.Equal(scale, window.RenderScaling);
                Assert.Equal(outerPixels, outerBar.Bounds.Width * scale, 6);
                Assert.Equal(outerPixels, outerThumb.Bounds.Width * scale, 6);
                Assert.All(arrows, arrow => Assert.Equal(outerPixels, arrow.Bounds.Width * scale, 6));
                Assert.Equal(innerPixels, thumb.Bounds.Width * scale, 6);
                Assert.Equal(innerPixels, resultThumb.Bounds.Width * scale, 6);
                Assert.Equal(list.Bounds.Width - innerPixels / scale, list.Viewport.Width, 6);
                Assert.Equal(300, outer.Offset.Y);
                Assert.Equal(40, list.Offset.Y);
                var border = borderPixels / scale;
                var borderDelta = 2 * (1 - border);
                var overviewHeight = Math.Max(82, initialOverviewHeight - borderDelta);
                for (var i = 0; i < cards.Length; i++)
                {
                    Assert.Equal(new Thickness(border), cards[i].BorderThickness);
                    Assert.Equal(initialHeights[i] - (i == 3 ? 2 : 1) * borderDelta, cards[i].Bounds.Height, 6);
                }
                Assert.Equal(overviewHeight, overview.Bounds.Height, 6);
                Assert.Equal(initialExtent - (initialOverviewHeight - overviewHeight) - 6 * borderDelta, outer.Extent.Height, 6);
                var destination = Button("默认目录");
                var destinationIcon = Assert.IsType<PhosphorIcon>(((Grid)destination.Content!).Children[0]);
                Assert.Equal(new Thickness(border), destination.BorderThickness);
                Assert.Equal(destination.Bounds.Height / 2,
                    destinationIcon.TranslatePoint(new Point(0, destinationIcon.Bounds.Height / 2), destination)!.Value.Y, 6);
                Assert.All(Rows(), row =>
                {
                    Assert.Equal(new Thickness(border), Assert.IsType<Border>(row).BorderThickness);
                    Assert.Equal(46.5 + 2 * border, row.Bounds.Height, 6);
                    Assert.Equal(list.Viewport.Width, row.Bounds.Width, 6);
                    var icon = Assert.Single(row.GetVisualDescendants().OfType<PhosphorIcon>());
                    Assert.Equal(row.Bounds.Height / 2, icon.TranslatePoint(new Point(0, icon.Bounds.Height / 2), row)!.Value.Y, 6);
                });
            }

            notifyDpiChange(1.25);
            view.Present(state with { ExportTool = state.ExportTool with { Results = items[..2] } }, true, true);
            Update();
            Assert.False(thumb.IsEffectivelyVisible);
            Assert.Equal(list.Bounds.Width, list.Viewport.Width, 6);
            Assert.All(Rows(), row => Assert.Equal(new Thickness(.8), Assert.IsType<Border>(row).BorderThickness));
            view.Present(state, true, true);
            Update();
            Assert.True(thumb.IsEffectivelyVisible);
            Assert.All(Rows(), row => Assert.Equal(new Thickness(.8), Assert.IsType<Border>(row).BorderThickness));
        }
        finally { window.Close(); }

        static WMExportItemResult Saved(WMExportItemResult item, string name) => item with
        {
            Status = WMExportItemStatus.Succeeded, DestinationHandle = Path.Combine(Path.GetTempPath(), name), ErrorMessage = null
        };
        Control[] Rows() => view.GetVisualDescendants().OfType<Control>().Where(c =>
            AutomationProperties.GetAutomationId(c)?.StartsWith("desktop-export-result-", StringComparison.Ordinal) == true).ToArray();
        static TextBlock[] Labels(Control row) => row.GetVisualDescendants().OfType<TextBlock>().ToArray();
        static ScrollBar VerticalBar(ScrollViewer scroll) => scroll.GetVisualDescendants().OfType<ScrollBar>()
            .Single(bar => bar.TemplatedParent == scroll && bar.Orientation == global::Avalonia.Layout.Orientation.Vertical);
        Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_RetryKeepsCenteredContentAndOriginalKeyboardFocus()
    {
        using var view = new DesktopExportControls();
        var state = State("results");
        var requests = 0;
        view.RetryRequested += () => requests++;
        view.Present(state, true, true);
        var window = new Window { Width = 340, Height = 480, Content = view };
        window.Show();
        try
        {
            var retry = Button("仅重试失败的 1 张");
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            Update();
            Button("选择位置").Focus(NavigationMethod.Tab);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            scroll.ScrollToEnd();
            Update();

            var outline = Assert.Single(retry.GetVisualDescendants().OfType<DesktopAccountFocusOutline>());
            var surface = Assert.Single(retry.GetVisualDescendants().OfType<ContentPresenter>());
            var content = Assert.IsType<StackPanel>(retry.Content);
            var icon = Assert.Single(content.Children.OfType<PhosphorIcon>());
            var text = Assert.Single(content.Children.OfType<TextBlock>());
            Assert.True(retry.IsFocused && outline.IsVisible);
            Assert.Equal(0, outline.Inset);
            Assert.Equal(new CornerRadius(13), outline.TargetCornerRadius);
            Assert.Null(retry.FocusAdorner);
            Assert.Equal(new Size(24, 24), icon.Bounds.Size);
            Assert.Equal(8, text.Bounds.Left - icon.Bounds.Right, 6);
            var origin = content.TranslatePoint(default, retry)!.Value;
            Assert.Equal(retry.Bounds.Width, 2 * origin.X + content.Bounds.Width, 6);
            Assert.Equal(retry.Bounds.Height, 2 * origin.Y + content.Bounds.Height, 6);

            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(0, requests);
            CheckUnchanged();
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(1, requests);
            Assert.True(retry.IsFocused && outline.IsVisible);

            var point = Center();
            window.MouseDown(point, MouseButton.Left);
            Assert.True(outline.IsVisible);
            Assert.Equal(1, requests);
            CheckUnchanged();
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(2, requests);
            Assert.True(retry.IsFocused && outline.IsVisible);

            window.FocusManager!.ClearFocus();
            window.MouseDown(point, MouseButton.Left);
            Assert.False(outline.IsVisible);
            CheckUnchanged();
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(3, requests);

            view.Present(state with { ExportTool = state.ExportTool with { IsBusy = true } }, true, true);
            scroll.ScrollToEnd();
            Update();
            Assert.False(retry.IsEnabled || outline.IsVisible);
            Assert.Equal(.5, retry.Opacity);
            Assert.True(RenderOptions.GetRequiresFullOpacityHandling(retry));
            Assert.Same(TextElement.GetForeground(icon), icon.DisabledForeground);
            window.MouseDown(Center(), MouseButton.Left);
            window.MouseUp(Center(), MouseButton.Left);
            retry.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.Equal(3, requests);

            view.Present(state, true, true);
            Assert.True(retry.IsEnabled);
            Assert.Equal(1, retry.Opacity);
            Assert.Same(retry, Button("仅重试失败的 1 张"));

            Point Center() => retry.TranslatePoint(new Point(retry.Bounds.Width / 2, retry.Bounds.Height / 2), window)!.Value;
            void CheckUnchanged()
            {
                Assert.Equal(1, retry.Opacity);
                Assert.Equal(origin, content.TranslatePoint(default, retry));
                Assert.True(retry.RenderTransform?.Value.IsIdentity ?? true);
                Assert.Equal(Color.Parse("#EAF2FF"), Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color);
            }
        }
        finally { window.Close(); }

        Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_ProgressPaintsTheOriginalThinTrackAndPercentage()
    {
        using var view = new DesktopExportControls();
        var state = State("busy");
        view.Present(state, true, true);
        var window = new Window { Width = 340, Height = 820, Content = view };
        window.Show();
        try
        {
            var panel = view.GetVisualDescendants().OfType<Border>()
                .Single(border => AutomationProperties.GetAutomationId(border) == "desktop-export-progress");
            var bar = Assert.Single(panel.GetVisualDescendants().OfType<ProgressBar>());
            var caption = panel.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text != "正在生成照片");
            window.UpdateLayout();
            Assert.Equal(8, caption.FontSize);
            Assert.Equal(12, caption.LineHeight);
            Assert.Equal(6, bar.Bounds.Height);
            Assert.Equal(255, bar.Bounds.Width);

            var empty = new SKColor(239, 239, 239);
            var accent = new SKColor(23, 105, 224);
            var emptyEdge = new SKColor(178, 178, 178);
            var accentEdge = new SKColor(70, 111, 171);
            CheckFrame(0, empty, emptyEdge, empty, emptyEdge);
            CheckFrame(40, accent, accentEdge, empty, emptyEdge);
            CheckFrame(100, accent, accentEdge, accent, accentEdge);

            void CheckFrame(int percent, SKColor left, SKColor leftEdge, SKColor right, SKColor rightEdge)
            {
                view.Present(state with { ActiveJob = state.ActiveJob with { Progress = percent } }, true, true);
                window.UpdateLayout();
                Assert.Equal(percent / 100d, bar.Value);
                Assert.Equal((percent / 100d).ToString("P0"), caption.Text);
                using var frame = new RenderTargetBitmap(new PixelSize(510, 12), new Vector(192, 192));
                frame.Render(bar);
                using var stream = new MemoryStream();
                frame.Save(stream);
                using var pixels = SKBitmap.Decode(stream.ToArray());
                Assert.Equal(0, pixels.GetPixel(40, 2).Alpha);
                Assert.Equal(0, pixels.GetPixel(40, 9).Alpha);
                Assert.Equal(left, pixels.GetPixel(40, 6));
                Assert.Equal(right, pixels.GetPixel(360, 6));
                AssertColor(leftEdge, pixels.GetPixel(40, 4));
                AssertColor(rightEdge, pixels.GetPixel(360, 7));
            }
        }
        finally { window.Close(); }

        static void AssertColor(SKColor expected, SKColor actual)
        {
            Assert.Equal(expected.Alpha, actual.Alpha);
            Assert.InRange(Math.Abs(expected.Red - actual.Red), 0, 1);
            Assert.InRange(Math.Abs(expected.Green - actual.Green), 0, 1);
            Assert.InRange(Math.Abs(expected.Blue - actual.Blue), 0, 1);
        }
    }

    [AvaloniaFact]
    public void DesktopExport_CloseUsesOriginalFeedbackAndReopensAtTheTop()
    {
        using var view = new DesktopExportControls();
        view.Present(State("results"), true, true);
        var requests = 0;
        var closeOnRequest = false;
        view.CloseRequested += () =>
        {
            requests++;
            if (closeOnRequest) view.IsVisible = false;
        };
        var window = new Window { Width = 340, Height = 480, Content = view };
        window.Show();
        try
        {
            Update();
            var close = Assert.Single(view.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetName(button) == "关闭导出设置");
            var tint = Assert.Single(close.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_InteractionTint");
            var layers = Assert.Single(close.GetVisualDescendants().OfType<Grid>(),
                grid => grid.Name == "PART_InteractionLayers");
            var caption = Assert.Single(close.GetVisualDescendants().OfType<TextBlock>());
            var scroll = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(),
                item => AutomationProperties.GetAutomationId(item) == "desktop-export-scroll");
            tint.Transitions = null;
            Assert.Equal(new Size(50, 28), close.Bounds.Size);
            Assert.Equal(new CornerRadius(4), tint.CornerRadius);
            Assert.Null(close.FocusAdorner);
            Assert.Equal(3, layers.Children.Count);
            Assert.Equal(Color.Parse("#1F2937"), Assert.IsAssignableFrom<ISolidColorBrush>(tint.Background).Color);
            Assert.Equal(16, caption.Bounds.Height);
            var captionOrigin = caption.TranslatePoint(default, close)!.Value;
            Assert.Equal(close.Bounds.Width, 2 * captionOrigin.X + caption.Bounds.Width, 6);
            Assert.Equal(close.Bounds.Height, 2 * captionOrigin.Y + caption.Bounds.Height, 6);
            Assert.Equal(0, tint.Opacity);

            close.Focus(NavigationMethod.Tab);
            Assert.Equal(.12, tint.Opacity);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Contains(":pressed", close.Classes);
            Assert.Equal(.12, tint.Opacity);
            Assert.Equal(1, close.Opacity);
            Assert.Equal(0, requests);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(1, requests);

            var point = close.TranslatePoint(new Point(close.Bounds.Width / 2, close.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            Assert.Equal(.04, tint.Opacity);
            window.MouseDown(point, MouseButton.Left);
            Assert.Equal(1, close.Opacity);
            Assert.Equal(1, requests);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(2, requests);

            scroll.ScrollToEnd();
            Update();
            Assert.True(scroll.Offset.Y > 0);
            closeOnRequest = true;
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Update();
            Assert.Equal(3, requests);
            Assert.False(view.IsVisible || close.IsFocused);
            view.IsVisible = true;
            Update();
            Assert.Equal(0, scroll.Offset.Y);
        }
        finally { window.Close(); }

        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_NumericFieldsFollowOriginalFocusAndEditTiming()
    {
        using var view = new DesktopExportControls();
        var state = State("custom");
        var drafts = new List<WMExportDraft>();
        view.DraftChanged += draft =>
        {
            drafts.Add(draft);
            state = state with { ExportTool = state.ExportTool with { Draft = draft } };
            view.Present(state, true, true);
        };
        view.Present(state, true, true);
        var window = new Window { Width = 340, Height = 740, Content = view };
        window.Show();
        try
        {
            Update();
            var scroll = Id<ScrollViewer>("desktop-export-scroll");
            var footer = Id<Border>("desktop-export-actions");
            var sizeFrame = Id<Border>("desktop-export-custom-number");
            var label = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "最长边像素");
            var size = Editor(view.CustomSize);
            var quality = Editor(view.Quality.Number);
            var qualityFrame = Assert.Single(((Grid)view.Quality.Number.Parent!).Children.OfType<Border>());
            var slider = view.Quality.Track;
            var rail = slider.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_ContinuousRail");
            var thumb = Assert.Single(slider.GetVisualDescendants().OfType<Thumb>());
            var surface = thumb.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_ThumbSurface");
            Assert.True(rail.IsVisible);
            Assert.False(rail.IsHitTestVisible);
            Assert.False(thumb.ClipToBounds);
            var segments = slider.GetVisualDescendants().OfType<Border>().Where(border => border.Name == "PART_TrackSegment").ToArray();
            Assert.Equal(2, segments.Length);
            Assert.All(segments, segment => Assert.False(segment.IsVisible));
            AssertProgress(.8);
            Assert.Equal(16.5, size.Bounds.Height);
            Assert.Equal(28, quality.Bounds.Height);
            Assert.Null(size.FocusAdorner);
            Assert.Null(quality.FocusAdorner);
            Assert.Equal(Color.Parse("#CFD6DF"), Assert.IsAssignableFrom<ISolidColorBrush>(qualityFrame.BorderBrush).Color);
            Assert.Same(label, AutomationProperties.GetLabeledBy(view.CustomSize));

            scroll.Offset = new Vector(0, 120);
            Update();
            window.MouseDown(Center(label), MouseButton.Left);
            window.MouseUp(Center(label), MouseButton.Left);
            Update();
            Assert.True(size.IsFocused);
            Assert.Equal(size.SelectionStart, size.SelectionEnd);

            Type(size, "700");
            Key(PhysicalKey.Enter);
            Assert.Equal("700", size.Text);
            Assert.Empty(drafts);
            Key(PhysicalKey.ArrowUp);
            Assert.Equal(701, Assert.Single(drafts).CustomMaximumLongEdge);

            window.MouseWheel(Center(size), new Vector(0, 1));
            Assert.Equal("702", size.Text);
            Assert.Single(drafts);
            window.FocusManager!.ClearFocus();
            Assert.Equal(702, drafts[^1].CustomMaximumLongEdge);
            Assert.Equal(2, drafts.Count);

            scroll.ScrollToHome();
            Update();
            var initialOffset = scroll.Offset.Y;
            size.Focus(NavigationMethod.Tab);
            Update();
            Assert.True(scroll.Offset.Y > initialOffset);
            Assert.True(sizeFrame.TranslatePoint(new Point(0, sizeFrame.Bounds.Height), window)!.Value.Y
                <= footer.TranslatePoint(default, window)!.Value.Y + .01);
            Type(size, "528.5");
            window.FocusManager.ClearFocus();
            Assert.Equal("528.5", size.Text);
            Assert.Equal(2, drafts.Count);
            size.Focus(NavigationMethod.Tab);
            Type(size, "319");
            window.FocusManager.ClearFocus();
            Assert.Equal(320, drafts[^1].CustomMaximumLongEdge);
            Assert.Equal(3, drafts.Count);

            quality.Focus(NavigationMethod.Tab);
            Update();
            Assert.Equal(Color.Parse("#2878E5"), Assert.IsAssignableFrom<ISolidColorBrush>(qualityFrame.BorderBrush).Color);
            Assert.Equal(2, qualityFrame.BoxShadow[0].Spread);
            Type(quality, "84");
            Assert.True(quality.IsFocused);
            Assert.Equal(84, drafts[^1].Quality);
            Assert.Equal(84, view.Quality.Track.Value);
            AssertProgress(.6);
            Type(quality, "59");
            Assert.Equal(60, drafts[^1].Quality);
            Assert.Equal(60, view.Quality.Track.Value);
            AssertProgress(0);
            Key(PhysicalKey.ArrowUp);
            Assert.Equal(61, drafts[^1].Quality);
            Assert.Equal(6, drafts.Count);

            var platform = window.PlatformImpl!;
            var notifyDpiChange = Assert.IsType<Action<double>>(
                platform.GetType().GetProperty(nameof(TopLevel.ScalingChanged))?.GetValue(platform));
            foreach (var (scale, physicalBorder) in new[] { (1.25, 1), (1.5, 1), (1.75, 1), (2.0, 2), (1.0, 1) })
            {
                notifyDpiChange(scale);
                Update();
                var border = physicalBorder / scale;
                Assert.Equal(new Thickness(border), sizeFrame.BorderThickness);
                Assert.Equal(new Thickness(border), qualityFrame.BorderThickness);
                Assert.Equal(16.5, size.Bounds.Height);
                Assert.Equal(30 - 2 * border, quality.Bounds.Height, 6);
                Assert.Equal(sizeFrame.Bounds.Height / 2, Center(size).Y - sizeFrame.TranslatePoint(default, window)!.Value.Y, 6);
                Assert.Equal(qualityFrame.Bounds.Height / 2, Center(quality).Y - qualityFrame.TranslatePoint(default, window)!.Value.Y, 6);
                Assert.Equal(8 + border, quality.TranslatePoint(default, qualityFrame)!.Value.X, 6);
                Assert.Equal(4, rail.Bounds.Height);
                Assert.Equal(15, surface.Bounds.Height);
                Assert.Equal(Center(slider).Y, Center(thumb).Y, 6);
                Assert.Equal(Center(slider).Y - 1, Center(rail).Y, 6);
                Assert.Equal(Center(slider).Y - 1, Center(surface).Y, 6);
                Assert.True(quality.IsFocused);
                Assert.Equal(6, drafts.Count);
            }

            slider.Focus(NavigationMethod.Tab);
            Update();
            Assert.True(slider.IsFocused);
            Assert.Equal(3, surface.BoxShadow[1].Spread);
            Key(PhysicalKey.ArrowRight);
            Assert.Equal(62, drafts[^1].Quality);
            Assert.Equal("62", quality.Text);
            AssertProgress(.05);

            window.FocusManager.ClearFocus();
            var start = Center(surface);
            var finish = start + new Vector((slider.Bounds.Width - thumb.Bounds.Width) / 2, 0);
            window.MouseMove(start);
            Update();
            Assert.Equal(3, surface.BoxShadow[1].Spread);
            Assert.Equal(Color.Parse("#142878E5"), surface.BoxShadow[1].Color);
            window.MouseDown(start, MouseButton.Left);
            Update();
            Assert.Equal(4, surface.BoxShadow[1].Spread);
            window.MouseMove(finish, RawInputModifiers.LeftMouseButton);
            window.MouseUp(finish, MouseButton.Left);
            Update();
            Assert.Equal(82, drafts[^1].Quality);
            Assert.Equal("82", quality.Text);
            AssertProgress(.55);
            Assert.Equal(8, drafts.Count);

            quality.Focus(NavigationMethod.Tab);
            Type(quality, "92");
            slider.Focus(NavigationMethod.Tab);
            Update();
            CheckSlider(96, () => Key(PhysicalKey.PageUp));
            CheckSlider(92, () => Key(PhysicalKey.PageDown));
            CheckSlider(100, () => Key(PhysicalKey.End));
            CheckSlider(100, () => Key(PhysicalKey.PageUp));
            CheckSlider(96, () => Key(PhysicalKey.PageDown));
            CheckSlider(60, () => Key(PhysicalKey.Home));
            CheckSlider(60, () => Key(PhysicalKey.PageDown));
            CheckSlider(61, () => Key(PhysicalKey.ArrowRight));
            CheckSlider(60, () => Key(PhysicalKey.ArrowLeft));
            window.FocusManager.ClearFocus();
            CheckSlider(70, () => ClickRail(.25));
            CheckSlider(74, () => Key(PhysicalKey.PageUp));
            CheckSlider(90, () => ClickRail(.75));
            CheckSlider(86, () => Key(PhysicalKey.PageDown));

            void ClickRail(double fraction)
            {
                var point = slider.TranslatePoint(
                    new Point(thumb.Bounds.Width / 2 + fraction * (slider.Bounds.Width - thumb.Bounds.Width), slider.Bounds.Height / 2 - 1),
                    window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Update();
            }

            void CheckSlider(int expected, Action input)
            {
                var previous = slider.Value;
                var draftCount = drafts.Count;
                input();
                Assert.True(slider.IsFocused);
                Assert.Equal(expected, slider.Value);
                Assert.Equal(expected, view.Quality.Number.Value);
                Assert.Equal(expected, drafts[^1].Quality);
                Assert.Equal(draftCount + (expected == previous ? 0 : 1), drafts.Count);
                AssertProgress((expected - 60) / 40d);
            }

            void AssertProgress(double fraction)
            {
                var stops = Assert.IsType<LinearGradientBrush>(rail.Background).GradientStops;
                Assert.Equal(fraction, stops[1].Offset, 6);
                Assert.Equal(fraction, stops[2].Offset, 6);
            }
        }
        finally { window.Close(); }

        T Id<T>(string name) where T : Control =>
            view.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == name);
        static TextBox Editor(NumericUpDown field) => Assert.Single(field.GetVisualDescendants().OfType<TextBox>());
        Point Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        void Type(TextBox editor, string input)
        {
            editor.SelectAll();
            window.KeyTextInput(input);
            Update();
        }
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void DesktopExport_OptionCardsKeepOriginalFocusAndCommitOnlyOnce()
    {
        using var view = new DesktopExportControls();
        var state = State("default");
        var edits = new List<WMExportDraft>();
        var destinations = new List<WMExportDestinationKind>();
        view.DraftChanged += draft =>
        {
            edits.Add(draft);
            state = state with { ExportTool = state.ExportTool with { Draft = draft } };
            view.Present(state, true, false);
        };
        view.DestinationRequested += destinations.Add;
        view.Present(state, true, false);
        var window = new Window { Width = 340, Height = 840, Content = view };
        window.Show();
        window.UpdateLayout();
        try
        {
            var jpeg = Button("JPEG");
            var png = Button("PNG 16");
            var tiff = Button("TIFF 16");
            var size = Button("1920");
            var directory = Button("选择位置");
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");

            jpeg.Focus(NavigationMethod.Tab);
            Check(jpeg, "#9E1769E0", 1);
            window.MouseMove(Center(jpeg));
            Check(jpeg, "#571769E0", 1);
            Assert.Empty(edits);
            window.MouseMove(new Point(4, 5));

            png.Focus(NavigationMethod.Tab);
            Check(png, "#571769E0", 1);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Check(png, "#571769E0", 1);
            Assert.Empty(edits);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(WMExportFormat.Png16, Assert.Single(edits).Format);
            Check(png, "#9E1769E0", 1);
            Assert.False(view.Quality.IsEffectivelyVisible);

            var disabledFrame = Assert.IsType<Border>(tiff.Parent);
            Assert.False(tiff.IsEnabled);
            Assert.Equal(.45, disabledFrame.Opacity);
            Assert.Equal("当前设备不支持 16 位 TIFF", ToolTip.GetTip(disabledFrame));
            Assert.True(RenderOptions.GetRequiresFullOpacityHandling(disabledFrame));
            window.MouseDown(Center(tiff), MouseButton.Left);
            window.MouseUp(Center(tiff), MouseButton.Left);
            Assert.Single(edits);

            size.Focus(NavigationMethod.Tab);
            Assert.Contains(":focus-visible", size.Classes);
            Assert.Equal(Color.Parse("#9EFFFFFF"), Assert.IsAssignableFrom<ISolidColorBrush>(Surface(size).Background).Color);
            Check(size, null, 0);
            var sizePoint = Center(size);
            window.MouseDown(sizePoint, MouseButton.Left);
            Check(size, null, 0);
            Assert.Single(edits);
            window.MouseUp(sizePoint, MouseButton.Left);
            Assert.Equal(2, edits.Count);
            Assert.Equal(1920, edits[^1].MaximumLongEdge);

            scroll.ScrollToEnd();
            window.UpdateLayout();
            window.MouseMove(new Point(4, 5));
            directory.Focus(NavigationMethod.Tab);
            Assert.Contains(":focus-visible", directory.Classes);
            Check(directory, "#471769E0", 1);
            var directoryPoint = Center(directory);
            window.MouseDown(directoryPoint, MouseButton.Left);
            Check(directory, "#471769E0", 1);
            Assert.Empty(destinations);
            window.MouseUp(directoryPoint, MouseButton.Left);
            Assert.Equal(WMExportDestinationKind.SystemPicker, Assert.Single(destinations));
            Assert.Equal(2, edits.Count);
        }
        finally { window.Close(); }

        Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        Point Center(Button button) => button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        ContentPresenter Surface(Button button) => Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
        void Check(Button button, string? border, double thickness)
        {
            Assert.Null(button.FocusAdorner);
            var surface = Surface(button);
            Assert.Equal(new Thickness(thickness), surface.BorderThickness);
            if (border is not null)
                Assert.Equal(Color.Parse(border), Assert.IsAssignableFrom<ISolidColorBrush>(surface.BorderBrush).Color);
            Assert.Equal(1, button.Opacity);
        }
    }

    [AvaloniaTheory]
    [InlineData(310, 108, 86)]
    [InlineData(340, 123, 59)]
    public void DesktopExport_DestinationIconsMatchOriginalGridAlignment(int width, double cardWidth, double cardHeight)
    {
        using var view = new DesktopExportControls();
        var state = State("default");
        view.Present(state, true, true);
        var window = new Window { Width = width, Height = 820, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var defaults = Destination("默认目录");
            var picker = Destination("选择位置");
            Verify(defaults, selected: true);
            Verify(picker, selected: false);

            var draft = state.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker };
            view.Present(state with { ExportTool = state.ExportTool with { Draft = draft } }, true, true);
            window.UpdateLayout();
            Verify(defaults, selected: false);
            Verify(picker, selected: true);

            Button Destination(string name) => view.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == name);

            void Verify(Button button, bool selected)
            {
                Assert.Equal(new Size(cardWidth, cardHeight), button.Bounds.Size);
                var content = Assert.IsType<Grid>(button.Content);
                var icon = Assert.IsType<PhosphorIcon>(content.Children[0]);
                Assert.Equal(new Size(24, 24), icon.Bounds.Size);
                Assert.Equal(new Point(10, (cardHeight - 24) / 2), icon.TranslatePoint(default, button));
                var check = Assert.IsType<Border>(content.Children[2]);
                Assert.Equal(selected, check.IsEffectivelyVisible);
                if (!selected) return;
                Assert.Equal(new Size(17, 17), check.Bounds.Size);
                Assert.Equal(new Point(cardWidth - 28, (cardHeight - 17) / 2), check.TranslatePoint(default, button));
                var checkIcon = Assert.IsType<PhosphorIcon>(check.Child);
                Assert.Equal(new Size(11, 11), checkIcon.Bounds.Size);
                Assert.Equal(new Point(3, 3), checkIcon.TranslatePoint(default, check));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(310, 95, 123)]
    [InlineData(340, 105, 133)]
    public void DesktopExport_FormatCaptionGlyphsMatchOriginalRows(int width, int titleRow, int descriptionRow)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var view = new DesktopExportControls();
        view.Present(State("default"), true, true);
        var window = new Window { Width = width, Height = 820, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var options = view.GetVisualDescendants().OfType<Button>().Where(button =>
                AutomationProperties.GetName(button) is "PNG 16" or "TIFF 16").ToArray();
            Assert.Equal(2, options.Length);
            using var frame = new RenderTargetBitmap(new PixelSize(width * 2, 1640), new Vector(192, 192));
            frame.Render(view);
            using var png = new MemoryStream();
            frame.Save(png);
            using var pixels = SKBitmap.Decode(png.ToArray());

            // The first ink rows are measured relative to each WebView2 card at 200% DPI.
            foreach (var button in options)
            {
                Assert.Equal(titleRow, FirstInkRow(button, titleRow));
                Assert.Equal(descriptionRow, FirstInkRow(button, descriptionRow));
            }

            int FirstInkRow(Button button, int expectedRow)
            {
                var origin = button.TranslatePoint(default, view)!.Value;
                var left = (int)Math.Round(origin.X * 2);
                var top = (int)Math.Round(origin.Y * 2);
                var right = left + (int)(button.Bounds.Width * 2) - 18;
                for (var offset = expectedRow - 4; offset <= expectedRow + 4; offset++)
                {
                    var ink = 0;
                    for (var x = left + 20; x < right; x++)
                    {
                        var color = pixels.GetPixel(x, top + offset);
                        if (color is { Red: < 170, Green: < 177, Blue: < 192 } && ++ink >= 2)
                            return offset;
                    }
                }
                throw new InvalidOperationException($"{AutomationProperties.GetName(button)} at {origin} had no visible ink near {expectedRow}.");
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopExport_PrimaryActionMatchesOriginalKeyboardAndPointerStates()
    {
        using var view = new DesktopExportControls();
        var state = State("default");
        var requests = new List<bool>();
        view.RunOrCancelRequested += () => requests.Add(view.IsShowingCancel);
        view.Present(state, true, true);
        var window = new Window { Width = 340, Height = 480, Content = view };
        window.Show();
        try
        {
            var run = view.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "导出选中图片");
            var caption = Assert.Single(((Grid)run.Content!).Children.OfType<TextBlock>());
            var frame = Assert.IsType<Border>(run.Parent);
            var presenter = Assert.Single(run.GetVisualDescendants().OfType<ContentPresenter>());
            var lift = Assert.IsType<TranslateTransform>(frame.RenderTransform);
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");

            foreach (var cancel in new[] { false, true })
            {
                var initialRequests = requests.Count;
                var baseColor = cancel ? "#263448" : "#1769E0";
                var focusColor = cancel ? baseColor : "#0E57C5";
                window.MouseMove(new Point(4, 5));
                window.FocusManager!.ClearFocus();
                view.Present(state with { ExportTool = state.ExportTool with { IsBusy = cancel } }, true, true);
                scroll.ScrollToEnd();
                window.UpdateLayout();
                Assert.Equal(cancel ? "取消导出" : "导出 1 张照片", caption.Text);
                CheckStyle(baseColor, 0, cancel ? 0 : 9);

                run.Focus(NavigationMethod.Tab);
                Assert.Contains(":focus-visible", run.Classes);
                CheckStyle(focusColor, -1, cancel ? 0 : 11);
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                CheckStyle(focusColor, 0, cancel ? 0 : 11);
                Assert.Equal(initialRequests, requests.Count);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                CheckStyle(focusColor, -1, cancel ? 0 : 11);
                Assert.Equal(initialRequests + 1, requests.Count);

                window.FocusManager.ClearFocus();
                var point = Center();
                window.MouseMove(point);
                CheckStyle("#0E57C5", -1, 11);
                window.MouseDown(point, MouseButton.Left);
                CheckStyle("#0E57C5", 0, 11);
                Assert.Equal(initialRequests + 1, requests.Count);
                window.MouseUp(point, MouseButton.Left);
                CheckStyle("#0E57C5", -1, 11);
                Assert.Equal(initialRequests + 2, requests.Count);
            }

            view.Present(state with { HasTransientEdits = true }, true, true);
            Assert.False(run.IsEnabled);
            Assert.Equal(.42, frame.Opacity);
            Assert.True(RenderOptions.GetRequiresFullOpacityHandling(frame));
            CheckStyle("#1769E0", 0, 0);
            var disabledPoint = Center();
            window.MouseDown(disabledPoint, MouseButton.Left);
            window.MouseUp(disabledPoint, MouseButton.Left);
            run.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.Equal(new[] { false, false, true, true }, requests);

            Point Center() => run.TranslatePoint(new Point(run.Bounds.Width / 2, run.Bounds.Height / 2), window)!.Value;

            void CheckStyle(string color, double offset, double shadowOffset)
            {
                Assert.Equal(Color.Parse(color), Assert.IsAssignableFrom<ISolidColorBrush>(frame.Background).Color);
                Assert.Equal(offset, lift.Y);
                Assert.Equal(shadowOffset, frame.BoxShadow.Count == 0 ? 0 : frame.BoxShadow[0].OffsetY);
                Assert.Null(run.FocusAdorner);
                Assert.Equal(default, presenter.BorderThickness);
                Assert.Equal(1, run.Opacity);
                Assert.Equal(run.Bounds.Height / 2, caption.TranslatePoint(new Point(0, caption.Bounds.Height / 2), run)!.Value.Y, 6);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopExport_HoverUsesOriginalBordersBackgroundsAndButtonLiftWithoutChangingTheDraft()
    {
        using var view = new DesktopExportControls(); var state = State("default"); var edits = 0; view.DraftChanged += _ => edits++;
        view.Present(state, true, true); var window = new Window { Width = 420, Height = 1000, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
            void Hover(Button button) => window.MouseMove(button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value);
            var png = Button("PNG 16"); Hover(png);
            Assert.True(png.IsPointerOver); Assert.Equal(Color.Parse("#571769E0"), ((ISolidColorBrush)png.BorderBrush!).Color);
            Assert.Equal(-1, ((TranslateTransform)((Border)png.Parent!).RenderTransform!).Y);
            var jpeg = Button("JPEG"); Hover(jpeg); Assert.Equal(Color.Parse("#9E1769E0"), ((ISolidColorBrush)jpeg.BorderBrush!).Color);
            Assert.Equal(0, ((TranslateTransform)((Border)png.Parent!).RenderTransform!).Y);
            var size = Button("1920"); Hover(size); Assert.Equal(Color.Parse("#9EFFFFFF"), ((ISolidColorBrush)size.Background!).Color);
            Hover(Button("原尺寸")); Assert.Equal(Colors.Transparent, ((ISolidColorBrush)size.Background!).Color);
            var destination = Button("选择位置"); Hover(destination); Assert.Equal(Color.Parse("#471769E0"), ((ISolidColorBrush)destination.BorderBrush!).Color);
            var run = Button("导出选中图片"); Hover(run); Assert.Equal(Color.Parse("#0E57C5"), ((ISolidColorBrush)run.Background!).Color);
            var frame = Assert.IsType<Border>(run.Parent); Assert.Equal(-1, ((TranslateTransform)frame.RenderTransform!).Y); Assert.Equal(11, frame.BoxShadow[0].OffsetY);
            window.MouseMove(new Point(-10, -10)); Assert.Equal(Color.Parse("#1769E0"), ((ISolidColorBrush)run.Background!).Color); Assert.Equal(0, ((TranslateTransform)frame.RenderTransform!).Y);
            Assert.Equal(0, edits); Assert.Equal(WMExportDraft.Default, state.ExportTool.Draft);
            view.Present(state with { HasTransientEdits = true }, true, false); Hover(png); Assert.True(png.IsEnabled);
            Assert.False(Button("TIFF 16").IsEnabled); Assert.False(run.IsEnabled); Hover(run); Assert.Equal(0, ((TranslateTransform)frame.RenderTransform!).Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("default-340-1000")]
    [InlineData("default-340-820")]
    [InlineData("default-310-740")]
    [InlineData("custom-340-820")]
    [InlineData("png-340-820")]
    [InlineData("directory-340-820")]
    [InlineData("busy-340-820")]
    [InlineData("results-340-820")]
    [InlineData("pending-340-820")]
    [InlineData("default-420-1000")]
    [InlineData("scrolled-340-820")]
    [InlineData("scrolled-310-600")]
    public async Task DesktopExport_MatchesTheActualOriginalBrowserGeometry(string name)
    {
        using var stream = typeof(DesktopExportBrowserGeometryTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopExportBrowserBaseline.json")!;
        using var baseline = await JsonDocument.ParseAsync(stream);
        var sample = baseline.RootElement.GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
        using var view = new DesktopExportControls(); view.Present(State(sample.GetProperty("scenario").GetString()!), true, true);
        var window = new Window { Width = sample.GetProperty("width").GetInt32(), Height = sample.GetProperty("height").GetInt32(), Content = view }; window.Show(); window.UpdateLayout();
        await Task.Delay(30); window.UpdateLayout();
        var primaryScroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
        if (sample.GetProperty("scenario").GetString() == "scrolled")
        {
            primaryScroll.Offset = new Vector(0, primaryScroll.Extent.Height - primaryScroll.Viewport.Height);
            window.UpdateLayout(); await Task.Delay(20); window.UpdateLayout();
        }
        try
        {
            var failures = new List<string>(); var actual = new Dictionary<string, Rect[]>();
            void Compare(string selector, IEnumerable<Control> controls)
            {
                var rects = controls.Select(control => new Rect(control.TranslatePoint(default, view)!.Value, control.Bounds.Size)).ToArray(); actual[selector] = rects;
                var expected = sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if (expected.Length != rects.Length) { failures.Add($"{selector}: expected {expected.Length} elements, actual {rects.Length}"); return; }
                for (var i = 0; i < rects.Length; i++)
                {
                    var e = expected[i]; var a = rects[i];
                    foreach (var (axis, value) in new[] { ("x", a.X), ("y", a.Y), ("width", a.Width), ("height", a.Height) })
                        if (Math.Abs(value - e.GetProperty(axis).GetDouble()) > .6) failures.Add($"{selector}[{i}].{axis}: expected {e.GetProperty(axis)}, actual {value:F3}");
                }
            }
            Control Id(string id) => view.GetVisualDescendants().OfType<Control>().Single(control => AutomationProperties.GetAutomationId(control) == id);
            Button Button(string label) => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == label);
            Compare(".export-block-heading", [Id("desktop-export-heading")]);
            Compare(".ghost-button", [Button("关闭导出设置")]);
            Compare(".pending-export-note", Id("desktop-export-pending").IsVisible ? [Id("desktop-export-pending")] : []);
            Compare(".wm-export-panel", [Id("desktop-export-panel")]);
            Compare(".wm-export-overview", [Id("desktop-export-overview")]);
            Compare(".wm-export-section", new[] { "文件格式", "图片质量", "输出尺寸", "保存位置" }.Select(title => Id("desktop-export-" + title)).Where(control => control.IsVisible));
            Compare(".wm-export-choice", new[] { "JPEG", "PNG 16", "TIFF 16" }.Select(Button));
            Compare(".wm-export-choice-mark", new[] { "JPG", "PNG", "TIF" }.Select(mark => view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == mark).Parent!).Cast<Control>());
            Compare(".wm-export-resolution", new[] { "原尺寸", "1920", "3840", "自定义" }.Select(Button));
            Compare(".wm-export-destination", new[] { "默认目录", "选择位置" }.Select(Button));
            Compare(".wm-export-number-input", view.CustomSize.IsEffectivelyVisible ? [Id("desktop-export-custom-number")] : []);
            Compare(".wm-export-selected-directory", Id("desktop-export-directory").IsVisible ? [Id("desktop-export-directory")] : []);
            Compare(".wm-retry", view.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button)?.StartsWith("仅重试失败的", StringComparison.Ordinal) == true));
            Compare(".wm-export-progress", Id("desktop-export-progress").IsVisible ? [Id("desktop-export-progress")] : []);
            Compare(".wm-export-results li", view.GetVisualDescendants().OfType<Control>().Where(control => AutomationProperties.GetAutomationId(control)?.StartsWith("desktop-export-result-", StringComparison.Ordinal) == true));
            Compare(".wm-export-actions", [Id("desktop-export-actions")]);
            Compare(".wm-export-run", [Button(name.StartsWith("busy", StringComparison.Ordinal) ? "取消导出" : "导出选中图片")]);
            var panel = Assert.IsType<Border>(Id("desktop-export-panel")); Assert.Equal(20, panel.CornerRadius.TopLeft); Assert.Equal(new Thickness(1), panel.BorderThickness);
            var scroll = Assert.IsType<ScrollViewer>(Id("desktop-export-scroll"));
            Assert.InRange(Math.Abs(scroll.Offset.Y - sample.GetProperty("scroll").GetProperty("offset").GetDouble()), 0, .6);
            Assert.InRange(Math.Abs(scroll.Viewport.Width - sample.GetProperty("scroll").GetProperty("width").GetDouble()), 0, .6);
            var output = Path.Combine(FindRepository(), "artifacts/test-results/native-export-geometry-" + name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, JsonSerializer.Serialize(new { name, actual, failures, viewport = scroll.Viewport, extent = scroll.Extent }, new JsonSerializerOptions { WriteIndented = true }));
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }
        finally { window.Close(); }
    }

    internal static WMWorkspaceState State(string scenario)
    {
        var results = scenario == "results" ? new[] { new WMExportItemResult("one", WMExportItemStatus.Succeeded, null, "one.jpg", "saved", null), new WMExportItemResult("two", WMExportItemStatus.Failed, null, "two.jpg", null, "磁盘已满") } : [];
        var media = new WMWorkspaceMedia { Id = "fixture", DisplayName = "fixture.jpg", OriginalReference = "fixture.jpg", Artifact = new WMImageArtifact { Id = "fixture", FilePath = "fixture.jpg" } };
        return new WMWorkspaceState
        {
            HasTransientEdits = scenario == "pending",
            ActiveJob = WMWorkspaceJobState.Idle with { Progress = scenario == "busy" ? 40 : 0 },
            Media = scenario == "results" ? [media with { Id = "one" }, media with { Id = "two", IsSelected = false }] : [media],
            ExportTool = new WMExportToolState(WMExportDraft.Default with { Format = scenario == "png" ? WMExportFormat.Png16 : WMExportFormat.Jpeg8, MaximumLongEdge = scenario == "custom" ? -1 : null,
                Destination = scenario == "directory" ? WMExportDestinationKind.SystemPicker : WMExportDestinationKind.PlatformDefault, DestinationDirectory = scenario == "directory" ? "C:/Synthetic/Export" : null }, results, scenario == "busy")
        };
    }
    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Watermark.Avalonia.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException();
    }
}
