using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

/// <summary>Inspect the same designer state in either its standalone or embedded host.</summary>
internal static class NativeDesignerTestAccess
{
    private static readonly ConditionalWeakTable<DesktopTemplateDesigner, WMNativeDesignerSession> LegacySessions = new();
    private static readonly FieldInfo SessionSceneField = typeof(WMNativeDesignerSession)
        .GetField("scene", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static object Target(object context) => context is MainWindow window ? window.Designer : context;

    public static void OpenWorkspaceInstanceDesigner(PhotoWorkspaceWindow window)
    {
        var menu = (ContextMenu)Field(window, "moreMenu");
        var workspace = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == "工作台");
        var designer = Assert.Single(workspace.Items.OfType<MenuItem>(), item => item.Header as string == "单独打开当前模板编辑器");
        designer.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    public static MainWindow LegacyLayoutWindow(WMCanvas document, double width = 900, double height = 640)
    {
        var window = new MainWindow(document) { MinWidth = 900, Width = width, Height = height };
        SetLegacyLayout(window, document);
        return window;
    }

    public static void SetLegacyLayout(MainWindow window, WMCanvas document)
    {
        var editor = WMTemplateEditorState.Create(document, trackDefaultPrimary: true);
        typeof(DesktopTemplateDesigner).GetMethod("SetEditor", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window.Designer, [editor]);
    }

    public static object Field(object context, string name)
    {
        var target = Target(context);
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field is not null)
            return field.GetValue(target)!;

        // Bridge legacy tests onto the redesigned ComponentDesignHost / WMComponentDesignEngine.
        if (target is DesktopTemplateDesigner designer)
        {
            if (name == "renderTask")
            {
                Dispatcher.UIThread.RunJobs();
                var host = (ComponentDesignHost)Field(designer, "designHost");
                return WaitAndPumpAsync(host);
            }

            if (name == "renderer")
            {
                return LegacySessions.GetValue(designer, static d =>
                {
                    var session = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
                    SessionSceneField.SetValue(session, new ComponentEngineSceneAdapter(d));
                    return session;
                });
            }
        }

        throw new InvalidOperationException($"Missing non-public field '{name}' on {target.GetType().Name}.");
    }

    public static void SetField(object context, string name, object value)
    {
        var target = Target(context);
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field is not null)
        {
            field.SetValue(target, value);
            return;
        }
        throw new InvalidOperationException($"Missing non-public field '{name}' on {target.GetType().Name}.");
    }

    public static void OpenFullProperties(Control designer)
    {
        Dispatcher.UIThread.RunJobs();
        var toggle = designer.GetVisualDescendants().OfType<Button>().SingleOrDefault(control =>
            control.IsEffectivelyVisible &&
            AutomationProperties.GetAutomationId(control)?.EndsWith("-properties-toggle", StringComparison.Ordinal) == true);
        if (toggle is null || AutomationProperties.GetName(toggle)?.EndsWith("显示基础属性", StringComparison.Ordinal) == true)
            return;

        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitAndPumpAsync(ComponentDesignHost host)
    {
        await host.WaitForIdleAsync();
        if (Dispatcher.UIThread.CheckAccess())
            Dispatcher.UIThread.RunJobs();
    }

    private sealed class ComponentEngineSceneAdapter(DesktopTemplateDesigner designer) : IWMDesignSceneSession
    {
        private WMComponentDesignEngine Engine => designer.DesignEngine;
        private int flushEncodeCount;

        public WMDesignSceneFrame CurrentFrame => Engine.CurrentFrame
            ?? throw new InvalidOperationException("Design engine has not presented a frame yet.");

        public WMDesignSceneMetricsSnapshot Metrics
        {
            get
            {
                var m = Engine.GetMetrics();
                return new WMDesignSceneMetricsSnapshot(
                    DecodeCount: m.BaseBuildCount,
                    LayoutCount: m.LayoutPassCount,
                    LayerRasterCount: m.NodeRasterCount,
                    CompositeCount: (int)Engine.Revision,
                    EncodeCount: flushEncodeCount,
                    CacheHitCount: m.NodeCacheHitCount,
                    CacheMissCount: m.NodeRasterCount);
            }
        }

        public Task<WMDesignSceneUpdate> UpdateAsync(
            WMCanvas canvas,
            WMTemplateChangeSet changeSet,
            WMDesignSceneQuality quality,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Legacy adapter is read-only for metrics/frame inspection.");

        public async Task<WMDesignRenderResult> FlushAsync(CancellationToken cancellationToken = default)
        {
            var editor = (Watermark.Razor.Workspace.WMTemplateEditorState)Field(designer, "editor");
            var snapshot = Global.ReadConfig(Global.CanvasSerialize(editor.Draft));
            snapshot.Path = editor.Draft.Path;
            snapshot.Exif = editor.Draft.Exif.ToDictionary(pair => pair.Key, pair => new Dictionary<string, string>(pair.Value));
            var preview = await new WatermarkHelper().GenerationDesignPreviewAsync(snapshot, null, cancellationToken);
            Interlocked.Increment(ref flushEncodeCount);
            return preview;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
