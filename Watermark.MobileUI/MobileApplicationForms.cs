using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.MobileUI;

internal static class MobileApplicationForms
{
    public static Button Action(string name,string label,IBrush? background=null,IBrush? foreground=null)
    {
        var button=MobileVisuals.Button(name,MobileVisuals.Text(label,13.12,foreground??MobileVisuals.Ink,FontWeight.SemiBold));
        button.Classes.Remove("tool");button.Classes.Add("color-action");button.Background=background??Brushes.Transparent;
        button.HorizontalContentAlignment=HorizontalAlignment.Center;return button;
    }
    public static Grid Header(MobilePageNavigator shell,string title,string kicker)
    {
        var row=new Grid{ColumnDefinitions=new("48,*"),ColumnSpacing=12};
        var back=Action("返回上一页","");back.Content=MobileVisuals.Icon("arrow-left",24);back.Width=back.Height=back.MinHeight=48;back.CornerRadius=new(14);back.Background=Brushes.White;back.BorderBrush=MobileVisuals.Divider;back.BorderThickness=new(1);back.Click+=async(_,_)=>await shell.BackAsync();row.Children.Add(back);
        var titles=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};titles.Children.Add(MobileVisuals.Text(kicker,10.24,MobileVisuals.Primary,FontWeight.ExtraBold));titles.Children.Add(MobileVisuals.Text(title,26.4,weight:FontWeight.Bold));Grid.SetColumn(titles,1);row.Children.Add(titles);return row;
    }
    public static Border Card(Control content,double radius=17)=>new(){Child=content,Background=Brushes.White,BorderBrush=MobileVisuals.Divider,BorderThickness=new(1),CornerRadius=new(radius)};
    public static MobileConfirmation Confirm(MobilePageNavigator shell,string title,string message,string yes="确定")=>new(shell,title,message,yes);
    public static void RestoreFocus(Control page,MobilePageNavigator shell,CancellationToken lifetime)=>Dispatcher.UIThread.Post(()=>
    {
        if(lifetime.IsCancellationRequested||TopLevel.GetTopLevel(page) is not{} top||!ReferenceEquals(shell.CurrentPage,page)||shell.Dialogs.Count>0||!page.IsEffectivelyEnabled)return;
        var focused=top.FocusManager?.GetFocusedElement() as Control;
        if(focused is null||!ReferenceEquals(focused,page)&&!focused.GetVisualAncestors().Contains(page))page.Focus();
    },DispatcherPriority.Loaded);
}

internal sealed class MobileConfirmation:IDisposable
{
    private readonly MobileDialog<bool> dialog;
    public Task<bool> Result=>dialog.Result;
    public MobileConfirmation(MobilePageNavigator shell,string title,string message,string yes)
    {
        var body=new StackPanel{Margin=new(22),Spacing=18};body.Children.Add(MobileVisuals.Text(title,18,weight:FontWeight.SemiBold));var copy=MobileVisuals.Text(message,14,MobileVisuals.Muted);copy.TextWrapping=TextWrapping.Wrap;body.Children.Add(copy);
        var actions=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=10};var no=MobileApplicationForms.Action("取消","取消",MobileVisuals.Brush("#EEF1F5"));var confirm=MobileApplicationForms.Action(yes,yes,MobileVisuals.Primary,Brushes.White);no.CornerRadius=confirm.CornerRadius=new(10);actions.Children.Add(no);Grid.SetColumn(confirm,1);actions.Children.Add(confirm);body.Children.Add(actions);
        dialog=shell.Dialogs.Show<bool>(body);no.Click+=(_,_)=>dialog.Close(false);confirm.Click+=(_,_)=>dialog.Close(true);
    }
    public void Dispose()=>dialog.Close(false);
}
