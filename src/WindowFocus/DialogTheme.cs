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

    public static bool Message(string title,string detail,bool dark,bool confirm=false)
    {
        var window=new Window{Title=title,Width=480,SizeToContent=SizeToContent.Height,MaxHeight=600,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false,Topmost=true};
        var panel=new StackPanel{Margin=new Thickness(22)};
        panel.Children.Add(new TextBlock{Text=title,FontSize=20,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new ScrollViewer{MaxHeight=380,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)}});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        if(confirm)buttons.Children.Add(new Button{Content="Cancel",IsCancel=true,IsDefault=true,MinWidth=86,Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,0,8,0)});
        var ok=new Button{Content=confirm?"Confirm":"OK",IsDefault=!confirm,MinWidth=86,Padding=new Thickness(12,7,12,7)};
        ok.Click+=(_,_)=>window.DialogResult=true;
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        window.Content=panel;
        Apply(window,dark);
        return window.ShowDialog()==true;
    }

    public static void Apply(Window window,bool dark)
    {
        bool highContrast=SystemParameters.HighContrast;
        var background=highContrast?SystemColors.WindowBrush:Brush(dark?"#202020":"#FFFFFF");
        var foreground=highContrast?SystemColors.WindowTextBrush:Brush(dark?"#F2F2F2":"#171717");
        var field=highContrast?SystemColors.ControlBrush:Brush(dark?"#303030":"#F5F5F5");
        var border=highContrast?SystemColors.WindowTextBrush:Brush(dark?"#656565":"#B4B4B4");
        var hover=highContrast?SystemColors.ControlBrush:Brush(dark?"#414141":"#E5E5E5");
        var accent=highContrast?SystemColors.HighlightBrush:Brush(dark?"#83BDFF":"#1565C0");
        window.Background=background;
        window.Foreground=foreground;
        window.Resources[SystemColors.WindowBrushKey]=background;
        window.Resources[SystemColors.WindowTextBrushKey]=foreground;
        window.Resources[SystemColors.ControlBrushKey]=field;
        window.Resources[SystemColors.ControlTextBrushKey]=foreground;
        window.Resources[SystemColors.HighlightBrushKey]=accent;
        window.Resources[SystemColors.HighlightTextBrushKey]=highContrast?SystemColors.HighlightTextBrush:Brush(dark?"#151515":"#FFFFFF");
        window.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=hover;
        window.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=foreground;
        foreach(var type in new[]{typeof(ListBox),typeof(ListBoxItem),typeof(ComboBox),typeof(ComboBoxItem),typeof(MenuItem),typeof(CheckBox)})
        {
            var control=new Style(type);
            control.Setters.Add(new Setter(Control.ForegroundProperty,foreground));
            control.Setters.Add(new Setter(Control.BackgroundProperty,field));
            control.Setters.Add(new Setter(Control.BorderBrushProperty,border));
            window.Resources[type]=control;
        }
        var text=new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(TextBlock.ForegroundProperty,foreground));
        window.Resources[typeof(TextBlock)]=text;
        var input=new Style(typeof(TextBox));
        input.Setters.Add(new Setter(Control.BackgroundProperty,field));
        input.Setters.Add(new Setter(Control.ForegroundProperty,foreground));
        input.Setters.Add(new Setter(Control.BorderBrushProperty,border));
        input.Setters.Add(new Setter(TextBox.CaretBrushProperty,foreground));
        input.Setters.Add(new Setter(TextBox.SelectionBrushProperty,accent));
        input.Setters.Add(new Setter(TextBox.SelectionOpacityProperty,0.5));
        input.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
        var inputTemplate=new ControlTemplate(typeof(TextBox));
        var inputBorder=new FrameworkElementFactory(typeof(Border));
        inputBorder.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        inputBorder.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        inputBorder.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        inputBorder.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
        var scroll=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
        scroll.SetResourceReference(FrameworkElement.StyleProperty,"WorkspaceScroll");
        scroll.SetValue(Control.BackgroundProperty,Brushes.Transparent);
        scroll.SetValue(FrameworkElement.MarginProperty,new TemplateBindingExtension(Control.PaddingProperty));
        inputBorder.AppendChild(scroll);
        inputTemplate.VisualTree=inputBorder;
        input.Setters.Add(new Setter(Control.TemplateProperty,inputTemplate));
        var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
        focus.Setters.Add(new Setter(Control.BorderBrushProperty,accent));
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
        content.SetValue(ContentPresenter.RecognizesAccessKeyProperty,true);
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
        buttonFocus.Setters.Add(new Setter(Control.BorderBrushProperty,accent));
        button.Triggers.Add(buttonFocus);
        window.Resources[typeof(Button)]=button;
        void Caption()
        {
            if(highContrast)return;
            int value=dark?1:0;
            var hwnd=new WindowInteropHelper(window).Handle;
            if(DwmSetWindowAttribute(hwnd,20,ref value,sizeof(int))!=0)
                DwmSetWindowAttribute(hwnd,19,ref value,sizeof(int));
        }
        if(new WindowInteropHelper(window).Handle==0)window.SourceInitialized+=(_,_)=>Caption();else Caption();
        WorkspaceWindow.ApplyIsolatedTheme(window,dark);
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
