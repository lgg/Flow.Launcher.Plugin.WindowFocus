using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace WindowFocus;

internal static class Editor
{
    public static string[]? Edit(string title,string detail,(string Label,string Value)[] fields)
    {
        var dialog=new Window{Title=title,Width=460,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Topmost=true};
        var panel=new StackPanel{Margin=new Thickness(24)};
        panel.Children.Add(new TextBlock{Text=title,FontSize=22,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,MaxHeight=80,Margin=new Thickness(0,8,0,14)});
        var boxes=new List<TextBox>();
        foreach(var field in fields)
        {
            panel.Children.Add(new TextBlock{Text=field.Label,Margin=new Thickness(0,8,0,5)});
            var input=new TextBox{Text=field.Value,MaxLength=120,Padding=new Thickness(9,7,9,7),Margin=new Thickness(0,0,0,8)};
            boxes.Add(input);panel.Children.Add(input);
        }
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};
        var cancel=new Button{Content="Cancel",IsCancel=true,MinWidth=86,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,8,0)};
        var save=new Button{Content="Save",IsDefault=true,MinWidth=86,Padding=new Thickness(10,6,10,6)};
        save.Click+=(_,_)=>dialog.DialogResult=true;
        buttons.Children.Add(cancel);buttons.Children.Add(save);panel.Children.Add(buttons);
        dialog.Content=panel;
        var owner=Application.Current?.MainWindow;
        if(owner is {IsVisible:true})
        {
            dialog.Owner=owner;
            dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        }
        dialog.ContentRendered+=(_,_)=>{
            if(boxes.Count==0)return;
            Keyboard.Focus(boxes[0]);
            boxes[0].SelectAll();
        };
        return dialog.ShowDialog()==true?boxes.Select(b=>b.Text).ToArray():null;
    }
}
