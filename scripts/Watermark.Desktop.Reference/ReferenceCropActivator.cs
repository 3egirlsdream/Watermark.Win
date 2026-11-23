using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Watermark.Razor.Workspace.Components;

namespace OriginalReference;

public sealed class ReferenceCropState { public bool Expanded; }

/// <summary>Initializes the original component's open state in this SSR-only fixture.</summary>
public sealed class ReferenceCropActivator(IServiceProvider services, ReferenceCropState state) : IComponentActivator
{
    public IComponent CreateInstance([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type componentType)
    {
        var component = (IComponent)ActivatorUtilities.CreateInstance(services,componentType);
        if (component is WMCropControls && state.Expanded)
            (componentType.GetField("straightenOpen",BindingFlags.NonPublic|BindingFlags.Instance) ?? throw new MissingFieldException(componentType.FullName,"straightenOpen")).SetValue(component,true);
        return component;
    }
}
