using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopToolTipPassThroughTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToolTip_DisablesHitTestingOnTipPopupAndHostAcrossReopens(bool useOverlayLayer)
    {
        var tip = new ToolTip { Content = "这是一条较长的提示文本" };
        var button = new Button { Content = "操作按钮", Width = 140, Height = 40 };
        ToolTip.SetTip(button, tip);
        ToolTip.SetShouldUseOverlayLayer(button, useOverlayLayer);
        ToolTip.SetPlacement(button, PlacementMode.Center);
        ToolTip.SetVerticalOffset(button, 0);

        var window = new Window { Width = 320, Height = 200, Content = button };
        window.Show();
        try
        {
            for (var cycle = 0; cycle < 2; cycle++)
            {
                ToolTip.SetIsOpen(button, true);
                Dispatcher.UIThread.RunJobs();

                Assert.True(ToolTip.GetIsOpen(button));
                Assert.False(tip.IsHitTestVisible);

                var popup = Assert.IsType<Popup>(tip.Parent);
                Assert.False(popup.IsHitTestVisible);

                var host = tip.GetVisualAncestors().OfType<InputElement>()
                    .FirstOrDefault(ancestor => ancestor is PopupRoot or OverlayPopupHost);
                Assert.NotNull(host);
                Assert.False(host!.IsHitTestVisible);

                ToolTip.SetIsOpen(button, false);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            ToolTip.SetIsOpen(button, false);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void StringToolTip_DisablesHitTestingOnGeneratedTipPopupAndOverlayHost()
    {
        var button = new Button { Content = "字符串提示按钮", Width = 140, Height = 40 };
        ToolTip.SetTip(button, "导入参考图自动匹配色彩风格");
        ToolTip.SetShouldUseOverlayLayer(button, true);
        ToolTip.SetPlacement(button, PlacementMode.Center);
        ToolTip.SetVerticalOffset(button, 0);

        var window = new Window { Width = 320, Height = 200, Content = button };
        window.Show();
        try
        {
            ToolTip.SetIsOpen(button, true);
            Dispatcher.UIThread.RunJobs();

            var tip = Assert.Single(window.GetVisualDescendants().OfType<ToolTip>());
            Assert.False(tip.IsHitTestVisible);
            var popup = Assert.IsType<Popup>(tip.Parent);
            Assert.False(popup.IsHitTestVisible);
            var host = Assert.Single(tip.GetVisualAncestors().OfType<OverlayPopupHost>());
            Assert.False(host.IsHitTestVisible);
        }
        finally
        {
            ToolTip.SetIsOpen(button, false);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void OpenToolTipOverControls_DoesNotBlockClickOrScroll()
    {
        var clicks = 0;
        var actionButton = new Button { Content = "目标按钮", Width = 200, Height = 60 };
        actionButton.Click += (_, _) => clicks++;

        var contentStack = new StackPanel { Spacing = 8 };
        contentStack.Children.Add(actionButton);
        for (var i = 0; i < 20; i++)
            contentStack.Children.Add(new Border { Height = 40, Child = new TextBlock { Text = $"Row {i}" } });

        var scrollViewer = new ScrollViewer { Width = 260, Height = 180, Content = contentStack };
        var tip = new ToolTip { Content = "覆盖在按钮和列表上的提示" };
        ToolTip.SetTip(actionButton, tip);
        ToolTip.SetShouldUseOverlayLayer(actionButton, true);
        ToolTip.SetPlacement(actionButton, PlacementMode.Center);
        ToolTip.SetVerticalOffset(actionButton, 0);

        var window = new Window { Width = 320, Height = 240, Content = scrollViewer };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            // Open tooltip directly on top of the button and verify click passes through.
            ToolTip.SetIsOpen(actionButton, true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(ToolTip.GetIsOpen(actionButton));

            var tipOrigin = tip.TranslatePoint(new Point(tip.Bounds.Width / 2, tip.Bounds.Height / 2), window);
            Assert.NotNull(tipOrigin);
            var hit = window.InputHitTest(tipOrigin!.Value);
            Assert.NotNull(hit);
            Assert.DoesNotContain(tip, ((Visual)hit!).GetSelfAndVisualAncestors());

            window.MouseDown(tipOrigin.Value, MouseButton.Left);
            window.MouseUp(tipOrigin.Value, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, clicks);

            // Re-open tooltip and verify mouse wheel scrolls the underlying ScrollViewer and dismisses the tooltip.
            ToolTip.SetIsOpen(actionButton, true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(ToolTip.GetIsOpen(actionButton));

            var offsetBefore = scrollViewer.Offset.Y;
            window.MouseWheel(tipOrigin.Value, new Vector(0, -3));
            Dispatcher.UIThread.RunJobs();

            Assert.True(scrollViewer.Offset.Y > offsetBefore,
                $"Expected ScrollViewer to scroll through open ToolTip, but offset stayed at {scrollViewer.Offset.Y}.");
            Assert.False(ToolTip.GetIsOpen(actionButton));

            // Confirm tooltip can open again cleanly after wheel dismissal.
            ToolTip.SetIsOpen(actionButton, true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(ToolTip.GetIsOpen(actionButton));
        }
        finally
        {
            ToolTip.SetIsOpen(actionButton, false);
            window.Close();
        }
    }
}
