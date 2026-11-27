using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public sealed partial class TextContentEditor
{
    private Border? desktopPreview;
    private Grid? desktopPreviewBody;
    private LinearGradientBrush? previewGradient;
    private RadialGradientBrush? previewGlow;
    private bool previewEmpty;

    private static NativeCssTextBlock DesktopCopy(string value,double size,double height,string color,int weight=400) => new()
    {
        Text=value,FontFamily=DesktopColorTypography.Family,FontSize=size,LineHeight=height,FontWeight=(FontWeight)weight,
        Foreground=Brush(color),VerticalAlignment=VerticalAlignment.Center
    };

    private static void ApplyDesktopInputFont(TextBox input)
    {
        var face = NativeCssFontWeight.SystemTypeface(DesktopColorTypography.Family, FontWeight.Normal);
        input.FontFamily = face.FontFamily;
        input.FontWeight = face.Weight;
        input.SelectionBrush = Brush("#3266D1");
        input.SelectionForegroundBrush = Brushes.White;
    }

    private static Grid DesktopOutlinedControl(Control control)
    {
        var outline = new Border
        {
            Classes = { "focus-outline" },
            Margin = new(-4), CornerRadius = new(10), BorderThickness = new(2),
            BorderBrush = Brush("#61176FD1"), IsHitTestVisible = false
        };
        var frame = new Grid { Children = { control, outline } };
        if (control is Button button)
        {
            // The token outline follows the composition rows and stays inside the scroll view.
            button.FocusAdorner = null;
            outline.IsVisible = false;
            outline.CornerRadius = new(11);
            button.GotFocus += (_, args) => outline.IsVisible = button.IsFocused && args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
            button.LostFocus += (_, _) => outline.IsVisible = false;
        }
        else frame.Classes.Add("text-editor-outlined-input");
        return frame;
    }

    private static void ConfigureDesktopFocusScroll(ScrollViewer scroll)
    {
        scroll.BringIntoViewOnFocusChange = false;
        scroll.GotFocus += (_, args) =>
        {
            if (args.Source is not Control target || target == scroll) return;
            if (args.NavigationMethod is not (NavigationMethod.Tab or NavigationMethod.Directional))
            {
                target.BringIntoView();
                return;
            }

            var viewport = target.GetVisualAncestors().OfType<ScrollContentPresenter>()
                .FirstOrDefault(presenter => ReferenceEquals(presenter.TemplatedParent, scroll));
            if (viewport is null || target.TranslatePoint(default, viewport) is not { } position) return;
            var height = viewport.Bounds.Height;
            // The browser centers a newly focused control only when it extends outside the viewport.
            if (position.Y < 0 || position.Y + target.Bounds.Height > height)
                scroll.Offset = new Vector(scroll.Offset.X, scroll.Offset.Y + position.Y + (target.Bounds.Height - height) / 2);
        };
    }

    private void HandleDesktopChoiceTab(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Tab || (args.KeyModifiers & ~KeyModifiers.Shift) != 0 || args.Source is not Control current)
            return;

        var direction = args.KeyModifiers == KeyModifiers.Shift ? NavigationDirection.Previous : NavigationDirection.Next;
        // The option rows live in an overlay outside the form's visual tab order.
        foreach (var choice in this.GetVisualDescendants().OfType<NativeSelect>())
        {
            if (!choice.TryMoveThroughOpenOptions(current, direction)) continue;
            args.Handled = true;
            break;
        }
    }

    private static void DesktopHeaderCommand(Button button,bool primary)
    {
        var text=DesktopCopy(primary?"完成":"取消",12,18,primary?"#176FD1":"#627085",primary?780:680);
        button.Content=text;button.Height=button.MinHeight=34;button.Padding=new(9,0);button.CornerRadius=new(7);button.BorderThickness=new(0);
        button.Classes.Remove("tool");button.Classes.AddRange(["color-action", "desktop-dialog-button", "text-editor-command"]);
        ToolTip.SetTip(button,null);
        button.Styles.Add(new Style(s=>s.OfType<Button>()){Setters={new Setter(Button.BackgroundProperty,Brushes.Transparent)}});
        button.Styles.Add(new Style(s=>s.OfType<Button>().Class(":pointerover")){Setters={new Setter(Button.BackgroundProperty,Brush("#F0F3F6"))}});
        if(!primary){button.PointerEntered+=(_,_)=>text.Foreground=Brush("#344256");button.PointerExited+=(_,_)=>text.Foreground=Brush("#627085");}
    }

    private static Control DesktopSectionHeading(string name,string detail)
    {
        var row=new Grid{ColumnDefinitions=new("Auto,*")};
        var title=DesktopCopy(name,11,16.5,"#4D5A6C",790);title.LetterSpacing=.44;row.Children.Add(title);
        var note=DesktopCopy(detail,9,13.5,"#9AA4B2");note.HorizontalAlignment=HorizontalAlignment.Right;note.VerticalAlignment=VerticalAlignment.Bottom;Grid.SetColumn(note,1);row.Children.Add(note);return row;
    }

    private Border DesktopPreview()
    {
        var copy = DesktopCopy("", 19, 19 * 1.45, "#FFFFFF", 740);
        copy.TextWrapping = TextWrapping.Wrap;
        copy.LetterSpacing = .19;
        copy.PreserveLastLineAtNaturalHeight = true;
        preview = copy;
        AutomationProperties.SetAutomationId(preview,"text-content-preview-copy");
        previewGradient=new LinearGradientBrush{GradientStops={new GradientStop(Color.Parse("#3B4D61"),0),new GradientStop(Color.Parse("#1A2633"),1)}};
        previewGlow=new RadialGradientBrush{Center=new RelativePoint(.83,.2,RelativeUnit.Relative),GradientOrigin=new RelativePoint(.83,.2,RelativeUnit.Relative),GradientStops={new GradientStop(Color.FromArgb(38,80,145,207),0),new GradientStop(Color.FromArgb(0,80,145,207),.24)}};
        desktopPreviewBody=new Grid{Background=previewGradient};
        desktopPreviewBody.Children.Add(new Border{Background=previewGlow,IsHitTestVisible=false});
        preview.Margin=new(20,46,20,18);preview.VerticalAlignment=VerticalAlignment.Bottom;desktopPreviewBody.Children.Add(preview);
        var tag=DesktopCopy("LIVE PREVIEW",8,12,"#9EFFFFFF");tag.LetterSpacing=.56;
        var label=new Border{Child=tag,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new(11),Padding=new(6,4),BorderThickness=new(1),BorderBrush=Brush("#24FFFFFF"),Background=Brush("#1F000000"),CornerRadius=new(5)};
        AutomationProperties.SetAutomationId(label,"text-content-preview-tag");desktopPreviewBody.Children.Add(label);
        desktopPreviewBody.Children.Add(new Border{BorderThickness=new(1),BorderBrush=Brush("#12FFFFFF"),CornerRadius=new(10),IsHitTestVisible=false});
        desktopPreview=new Border{Child=desktopPreviewBody,CornerRadius=new(10),ClipToBounds=true,MinHeight=112};
        AutomationProperties.SetAutomationId(desktopPreview,"text-content-preview");desktopPreview.SizeChanged+=(_,_)=>UpdateDesktopPreview();return desktopPreview;
    }

    private static string DesktopPreviewDisplayText(string value)
    {
        // The original pre-wrap preview ignores CR and does not draw a new line box after the final LF.
        var text = value.Replace("\r", string.Empty, StringComparison.Ordinal);
        return text.EndsWith('\n') ? text[..^1] : text;
    }

    private void UpdateDesktopPreview()
    {
        if(desktopPreview is null||previewGradient is null||previewGlow is null)return;
        var viewport=TopLevel.GetTopLevel(this)?.ClientSize.Width??Bounds.Width;
        var compact=UseCompactDesktopLayout;
        desktopPreview.MinHeight=compact?104:112;preview.Margin=compact?new(15,42,15,16):new(20,46,20,18);
        preview.FontSize=previewEmpty?13:compact?14:Math.Clamp(viewport*.021,14,19);
        preview.LineHeight=preview.FontSize*1.45;preview.LetterSpacing=preview.FontSize*.01;preview.FontWeight=(FontWeight)(previewEmpty?560:740);
        preview.Foreground=previewEmpty?Brush("#80FFFFFF"):Brushes.White;
        var w=desktopPreview.Bounds.Width;var h=desktopPreview.Bounds.Height;if(w<=0||h<=0)return;
        // CSS 138deg: the line crosses the rectangle's projection onto this direction.
        var dx=Math.Sin(138*Math.PI/180);var dy=-Math.Cos(138*Math.PI/180);var length=w*dx+h*dy;
        previewGradient.StartPoint=new RelativePoint(.5-dx*length/(2*w),.5-dy*length/(2*h),RelativeUnit.Relative);
        previewGradient.EndPoint=new RelativePoint(.5+dx*length/(2*w),.5+dy*length/(2*h),RelativeUnit.Relative);
        var radius=Math.Sqrt(w*w*.83*.83+h*h*.8*.8);
        previewGlow.RadiusX=new RelativeScalar(radius,RelativeUnit.Absolute);previewGlow.RadiusY=new RelativeScalar(radius,RelativeUnit.Absolute);
    }
}
