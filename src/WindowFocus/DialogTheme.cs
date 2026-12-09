using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace WindowFocus;

internal static class DialogTheme
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    public static void Apply(Window window,bool dark)
    {
        var background=Brush(dark?"#202020":"#FFFFFF");
        var foreground=Brush(dark?"#F2F2F2":"#171717");
        var field=Brush(dark?"#303030":"#F5F5F5");
        var border=Brush(dark?"#656565":"#B4B4B4");
        var hover=Brush(dark?"#414141":"#E5E5E5");
        window.Background=background;
        window.Foreground=foreground;
        window.Resources[SystemColors.WindowBrushKey]=background;
        window.Resources[SystemColors.WindowTextBrushKey]=foreground;
        window.Resources[SystemColors.ControlBrushKey]=field;
        window.Resources[SystemColors.ControlTextBrushKey]=foreground;
        var text=new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(TextBlock.ForegroundProperty,foreground));
        window.Resources[typeof(TextBlock)]=text;
        var input=new Style(typeof(TextBox));
        input.Setters.Add(new Setter(Control.BackgroundProperty,field));
        input.Setters.Add(new Setter(Control.ForegroundProperty,foreground));
        input.Setters.Add(new Setter(Control.BorderBrushProperty,border));
        input.Setters.Add(new Setter(TextBox.CaretBrushProperty,foreground));
        input.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
        var inputTemplate=new ControlTemplate(typeof(TextBox));
        var inputBorder=new FrameworkElementFactory(typeof(Border));
        inputBorder.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        inputBorder.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        inputBorder.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        inputBorder.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
        var scroll=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
        scroll.SetValue(FrameworkElement.MarginProperty,new TemplateBindingExtension(Control.PaddingProperty));
        inputBorder.AppendChild(scroll);
        inputTemplate.VisualTree=inputBorder;
        input.Setters.Add(new Setter(Control.TemplateProperty,inputTemplate));
        var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
        focus.Setters.Add(new Setter(Control.BorderBrushProperty,Brush(dark?"#83BDFF":"#1565C0")));
        input.Triggers.Add(focus);
        window.Resources[typeof(TextBox)]=input;
        var button=new Style(typeof(Button));
        button.Setters.Add(new Setter(Control.BackgroundProperty,field));
        button.Setters.Add(new Setter(Control.ForegroundProperty,foreground));
        button.Setters.Add(new Setter(Control.BorderBrushProperty,border));
        button.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
        var buttonTemplate=new ControlTemplate(typeof(Button));
        var box=new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        box.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        box.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        box.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.MarginProperty,new TemplateBindingExtension(Control.PaddingProperty));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        box.AppendChild(content);
        buttonTemplate.VisualTree=box;
        button.Setters.Add(new Setter(Control.TemplateProperty,buttonTemplate));
        foreach(var property in new[]{UIElement.IsMouseOverProperty,Button.IsPressedProperty})
        {
            var trigger=new Trigger{Property=property,Value=true};
            trigger.Setters.Add(new Setter(Control.BackgroundProperty,hover));
            button.Triggers.Add(trigger);
        }
        var buttonFocus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
        buttonFocus.Setters.Add(new Setter(Control.BorderBrushProperty,Brush(dark?"#83BDFF":"#1565C0")));
        button.Triggers.Add(buttonFocus);
        window.Resources[typeof(Button)]=button;
        window.SourceInitialized+=(_,_)=>{
            int value=dark?1:0;
            var hwnd=new WindowInteropHelper(window).Handle;
            if(DwmSetWindowAttribute(hwnd,20,ref value,sizeof(int))!=0)
                DwmSetWindowAttribute(hwnd,19,ref value,sizeof(int));
        };
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
