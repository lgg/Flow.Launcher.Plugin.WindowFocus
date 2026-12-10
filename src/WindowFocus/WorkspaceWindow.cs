using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowFocus;

internal sealed partial class WorkspaceWindow : Window
{
    private sealed record InventoryRow(OpenWindow? Live,DurableProfile? Profile,string Label,string Status);
    private readonly WorkspaceService service;
    private readonly StaWorker worker;
    private readonly Func<bool> darkTheme;
    private readonly Action changed;
    private WorkspaceInventory data;
    private WorkspaceDraft? draft;
    private WorkspacePreset? selected;
    private Guid? zoneId;
    private string? monitorId;
    private string view="Workspace";
    private readonly Grid body=new();
    private readonly StackPanel left=new(),right=new();
    private readonly Canvas canvas=new();
    private readonly ScrollViewer mapScroll=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly ListBox windows=new(){MinHeight=140,MaxHeight=380};
    private readonly TextBox filter=new(){Margin=new Thickness(0,4,0,4)};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8,4,8,4)};
    private readonly TextBlock heading=new(){FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,4,10,4)};
    private readonly Button cancel=new(){Content="Cancel operation",IsEnabled=false,Margin=new Thickness(4),Padding=new Thickness(8,5,8,5)};
    private readonly Stack<WorkspacePreset> undoEdits=new(),redoEdits=new();
    private readonly List<ColumnDefinition> panels=new();
    private CancellationTokenSource? operation;
    private bool closed,busy,dark,highContrast;
    private bool leftVisible=true,rightVisible=true,showLive;
    private double zoom=1;
    private Point dragStart,panStart;
    private double panX,panY;
    private string inventoryFilter="All",inventorySort="Name";
    private readonly TextBlock inventoryCount=new();
    private string dropMode="Stack";
    private WorkspacePreset? Current=>draft?.Preset??selected;

    public WorkspaceWindow(WorkspaceService service,StaWorker worker,WorkspaceInventory initial,Func<bool> darkTheme,Action changed,Area start,string section)
    {
        this.service=service;this.worker=worker;data=initial;this.darkTheme=darkTheme;this.changed=changed;
        Title="Window Focus — Workspace";Width=1250;Height=810;MinWidth=720;MinHeight=480;
        WindowStartupLocation=WindowStartupLocation.Manual;ShowInTaskbar=true;
        var root=new DockPanel{Margin=new Thickness(10)};Content=root;
        var toolbar=new WrapPanel();DockPanel.SetDock(toolbar,Dock.Top);root.Children.Add(toolbar);
        toolbar.Children.Add(heading);
        foreach(var name in new[]{"Workspace","Presets","Windows","Inbox","Ignored"})
            Add(toolbar,name,()=>{Navigate(name);return Task.CompletedTask;});
        Add(toolbar,"Refresh",()=>Refresh());
        Add(toolbar,"Left panel",()=>{leftVisible=!leftVisible;ResizePanels();return Task.CompletedTask;});
        Add(toolbar,"Properties",()=>{rightVisible=!rightVisible;ResizePanels();return Task.CompletedTask;});
        Add(toolbar,"Zoom −",()=>{zoom=Math.Max(.3,zoom/1.2);RenderMap();return Task.CompletedTask;});
        Add(toolbar,"Live / layout",()=>{showLive=!showLive;RenderMap();status.Text=showLive?"Live window positions (read-only)":"Saved / draft layout";return Task.CompletedTask;});
        Add(toolbar,"Fit",()=>{zoom=1;RenderMap();return Task.CompletedTask;});
        Add(toolbar,"Zoom +",()=>{zoom=Math.Min(5,zoom*1.2);RenderMap();return Task.CompletedTask;});
        cancel.Click+=(_,_)=>operation?.Cancel();toolbar.Children.Add(cancel);
        DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);root.Children.Add(body);
        foreach(var width in new[]{new GridLength(290),new GridLength(5),new GridLength(1,GridUnitType.Star),new GridLength(5),new GridLength(330)})
        {var col=new ColumnDefinition{Width=width};panels.Add(col);body.ColumnDefinitions.Add(col);}
        panels[0].MinWidth=210;panels[2].MinWidth=200;panels[4].MinWidth=230;
        var leftScroll=new ScrollViewer{Content=left,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,5,6,0)};
        Grid.SetColumn(leftScroll,0);body.Children.Add(leftScroll);
        var rightScroll=new ScrollViewer{Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(6,5,0,0)};
        Grid.SetColumn(rightScroll,4);body.Children.Add(rightScroll);
        for(int i=1;i<=3;i+=2)
        {
            var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
            Grid.SetColumn(splitter,i);body.Children.Add(splitter);
        }
        mapScroll.PanningMode=PanningMode.Both;
        mapScroll.Content=canvas;Grid.SetColumn(mapScroll,2);body.Children.Add(mapScroll);
        mapScroll.SizeChanged+=(_,_)=>RenderMap();
        windows.PreviewMouseLeftButtonDown+=(_,e)=>dragStart=e.GetPosition(windows);
        windows.PreviewMouseMove+=(_,e)=>{
            if(busy||e.LeftButton!=MouseButtonState.Pressed||windows.SelectedItem is not ListBoxItem {Tag:InventoryRow row})return;
            var point=e.GetPosition(windows);
            if(Math.Abs(point.X-dragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            DragDrop.DoDragDrop(windows,new DataObject("WindowFocus.Inventory",row),DragDropEffects.Move);
        };
        windows.MouseDoubleClick+=async (_,_)=>await Safe(RenameSelected);
        filter.TextChanged+=(_,_)=>RenderInventory();
        AutomationProperties.SetName(filter,"Filter windows");AutomationProperties.SetName(windows,"Window inventory");
        mapScroll.PreviewMouseDown+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Middle)return;
            panStart=e.GetPosition(mapScroll);panX=mapScroll.HorizontalOffset;panY=mapScroll.VerticalOffset;
            mapScroll.CaptureMouse();e.Handled=true;
        };
        mapScroll.PreviewMouseMove+=(_,e)=>{
            if(!mapScroll.IsMouseCaptured)return;
            if(e.MiddleButton!=MouseButtonState.Pressed){mapScroll.ReleaseMouseCapture();return;}
            var delta=e.GetPosition(mapScroll)-panStart;
            mapScroll.ScrollToHorizontalOffset(panX-delta.X);mapScroll.ScrollToVerticalOffset(panY-delta.Y);
            e.Handled=true;
        };
        mapScroll.PreviewMouseUp+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle&&mapScroll.IsMouseCaptured){mapScroll.ReleaseMouseCapture();e.Handled=true;}};
        mapScroll.PreviewMouseWheel+=(_,e)=>{
            if((Keyboard.Modifiers&ModifierKeys.Control)==0)return;
            zoom=Math.Clamp(zoom*(e.Delta>0?1.15:1/1.15),.3,5);RenderMap();e.Handled=true;
        };
        PreviewKeyDown+=async (_,e)=>{
            if((Keyboard.Modifiers&ModifierKeys.Control)!=0&&Keyboard.FocusedElement is not TextBox&&(e.Key is Key.Z or Key.Y))
            {e.Handled=true;await Safe(()=>EditHistory(e.Key==Key.Z));}
        };
        SourceInitialized+=(_,_)=>{
            if(!start.Valid)return;
            var h=new WindowInteropHelper(this).Handle;
            Native.InPhysicalPixels(()=>{
                var center=Geometry.Center(Native.Bounds(h),start);
                Native.Require(Native.SetWindowPos(h,0,center.Left,center.Top,center.Width,center.Height,Native.NoActivate|Native.NoZOrder),"Unable to center Workspace.");
            });
        };
        Activated+=(_,_)=>UpdateTheme();
        SystemParameters.StaticPropertyChanged+=OnSystemThemeChanged;
        Closed+=(_,_)=>{closed=true;operation?.Cancel();SystemParameters.StaticPropertyChanged-=OnSystemThemeChanged;};
        draft=initial.State.Draft;
        selected=draft is not null?initial.State.Presets.FirstOrDefault(p=>p.Id==draft.Preset.Id):
            initial.State.Presets.FirstOrDefault(p=>p.Id==initial.State.ActivePreset)??initial.State.Presets.FirstOrDefault();
        dark=darkTheme();highContrast=SystemParameters.HighContrast;
        DialogTheme.Apply(this,dark);Navigate(section);
    }
    private void OnSystemThemeChanged(object? sender,PropertyChangedEventArgs args)
    {
        if(args.PropertyName==nameof(SystemParameters.HighContrast)&&!closed)Dispatcher.InvokeAsync(UpdateTheme);
    }
    private void UpdateTheme()
    {
        if(closed)return;
        bool next=darkTheme(),contrast=SystemParameters.HighContrast;
        if(next==dark&&contrast==highContrast)return;
        dark=next;highContrast=contrast;DialogTheme.Apply(this,dark);RenderMap();
    }
    public void Navigate(string section)
    {
        view=section;inventoryFilter=section switch{"Inbox"=>"Inbox","Ignored"=>"Ignored","Unnamed"=>"Unnamed",_=>"All"};
        Render();
    }
    public async Task Reopen(string section,Guid? presetId=null,Identity? window=null,WorkspaceInventory? fresh=null)
    {
        await Safe(async ()=>{
            if(fresh is null)await Refresh(false);else {data=fresh;SynchronizeSelection();}
            if(presetId is { } id&&data.State.Presets.FirstOrDefault(p=>p.Id==id) is { } preset)await Select(preset);
            Navigate(section);
            if(window is not null)
                windows.SelectedItem=windows.Items.OfType<ListBoxItem>().FirstOrDefault(i=>i.Tag is InventoryRow row&&row.Live is { } live&&live.Key.SameWindow(window)&&(window.Marker==0||live.Key.Marker==window.Marker));
        });
    }
    public Task CaptureFromFlow()=>Safe(Capture);
    private void ResizePanels()
    {
        panels[0].MinWidth=leftVisible?210:0;panels[0].Width=new GridLength(leftVisible?290:0);
        panels[1].Width=new GridLength(leftVisible?5:0);
        panels[4].MinWidth=rightVisible?230:0;panels[4].Width=new GridLength(rightVisible?330:0);
        panels[3].Width=new GridLength(rightVisible?5:0);
        left.Visibility=leftVisible?Visibility.Visible:Visibility.Collapsed;right.Visibility=rightVisible?Visibility.Visible:Visibility.Collapsed;
    }
    private static void Label(Panel parent,string value,double size=13)=>parent.Children.Add(new TextBlock{Text=value,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,7,2,4)});
    private void Add(Panel parent,string label,Func<Task> action)
    {
        var b=new Button{Content=label,Margin=new Thickness(2),Padding=new Thickness(8,5,8,5),HorizontalContentAlignment=HorizontalAlignment.Center};
        AutomationProperties.SetName(b,label);b.Click+=async (_,_)=>await Safe(action);parent.Children.Add(b);
    }
    private void Choice<T>(Panel panel,string name,IEnumerable<T> choices,T current,Func<T,Task> action)
    {
        Label(panel,name);
        var combo=new ComboBox{ItemsSource=choices.ToArray(),SelectedItem=current,Margin=new Thickness(2,2,2,6)};
        AutomationProperties.SetName(combo,name);
        combo.SelectionChanged+=async (_,_)=>{if(combo.SelectedItem is T next)await Safe(async ()=>{try{await action(next);}catch{Render();throw;}});};
        panel.Children.Add(combo);
    }
    private Task Safe(Func<Task> action)
    {
        if(Dispatcher.CheckAccess())
        {
            if(busy||closed)return Task.CompletedTask;
            if(SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext)
                return SafeCore(action);
        }
        return Dispatcher.InvokeAsync<Task>(()=>SafeCore(action)).Task.Unwrap();
    }
    private async Task SafeCore(Func<Task> action)
    {
        Dispatcher.VerifyAccess();
        if(busy||closed)return;
        busy=true;body.IsEnabled=false;
        using var cts=new CancellationTokenSource();
        operation=cts;cancel.IsEnabled=true;
        try{await action();}
        catch(OperationCanceledException){if(!closed)status.Text="Operation canceled.";}
        catch(Exception ex){if(!closed)status.Text=ex.Message;}
        finally{operation=null;busy=false;if(!closed){body.IsEnabled=true;cancel.IsEnabled=false;}}
    }
    private CancellationToken Token=>operation?.Token??CancellationToken.None;
    private async Task Refresh(bool render=true,bool afterOperation=false)
    {
        if(closed)return;
        data=await worker.RunAsync(service.Read,afterOperation?CancellationToken.None:Token);
        if(closed)return;
        SynchronizeSelection();
        if(render)Render();
    }
    private void SynchronizeSelection()
    {
        draft=data.State.Draft;
        selected=draft is not null?data.State.Presets.FirstOrDefault(p=>p.Id==draft.Preset.Id):data.State.Presets.FirstOrDefault(p=>p.Id==selected?.Id)??data.State.Presets.FirstOrDefault();
    }
    private void Render()
    {
        if(closed)return;
        heading.Text=view+" · Window Focus";left.Children.Clear();Label(left,"Presets",17);
        var presets=new ListBox{MaxHeight=150,MinHeight=48};
        foreach(var preset in data.State.Presets.OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase))
        {
            var item=new ListBoxItem{Content=preset.Name+(preset.Id==data.State.ActivePreset?(preset.Revision!=data.State.ActiveRevision?" · applied older revision":data.State.Partial?" · partial":" · active"):""),Tag=preset};
            presets.Items.Add(item);if(preset.Id==Current?.Id)presets.SelectedItem=item;
        }
        AutomationProperties.SetName(presets,"Saved presets");
        presets.SelectionChanged+=async (_,_)=>{if(presets.SelectedItem is ListBoxItem {Tag:WorkspacePreset p})await Safe(()=>Select(p));};
        left.Children.Add(presets);
        var pa=new WrapPanel();left.Children.Add(pa);
        Add(pa,"New",NewPreset);Add(pa,"Capture",Capture);Add(pa,"Duplicate",Duplicate);Add(pa,"Rename",RenamePreset);
        Add(pa,"Delete",DeletePreset);Add(pa,"Import",Import);Add(pa,"Export",Export);
        Label(left,"Inventory",17);left.Children.Add(filter);left.Children.Add(inventoryCount);
        Choice(left,"Show",new[]{"All","Named","Unnamed","New","Assigned","Unassigned","Unavailable","Needs matching","Restricted","Ignored","Inbox"},inventoryFilter,next=>{inventoryFilter=next;Render();return Task.CompletedTask;});
        Choice(left,"Sort by",new[]{"Name","Application","Monitor","Status"},inventorySort,next=>{inventorySort=next;RenderInventory();return Task.CompletedTask;});
        left.Children.Add(windows);
        var wa=new WrapPanel();left.Children.Add(wa);
        Add(wa,"Rename",RenameSelected);Add(wa,"Focus",FocusSelected);Add(wa,"Assign to zone",AssignSelected);Add(wa,"Bind / rebind",BindSelected);
        Add(wa,"Unbind",UnbindSelected);Add(wa,"Delete profile",DeleteProfile);Add(wa,"Ignore",IgnoreSelected);Add(wa,"Review visible",Acknowledge);
        if(inventoryFilter=="Inbox")Add(wa,"Approve late window",ApproveLate);
        if(inventoryFilter=="Ignored")RenderRules(left);
        RenderInventory();RenderMap();RenderProperties();
        var active=data.State.Presets.FirstOrDefault(p=>p.Id==data.State.ActivePreset);
        status.Text=(draft is not null?"Draft autosaved · no windows moved":selected is not null?"Saved preset · explicit Apply required":"Create or capture a preset")+
            (active is not null?$" · Active: {active.Name}"+(active.Revision!=data.State.ActiveRevision?" (older revision)":data.State.Partial?" (partial)":""):"");
    }
    private void RenderInventory()
    {
        if(closed)return;
        var old=(windows.SelectedItem as ListBoxItem)?.Tag as InventoryRow;
        windows.Items.Clear();var rows=new List<InventoryRow>();var matches=data.Matches().ToDictionary(m=>m.ProfileId);
        var late=inventoryFilter=="Inbox"?WorkspaceService.Suggestions(data).Select(s=>s.Key.RecordKey).ToHashSet():new HashSet<string>();
        foreach(var w in data.Windows)
        {
            var profile=data.Profile(w);
            bool ignored=data.Ignored(w),named=profile is {Details.Alias.Length:>0},assigned=profile is not null&&data.Assigned(profile.Id);
            var states=new List<string>{named?"Named":"Unnamed",assigned?"Assigned":"Unassigned"};
            if(late.Contains(w.Key.RecordKey))states.Add("Late window suggestion");
            if(data.New(w))states.Add("New");if((w.Restricted||w.Key.Started<=0))states.Add("Restricted");if(ignored)states.Add("Ignored");
            if(w.CurrentDesktop!=true)states.Add("Other / unknown desktop");
            bool show=inventoryFilter switch{"Ignored"=>ignored,"Inbox"=>!ignored&&(data.New(w)||!named||late.Contains(w.Key.RecordKey)),"Named"=>!ignored&&named,
                "Unnamed"=>!ignored&&!named,"New"=>!ignored&&data.New(w),"Assigned"=>!ignored&&assigned,"Unassigned"=>!ignored&&!assigned,
                "Restricted"=>!ignored&&(w.Restricted||w.Key.Started<=0),"Unavailable" or "Needs matching"=>false,_=>!ignored};
            if(!show)continue;
            rows.Add(new(w,profile,named?profile!.Details.Alias:w.Title,$"{string.Join(" · ",states)} · {w.App} · M{w.Monitor?.Number.ToString()??"?"} · {w.Title} · {w.Bounds.Width}×{w.Bounds.Height} @ {w.Bounds.Left},{w.Bounds.Top}"+(profile is {Details.Group.Length:>0}?" · "+profile.Details.Group:"")));
        }
        if(inventoryFilter is "All" or "Unavailable" or "Needs matching" or "Inbox")
            foreach(var p in data.State.Profiles.Where(p=>!data.Visible(p)&&(inventoryFilter!="Inbox"||!data.Ignored(p))))
            {
                var count=matches.GetValueOrDefault(p.Id)?.Candidates.Count??0;
                if(inventoryFilter=="Needs matching"&&count==0)continue;
                rows.Add(new(null,p,ProfileLabel(p),(data.Ignored(p)?"Ignored · unavailable":count>0?$"Needs matching · {count} candidate(s)":"Unavailable")+(data.Assigned(p.Id)?" · Assigned":"")));
            }
        foreach(var row in rows.Where(row=>(row.Label+" "+row.Status).Contains(filter.Text,StringComparison.CurrentCultureIgnoreCase)).OrderBy(row=>inventorySort switch{"Application"=>row.Live?.App??"","Monitor"=>row.Live?.Monitor?.Number.ToString("D4")??"9999","Status"=>row.Status,_=>row.Label},StringComparer.CurrentCultureIgnoreCase).ThenBy(row=>row.Label,StringComparer.CurrentCultureIgnoreCase))
        {
            var stack=new StackPanel();
            stack.Children.Add(new TextBlock{Text=row.Label,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold});
            stack.Children.Add(new TextBlock{Text=row.Status,TextWrapping=TextWrapping.Wrap,FontSize=11});
            var item=new ListBoxItem{Content=stack,Tag=row,ToolTip=row.Status};windows.Items.Add(item);
            if(old?.Live is { } oldLive&&row.Live is { } rowLive&&rowLive.Key.SameWindow(oldLive.Key)&&(oldLive.Key.Marker==0||rowLive.Key.Marker==oldLive.Key.Marker)||old?.Live is null&&old?.Profile is { } oldProfile&&row.Profile?.Id==oldProfile.Id)windows.SelectedItem=item;
        }
        inventoryCount.Text=$"{windows.Items.Count} shown · {data.Windows.Count} discovered · {data.Windows.Count(data.Ignored)} ignored";
        AutomationProperties.SetName(windows,$"Window inventory, {windows.Items.Count} results");
    }
    private InventoryRow Row()=>windows.SelectedItem is ListBoxItem {Tag:InventoryRow row}?row:throw new InvalidOperationException("Select a window or profile first.");
    private static string ProfileLabel(DurableProfile p)=>p.Details.Alias.Length>0?p.Details.Alias:"Unnamed profile";
    private string ProfileLabel(Guid id)=>data.Profile(id) is { } p?ProfileLabel(p):"Missing profile";
    private bool Available(Guid id)=>data.Available(id);
    private IReadOnlyList<DisplayReference> MapDisplays()
    {
        var ids=Current?.Layouts.Select(m=>m.MonitorId).ToHashSet()??new HashSet<string>();
        return data.Displays.Concat(data.State.Displays.Where(d=>ids.Contains(d.Id)&&!data.Displays.Any(x=>x.Id==d.Id))).ToArray();
    }
    private Brush Outline(bool active)=>active?SystemColors.HighlightBrush:dark?Brushes.Gray:Brushes.DimGray;
    private Brush Fill(bool active)=>highContrast?SystemColors.ControlBrush:active?(dark?Brushes.DarkSlateBlue:Brushes.AliceBlue):(dark?Brushes.DarkSlateGray:Brushes.WhiteSmoke);
    private void RenderMap()
    {
        if(closed)return;canvas.Children.Clear();var displays=MapDisplays();
        if(displays.Count==0)
        {
            canvas.Width=400;canvas.Height=200;canvas.Children.Add(new TextBlock{Text="No connected displays. Refresh after connecting a display.",TextWrapping=TextWrapping.Wrap,Width=360,Margin=new Thickness(10)});return;
        }
        int minX=displays.Min(d=>d.Bounds.Left),minY=displays.Min(d=>d.Bounds.Top),maxX=displays.Max(d=>d.Bounds.Right),maxY=displays.Max(d=>d.Bounds.Bottom);
        double width=Math.Max(1,maxX-minX),height=Math.Max(1,maxY-minY);
        double scale=Math.Max(.02,Math.Min(Math.Max(200,mapScroll.ActualWidth-30)/width,Math.Max(200,mapScroll.ActualHeight-40)/height))*zoom;
        canvas.Width=width*scale+24;canvas.Height=height*scale+24;
        foreach(var display in displays)
        {
            double x=(display.Bounds.Left-minX)*scale+12,y=(display.Bounds.Top-minY)*scale+12;
            bool offline=!data.Displays.Any(d=>d.Id==display.Id);
            var border=new Border{Width=display.Bounds.Width*scale,Height=display.Bounds.Height*scale,BorderThickness=new Thickness(2),BorderBrush=Outline(monitorId==display.Id),Background=Fill(false),AllowDrop=true};
            Canvas.SetLeft(border,x);Canvas.SetTop(border,y);
            border.MouseLeftButtonDown+=(_,e)=>{monitorId=display.Id;zoneId=null;RenderProperties();e.Handled=true;};
            border.Drop+=async (_,e)=>{if(!showLive&&e.Data.GetData("WindowFocus.Inventory") is InventoryRow row){e.Handled=true;await Safe(()=>DropOnMonitor(display,row));}};
            canvas.Children.Add(border);
            var label=new TextBlock{Text=$"{display.Name} · {display.Bounds.Width}×{display.Bounds.Height}"+(offline?" · offline":""),FontWeight=FontWeights.SemiBold,IsHitTestVisible=false,FontSize=11};
            Canvas.SetLeft(label,x+5);Canvas.SetTop(label,y+3);Panel.SetZIndex(label,1000);canvas.Children.Add(label);
            double wx=x+(display.Work.Left-display.Bounds.Left)*scale,wy=y+(display.Work.Top-display.Bounds.Top)*scale,ww=display.Work.Width*scale,wh=display.Work.Height*scale;
            var layout=showLive?null:Current?.Layouts.FirstOrDefault(m=>m.MonitorId==display.Id);
            if(layout is null)
            {
                foreach(var window in data.Windows.Where(w=>w.Monitor?.LayoutId==display.Id&&!data.Ignored(w)&&w.CurrentDesktop==true&&w.Bounds.Intersect(display.Work).Valid).Reverse())
                {
                    var rect=NormalRect.Capture(window.Bounds,display.Work);
                    var live=new Border{BorderBrush=Outline(false),BorderThickness=new Thickness(1),Background=Fill(false),Width=Math.Max(1,rect.Width*ww),Height=Math.Max(1,rect.Height*wh),IsHitTestVisible=false,
                        Child=new TextBlock{Text=data.Profile(window) is { } profile?ProfileLabel(profile):window.Title,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=10}};
                    Canvas.SetLeft(live,wx+rect.X*ww);Canvas.SetTop(live,wy+rect.Y*wh);canvas.Children.Add(live);
                }
                continue;
            }
            foreach(var zone in layout.Zones)
            {
                var panel=new Grid{ClipToBounds=true};
                var names=zone.Stack.Count==0?"Empty zone":string.Join("\n",zone.Stack.Select(id=>(id==zone.Active?"● ":"○ ")+ProfileLabel(id)+(Available(id)?"":" (unavailable)")));
                var button=new Button{Content=new TextBlock{Text=names,TextWrapping=TextWrapping.Wrap,FontSize=11},Padding=new Thickness(4),Background=Fill(zone.Id==zoneId),BorderBrush=Outline(zone.Id==zoneId),BorderThickness=new Thickness(zone.Id==zoneId?2:1),ToolTip=names,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top,AllowDrop=true};
                AutomationProperties.SetName(button,"Zone "+zone.Stack.Count+" windows: "+names);
                button.Click+=(_,_)=>{zoneId=zone.Id;monitorId=display.Id;RenderMap();RenderProperties();};
                button.Drop+=async (_,e)=>{if(e.Data.GetData("WindowFocus.Inventory") is InventoryRow row){e.Handled=true;await Safe(()=>Assign(row,zone.Id));}};
                panel.Children.Add(button);
                if(layout.Mode==LayoutMode.Freeform){AddThumb(panel,zone,layout,ww,wh,false);AddThumb(panel,zone,layout,ww,wh,true);}
                panel.Width=Math.Max(1,zone.Rect.Width*ww);panel.Height=Math.Max(1,zone.Rect.Height*wh);
                Canvas.SetLeft(panel,wx+zone.Rect.X*ww);Canvas.SetTop(panel,wy+zone.Rect.Y*wh);canvas.Children.Add(panel);
            }
        }
    }
    private void AddThumb(Grid panel,Zone zone,MonitorLayout layout,double width,double height,bool resize)
    {
        var thumb=new Thumb{Width=14,Height=14,HorizontalAlignment=resize?HorizontalAlignment.Right:HorizontalAlignment.Left,VerticalAlignment=resize?VerticalAlignment.Bottom:VerticalAlignment.Top,Cursor=resize?Cursors.SizeNWSE:Cursors.SizeAll,ToolTip=resize?"Resize zone":"Move zone"};
        AutomationProperties.SetName(thumb,resize?"Resize zone":"Move zone");double dx=0,dy=0;
        double originalLeft=0,originalTop=0,originalWidth=0,originalHeight=0;
        NormalRect Next()
        {
            var rect=zone.Rect;
            var next=resize?rect with{Width=Math.Clamp(rect.Width+dx/width,Math.Min(.01,1-rect.X),1-rect.X),Height=Math.Clamp(rect.Height+dy/height,Math.Min(.01,1-rect.Y),1-rect.Y)}:
                rect with{X=Math.Clamp(rect.X+dx/width,0,Math.Max(0,1-rect.Width)),Y=Math.Clamp(rect.Y+dy/height,0,Math.Max(0,1-rect.Height))};
            return layout.Snap?Snap(next,layout):next;
        }
        thumb.DragStarted+=(_,_)=>{dx=dy=0;originalLeft=Canvas.GetLeft(panel);originalTop=Canvas.GetTop(panel);originalWidth=panel.Width;originalHeight=panel.Height;};
        thumb.DragDelta+=(_,e)=>{
            dx+=e.HorizontalChange;dy+=e.VerticalChange;
            var next=Next();
            Canvas.SetLeft(panel,originalLeft+(next.X-zone.Rect.X)*width);
            Canvas.SetTop(panel,originalTop+(next.Y-zone.Rect.Y)*height);
            panel.Width=Math.Max(1,next.Width*width);panel.Height=Math.Max(1,next.Height*height);
        };
        thumb.DragCompleted+=async (_,e)=>{
            Canvas.SetLeft(panel,originalLeft);Canvas.SetTop(panel,originalTop);panel.Width=originalWidth;panel.Height=originalHeight;
            if(e.Canceled)return;
            var next=Next();
            if(next==zone.Rect)return;
            await Safe(()=>ReplaceZone(layout.MonitorId,zone with{Rect=next}));
        };
        panel.Children.Add(thumb);
    }
    private static NormalRect Snap(NormalRect rect,MonitorLayout layout)
    {
        double x=Math.Round(rect.X*layout.Columns)/layout.Columns,y=Math.Round(rect.Y*layout.Rows)/layout.Rows;
        double right=Math.Round((rect.X+rect.Width)*layout.Columns)/layout.Columns,bottom=Math.Round((rect.Y+rect.Height)*layout.Rows)/layout.Rows;
        return right<=x||bottom<=y?rect:new(x,y,right-x,bottom-y);
    }
}
