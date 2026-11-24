using System.Reflection;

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
}
