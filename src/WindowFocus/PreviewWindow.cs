using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;

namespace WindowFocus;

internal static class PreviewWindow
{
    [StructLayout(LayoutKind.Sequential)] private struct ThumbnailProperties
    {
        public uint Flags;
        public Native.Rect Destination,Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width,Height; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination,nint source,out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail,out Size size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail,ref ThumbnailProperties properties);
    public static void ShowPreview(OpenWindow window,bool dark)
    {
        var dialog=new Window{Title=window.Title,Width=760,Height=480,MinWidth=300,MinHeight=200,WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false,Topmost=true};
        var fallback=new TextBlock{Text="Live preview is unavailable for this window. Press Esc to close.",TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(20)};
        dialog.Content=fallback;
        nint thumbnail=0;
        void ReleaseThumbnail()
        {
            if(thumbnail==0)return;
            DwmUnregisterThumbnail(thumbnail);
            thumbnail=0;
        }
        void Update()
        {
            if(thumbnail==0)return;
            if(!WindowIdentity.MatchesHandle(window.Key) || DwmQueryThumbnailSourceSize(thumbnail,out var source)!=0 || source.Width<=0 || source.Height<=0)
            {
                ReleaseThumbnail();
                fallback.Visibility=Visibility.Visible;
                return;
            }
            var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(dialog);
            if(dialog.Content is not FrameworkElement element)return;
            int width=(int)(element.ActualWidth*dpi.DpiScaleX),height=(int)(element.ActualHeight*dpi.DpiScaleY);
            if(width<=0 || height<=0)return;
            double scale=Math.Min(width/(double)source.Width,height/(double)source.Height);
            int w=Math.Max(1,(int)(source.Width*scale)),h=Math.Max(1,(int)(source.Height*scale)),x=(width-w)/2,y=(height-h)/2;
            var p=new ThumbnailProperties{Flags=1|4|8,Destination=new Native.Rect{Left=x,Top=y,Right=x+w,Bottom=y+h},Opacity=255,Visible=true};
            if(DwmUpdateThumbnailProperties(thumbnail,ref p)==0)fallback.Visibility=Visibility.Hidden;
            else { ReleaseThumbnail();fallback.Visibility=Visibility.Visible; }
        }
        dialog.Content=new Grid{Children={fallback}};
        dialog.Loaded+=(_,_)=>{
            if(!WindowIdentity.MatchesHandle(window.Key))return;
            if(DwmRegisterThumbnail(new WindowInteropHelper(dialog).Handle,window.Key.Handle,out thumbnail)==0)Update();
        };
        dialog.SizeChanged+=(_,_)=>Update();
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)dialog.Close();};
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        timer.Tick+=(_,_)=>Update();
        dialog.Loaded+=(_,_)=>timer.Start();
        dialog.Closed+=(_,_)=>{timer.Stop();ReleaseThumbnail();};
        DialogTheme.Apply(dialog,dark);
        dialog.ShowDialog();
    }
}
