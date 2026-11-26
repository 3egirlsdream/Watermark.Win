using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

/// <summary>Inspect the same designer state in either its standalone or embedded host.</summary>
internal static class NativeDesignerTestAccess
{
    private static object Target(object context) => context is MainWindow window ? window.Designer : context;
    public static object Field(object context, string name)
    {
        var target = Target(context);
        return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    }
    public static void SetField(object context, string name, object value)
    {
        var target = Target(context);
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }

    public static void OpenFullProperties(Control designer)
    {
        Dispatcher.UIThread.RunJobs();
        var button = Assert.Single(designer.GetVisualDescendants().OfType<Button>(), control =>
            control.IsEffectivelyVisible &&
            AutomationProperties.GetAutomationId(control)?.EndsWith("-properties-toggle", StringComparison.Ordinal) == true);
        if (AutomationProperties.GetName(button)?.EndsWith("显示基础属性", StringComparison.Ordinal) == true)
            return;

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
