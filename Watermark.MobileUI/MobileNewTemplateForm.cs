using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Touch presentation of the shared new-poster card and resource lifetime.</summary>
public sealed class MobileNewTemplateForm:NewTemplateForm
{
    public MobileNewTemplateForm(WMNativeTemplateLibraryHost library,IWMPhotoPicker picker)
        :base((options, token) => library.Local.CreateLocalAsync(options with { UseLegacyLayout = true }, token),
            picker, touch:true, scrollBody:false) { MaxWidth=double.PositiveInfinity; }
}
