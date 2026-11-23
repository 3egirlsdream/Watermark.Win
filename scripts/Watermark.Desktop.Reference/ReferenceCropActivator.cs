using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Watermark.Razor.Workspace.Components;

namespace OriginalReference;

public sealed class ReferenceCropState { public bool Expanded; public string? ColorCase; public string? SelectCase; }

/// <summary>Initializes the original component's open state in this SSR-only fixture.</summary>
public sealed class ReferenceCropActivator(IServiceProvider services, ReferenceCropState state) : IComponentActivator
{
    public IComponent CreateInstance([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type componentType)
    {
        var component = (IComponent)ActivatorUtilities.CreateInstance(services,componentType);
        if (componentType.IsGenericType && componentType.GetGenericTypeDefinition()==typeof(Watermark.Razor.Components.Compatibility.WmSelect<>) && state.SelectCase is{} select && !select.StartsWith("closed") && !select.StartsWith("disabled") && !select.StartsWith("readonly") && !select.StartsWith("focus"))
            (componentType.GetField("open",BindingFlags.NonPublic|BindingFlags.Instance)??throw new MissingFieldException(componentType.FullName,"open")).SetValue(component,true);
        if (component is WMCropControls && state.Expanded)
            (componentType.GetField("straightenOpen",BindingFlags.NonPublic|BindingFlags.Instance) ?? throw new MissingFieldException(componentType.FullName,"straightenOpen")).SetValue(component,true);
        if(component is Watermark.Razor.Components.Desktop.WMDesktopModeInspector && state.ColorCase is{} name)
        {
            void Set(string property,string value){var p=componentType.GetProperty(property,BindingFlags.NonPublic|BindingFlags.Instance)??throw new MissingMemberException(componentType.FullName,property);p.SetValue(component,value.Length==0?null:Enum.Parse(Nullable.GetUnderlyingType(p.PropertyType)??p.PropertyType,value));}
            Set("ActiveColorSection",Watermark.Avalonia.Tests.DesktopColorInspectorSamples.Section(name));Set("SelectedCurveChannel",Watermark.Avalonia.Tests.DesktopColorInspectorSamples.Channel(name));Set("SelectedBand",name.StartsWith("hslblue")?"Blue":"Red");
        }
        return component;
    }
}
