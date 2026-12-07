using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Watermark.Shared.Models;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateLayoutPanel
{
    private const WMTemplateChangeKind CanvasLayout = WMTemplateChangeKind.Canvas;
    private void BuildCanvas(WMCanvas canvas)
    {
        Section("画布全局布局");
        if (canvas.PosterManifest.Kind != WMTemplateKind.Collage)
            Options("尺寸策略", canvas.CanvasSizing.Mode,
                [new(WMCanvasSizingMode.FollowPrimary, "跟随主图", "image"), new(WMCanvasSizingMode.Fixed, "固定画布", "frame-corners")],
                value =>
                {
                    canvas.CanvasSizing.Mode = value;
                    if (value == WMCanvasSizingMode.FollowPrimary) WMPosterAssetSlots.EnsurePrimary(canvas);
                    WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                }, CanvasLayout | WMTemplateChangeKind.Resource);

        if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed)
        {
            AddDesktopCanvasSizing(canvas);
            if (canvas.PosterManifest.Kind == WMTemplateKind.Collage)
            {
                var currentAspect = WMCollageTemplate.AspectLabel(canvas.CanvasSizing);
                var pills = new global::Avalonia.Controls.WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
                foreach (var preset in new[] { "1:1", "4:3", "3:2", "16:9", "3:4", "2:3", "9:16" })
                {
                    var active = string.Equals(currentAspect, preset, StringComparison.Ordinal);
                    var btn = Command(preset, null, () =>
                    {
                        if (WMAspectRatio.Parse(preset) is not { } ratio) return;
                        Write("修改画布比例", () =>
                        {
                            WMCollageTemplate.SetAspect(canvas.CanvasSizing, ratio);
                            WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                        }, CanvasLayout, refresh: true);
                    });
                    if (active)
                    {
                        btn.Background = StudioTheme.AccentSoft;
                        btn.BorderBrush = StudioTheme.AccentBorder;
                        btn.Foreground = StudioTheme.Accent;
                    }
                    pills.Children.Add(btn);
                }
                AddField(pills, "比例预设");
            }
            else
            {
                Select("比例预设", "", new[] { ("", "选择比例"), ("1:1", "1:1"), ("3:2", "3:2"), ("4:3", "4:3"),
                    ("16:9", "16:9"), ("2:3", "2:3"), ("9:16", "9:16") }, value =>
                    {
                        if (WMAspectRatio.Parse(value) is not { } ratio) return;
                        canvas.CanvasSizing.SetRatio(ratio.Width, ratio.Height);
                        WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                    }, CanvasLayout);
            }
        }

        if (canvas.PosterManifest.Kind == WMTemplateKind.Collage) return;
        if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary && PrimarySourceSize() is { Width: > 0, Height: > 0 } source)
            AddField(new TextBlock { Text = $"当前主图 {source.Width} × {source.Height} 像素", FontSize = 11, Foreground = StudioTheme.InkSecondary }, "当前主图尺寸");

        if (canvas.HasPrimaryImage)
        {
            Section("画布边距（相对主图短边）");
            ThicknessFields("", canvas.BorderThickness, 0, 50, CanvasLayout);
            Section("边框等宽");
            var current = CurrentContext();
            AddField(new CanvasBorderWidthField(canvas.BorderSameWidth, (label, change) =>
            {
                if (current()) Write(label, () => change(canvas.BorderSameWidth), CanvasLayout);
            }), "边框等宽");
        }

        var frame = canvas.FrameProperties;
        Section("外框布局");
        Toggle("启用外框", frame.Enabled, value => frame.Enabled = value, CanvasLayout);
        if (!frame.Enabled) return;
        var ratioField = CreateCanvasSizingField("外层画幅比例", frame.AspectRatio?.ToString() ?? "", "例如 3:2");
        var validation = new TextBlock
        {
            IsVisible = false, FontSize = 10, Foreground = Brush("#BA3346"), TextWrapping = TextWrapping.Wrap
        };
        ratioField.View.Children.Add(validation);
        inputErrors.Add(validation);
        var previous = ratioField.Input.Text;
        var ratioCurrent = CurrentContext();
        void Commit()
        {
            if (!ratioCurrent()) return;
            var value = ratioField.Input.Text;
            var ratio = WMAspectRatio.Parse(value);
            validation.IsVisible = !string.IsNullOrWhiteSpace(value) && ratio is null;
            if (validation.IsVisible)
            {
                validation.Text = "外框比例请使用正数，例如 3:2。";
                return;
            }
            if (value == previous) return;
            Write("修改外框比例", () =>
            {
                frame.AspectRatio = ratio;
                WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
            }, CanvasLayout);
            previous = value;
        }
        inputCommits.Add(Commit);
        ratioField.Input.LostFocus += (_, _) => Commit();
        ratioField.Input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
            else if (e.Key == Key.Escape) { ratioField.Input.Text = previous; validation.IsVisible = false; }
            else return;
            e.Handled = true;
        };
        AddField(ratioField.View, "外层画幅比例");
        Number("外框留白", frame.BorderPadding, 0, 50, 1, value => frame.BorderPadding = (int)value, CanvasLayout);
    }
}
