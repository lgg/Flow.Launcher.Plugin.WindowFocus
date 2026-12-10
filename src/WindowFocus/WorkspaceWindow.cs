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
    private sealed record InventoryRow(OpenWindow? Live,DurableProfile? Profile,string Label,string Status)
    {
        public Profile Details=>Live?.Local?.Details??Profile?.Details??new();
    }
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
    private readonly DockPanel left=new();
    private readonly StackPanel right=new(),pageHeader=new(),navigation=new(){Orientation=Orientation.Horizontal};
    private readonly Grid mapHost=new();
    private readonly StackPanel mapTools=new();
    private readonly Border leftFrame=new(),rightFrame=new(),mapFrame=new();
    private bool renderingInventory,advancedOptions,monitorOptions,zoneOptions;
    private readonly Dictionary<string,Button> navButtons=new();
    private readonly Canvas canvas=new();
    private readonly ScrollViewer mapScroll=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly ListBox windows=new(){MinHeight=64,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly TextBox filter=new(){Margin=new Thickness(0,4,0,4)};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8,4,8,4)};
    private readonly TextBlock heading=new(){Text="Window Focus",FontSize=22,FontWeight=FontWeights.SemiBold};
    private readonly Button cancel=new(){Content="Cancel operation",IsEnabled=false,Margin=new Thickness(4),Padding=new Thickness(8,5,8,5)};
    private readonly Stack<WorkspacePreset> undoEdits=new(),redoEdits=new();
    private readonly List<ColumnDefinition> panels=new();
    private CancellationTokenSource? operation;
    private bool closed,busy,dark,highContrast;
    private bool showLive;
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
        Title="Window Focus — Workspace";Width=1250;Height=810;MinWidth=780;MinHeight=520;
        WindowStartupLocation=WindowStartupLocation.Manual;ShowInTaskbar=true;
        BuildShell();
        windows.SelectionChanged+=(_,_)=>{if(!renderingInventory){RenderProperties();if(view=="Workspace"&&(showLive||Current is null))RenderMap();}};
        windows.PreviewMouseLeftButtonDown+=(_,e)=>dragStart=e.GetPosition(windows);
        windows.PreviewMouseMove+=(_,e)=>{
            if(view!="Workspace"||showLive||Current is null||busy||e.LeftButton!=MouseButtonState.Pressed||windows.SelectedItem is not ListBoxItem {Tag:InventoryRow row})return;
            var point=e.GetPosition(windows);
            if(Math.Abs(point.X-dragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            DragDrop.DoDragDrop(windows,new DataObject("WindowFocus.Inventory",row),DragDropEffects.Move);
        };
        windows.MouseDoubleClick+=async (_,e)=>{
            if(e.OriginalSource is DependencyObject source&&ItemsControl.ContainerFromElement(windows,source) is ListBoxItem{Tag:InventoryRow row}&&CanRename(row))
                await Safe(()=>RenameRow(row));
        };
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
        DialogTheme.Apply(this,dark);ApplyControlStyles();Navigate(section);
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
        dark=next;highContrast=contrast;DialogTheme.Apply(this,dark);ApplyControlStyles();Render();
    }
    public void Navigate(string section)
    {
        view=section=="Unnamed"?"Windows":section;
        if(!navButtons.ContainsKey(view))view="Workspace";
        inventoryFilter=section switch{"Inbox"=>"Inbox","Ignored"=>"Ignored","Unnamed"=>"Unnamed",_=>"All"};
        filter.Clear();Render();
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
    private static void Label(Panel parent,string value,double size=13)=>parent.Children.Add(new TextBlock{Text=value,FontSize=size,FontWeight=size>=16?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,size>=16?12:5,0,4)});
    private Button Add(Panel parent,string label,Func<Task> action,bool enabled=true,bool primary=false)
    {
        var b=new Button{Content=label,Margin=new Thickness(0,0,6,6),Padding=new Thickness(12,7,12,7),MinHeight=32,IsEnabled=enabled,HorizontalContentAlignment=HorizontalAlignment.Center};
        b.SetResourceReference(StyleProperty,primary?"WorkspacePrimaryButton":typeof(Button));
        AutomationProperties.SetName(b,label);b.Click+=async (_,_)=>await Safe(action);parent.Children.Add(b);return b;
    }
    private void Choice<T>(Panel panel,string name,IEnumerable<T> choices,T current,Func<T,Task> action)
    {
        Label(panel,name);
        var combo=new ComboBox{ItemsSource=choices.ToArray(),SelectedItem=current,Margin=new Thickness(0,2,0,8),MinHeight=32};
        combo.SetResourceReference(StyleProperty,typeof(ComboBox));
        combo.ItemContainerStyle=(Style)Resources[typeof(ComboBoxItem)];
        AutomationProperties.SetName(combo,name);
        combo.SelectionChanged+=async (_,_)=>{if(combo.SelectedItem is T next)await Safe(async ()=>{try{await action(next);}catch{Render();throw;}});};
        panel.Children.Add(combo);
    }
    private void ApplyControlStyles()
    {
        windows.SetResourceReference(StyleProperty,typeof(ListBox));
        filter.SetResourceReference(StyleProperty,typeof(TextBox));
        mapScroll.SetResourceReference(StyleProperty,"WorkspaceScroll");
        cancel.SetResourceReference(StyleProperty,typeof(Button));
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
        busy=true;body.IsEnabled=false;pageHeader.IsEnabled=false;navigation.IsEnabled=false;
        using var cts=new CancellationTokenSource();
        operation=cts;cancel.IsEnabled=true;cancel.Visibility=Visibility.Visible;
        try{await action();}
        catch(OperationCanceledException){if(!closed)status.Text="Operation canceled.";}
        catch(Exception ex){if(!closed)status.Text=ex.Message;}
        finally{operation=null;busy=false;if(!closed){body.IsEnabled=true;pageHeader.IsEnabled=true;navigation.IsEnabled=true;cancel.IsEnabled=false;cancel.Visibility=Visibility.Collapsed;}}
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
        if(Current is not null&&zoneId is { } currentZone&&!Current.Layouts.Any(m=>m.MonitorId==monitorId&&m.Zones.Any(z=>z.Id==currentZone)))zoneId=null;
        RenderShell();
        RenderInventory();RenderMap();if(view=="Presets")RenderProperties();
        var active=data.State.Presets.FirstOrDefault(p=>p.Id==data.State.ActivePreset);
        status.Text=(draft is not null?"Draft autosaved · no windows moved":selected is not null?"Saved layout · Apply moves windows":"Create or capture a layout")+
            (active is not null?$" · Active: {active.Name}"+(active.Revision!=data.State.ActiveRevision?" (older revision)":data.State.Partial?" (partial)":""):"");
    }
    private void RenderInventory()
    {
        if(closed||view=="Presets")return;
        renderingInventory=true;
        var old=(windows.SelectedItem as ListBoxItem)?.Tag as InventoryRow;
        windows.Items.Clear();var rows=new List<InventoryRow>();var matches=data.Matches().ToDictionary(m=>m.ProfileId);
        var late=inventoryFilter=="Inbox"?WorkspaceService.Suggestions(data).Select(s=>s.Key.RecordKey).ToHashSet():new HashSet<string>();
        foreach(var w in data.Windows)
        {
            var profile=data.Profile(w);
            var details=w.Local?.Details??profile?.Details??new Profile();
            bool ignored=data.Ignored(w),named=details.Alias.Length>0,assigned=profile is not null&&AssignedHere(profile.Id);
            var states=new List<string>{named?"Named":"Unnamed",assigned?"Assigned":"Unassigned"};
            if(late.Contains(w.Key.RecordKey))states.Add("Late window suggestion");
            if(data.New(w))states.Add("New");if((w.Restricted||w.Key.Started<=0))states.Add("Read-only");if(ignored)states.Add("Ignored");
            if(w.CurrentDesktop!=true)states.Add("Other / unknown desktop");
            bool show=inventoryFilter switch{"Ignored"=>ignored,"Inbox"=>!ignored&&(data.New(w)||!named||late.Contains(w.Key.RecordKey)),"Named"=>!ignored&&named,
                "Unnamed"=>!ignored&&!named,"New"=>!ignored&&data.New(w),"Assigned"=>!ignored&&assigned,"Unassigned"=>!ignored&&!assigned,
                "Restricted"=>!ignored&&(w.Restricted||w.Key.Started<=0),"Unavailable" or "Needs matching"=>false,_=>!ignored};
            if(!show)continue;
            rows.Add(new(w,profile,named?details.Alias:w.Title,$"{string.Join(" · ",states)} · {w.App} · M{w.Monitor?.Number.ToString()??"?"} · {w.Title} · {w.Bounds.Width}×{w.Bounds.Height} @ {w.Bounds.Left},{w.Bounds.Top}"+(details.Group.Length>0?" · "+details.Group:"")));
        }
        if(inventoryFilter is "All" or "Unavailable" or "Needs matching" or "Inbox")
            foreach(var p in data.State.Profiles.Where(p=>!data.Visible(p)&&!data.Ignored(p)))
            {
                var count=matches.GetValueOrDefault(p.Id)?.Candidates.Count??0;
                if(inventoryFilter=="Needs matching"&&count==0)continue;
                rows.Add(new(null,p,ProfileLabel(p),(data.Ignored(p)?"Ignored · unavailable":count>0?$"Needs matching · {count} candidate(s)":"Unavailable")+(AssignedHere(p.Id)?" · Assigned":"")));
            }
        foreach(var row in rows.Where(row=>(row.Label+" "+row.Status).Contains(filter.Text,StringComparison.CurrentCultureIgnoreCase)).OrderBy(row=>inventorySort switch{"Application"=>row.Live?.App??"","Monitor"=>row.Live?.Monitor?.Number.ToString("D4")??"9999","Status"=>row.Status,_=>row.Label},StringComparer.CurrentCultureIgnoreCase).ThenBy(row=>row.Label,StringComparer.CurrentCultureIgnoreCase))
        {
            var stack=new StackPanel();
            stack.Children.Add(new TextBlock{Text=row.Label,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold,FontSize=13});
            if(row.Details.Group.Length>0)
            {
                var group=new TextBlock{Text=row.Details.Group,FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,2,0,0)};
                group.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceAccent");stack.Children.Add(group);
            }
            var summary=row.Live is { } live?$"{live.App} · Monitor {live.Monitor?.Number.ToString()??"?"}"+(data.Ignored(live)?" · Ignored":live.Restricted||live.Key.Started<=0?" · Read-only":row.Details.Alias.Length==0?" · Unnamed":row.Profile is null?" · Local name":AssignedHere(row.Profile.Id)?" · Assigned":" · Unassigned"):row.Status;
            var meta=new TextBlock{Text=summary,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=11,Margin=new Thickness(0,3,0,0)};
            meta.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");stack.Children.Add(meta);
            var item=new ListBoxItem{Content=stack,Tag=row,ToolTip=TileTip(row.Status),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            OwnStyle(item,typeof(ListBoxItem));
            item.PreviewMouseRightButtonDown+=(_,_)=>{item.IsSelected=true;item.Focus();};
            item.ContextMenu=WindowMenu(row);
            windows.Items.Add(item);
            if(old?.Live is { } oldLive&&row.Live is { } rowLive&&rowLive.Key.SameWindow(oldLive.Key)&&(oldLive.Key.Marker==0||rowLive.Key.Marker==oldLive.Key.Marker)||old?.Live is null&&old?.Profile is { } oldProfile&&row.Profile?.Id==oldProfile.Id)windows.SelectedItem=item;
        }
        inventoryCount.Text=$"{windows.Items.Count} results"+(windows.Items.Count==0?" · No matches":"");
        AutomationProperties.SetName(windows,$"Window inventory, {windows.Items.Count} results");
        renderingInventory=false;
        RenderProperties();if(view=="Workspace"&&(showLive||Current is null))RenderMap();
    }
    private bool CanAct(InventoryRow row)=>row.Live is { } live&&!data.Ignored(live)&&!live.Restricted&&live.Key.Started>0;
    private bool CanEditLocal(InventoryRow row)=>row.Live is { } live&&live.ObservationId!=Guid.Empty&&!data.Ignored(live);
    private bool CanRename(InventoryRow row)=>CanEditLocal(row)||row.Live is null&&row.Profile is not null;
    private ContextMenu WindowMenu(InventoryRow row)
    {
        var menu=new ContextMenu{Style=(Style)Resources[typeof(ContextMenu)]};
        CopyPopupColors(menu);
        void Item(string title,Func<Task> action,bool enabled=true)
        {
            var item=new MenuItem{Header=title,Style=(Style)Resources[typeof(MenuItem)],IsEnabled=enabled};
            AutomationProperties.SetName(item,title);
            item.Click+=async (_,_)=>await Safe(action);menu.Items.Add(item);
        }
        if(row.Live is { } ignoredLive&&data.Ignored(ignoredLive))
            Item("Restore window",()=>RestoreOne(row));
        else
        {
            Item("Rename",()=>RenameRow(row),CanRename(row));
            Item("Focus window",()=>FocusRow(row),CanAct(row)&&row.Live?.CurrentDesktop==true);
            Item("Ignore this window",()=>IgnoreOne(row),CanEditLocal(row));
            Item("Ignore by rule…",()=>IgnoreByRule(row),row.Live is not null);
            if(view=="Workspace"&&Current is not null&&!showLive)
                Item("Assign to selected zone",()=>zoneId is { } destination?Assign(row,destination):throw new InvalidOperationException("Select a zone on the map first."),CanAct(row)||row.Live is null&&row.Profile is not null);
        }
        return menu;
    }
    private bool AssignedHere(Guid id)=>view=="Workspace"?Current?.Layouts.Any(m=>m.Zones.Any(z=>z.Stack.Contains(id)))==true:data.Assigned(id);
    private InventoryRow Row()=>windows.SelectedItem is ListBoxItem {Tag:InventoryRow row}?row:throw new InvalidOperationException("Select a window or profile first.");
    private static string ProfileLabel(DurableProfile p)=>p.Details.Alias.Length>0?p.Details.Alias:"Unnamed profile";
    private string ProfileLabel(Guid id)=>data.Profile(id) is { } p?ProfileLabel(p):"Missing profile";
    private bool Available(Guid id)=>data.Available(id);
    private IReadOnlyList<DisplayReference> MapDisplays()
    {
        var ids=Current?.Layouts.Select(m=>m.MonitorId).ToHashSet()??new HashSet<string>();
        return data.Displays.Concat(data.State.Displays.Where(d=>ids.Contains(d.Id)&&!data.Displays.Any(x=>x.Id==d.Id))).ToArray();
    }
    private Brush MapBrush(string key)=>(Brush)Resources[key];
    private Brush Outline(bool active)=>MapBrush(active?"WorkspaceAccent":"WorkspaceTileLine");
    private Brush Fill(bool active)=>MapBrush(active?"WorkspaceSelected":"WorkspaceZone");
    private FrameworkElement TileContent(string name,string? group,string? detail,double width,double height)
    {
        var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(4,2,4,2)};
        var title=new TextBlock{Text=name,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,
            FontSize=width>=145?14:12,FontWeight=FontWeights.SemiBold,MaxHeight=height>=65?36:height>=38?30:16};
        title.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceText");stack.Children.Add(title);
        if(!string.IsNullOrWhiteSpace(group)&&height>=40)
        {
            var line=new TextBlock{Text=group,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=11,Margin=new Thickness(0,3,0,0)};
            line.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceAccent");stack.Children.Add(line);
        }
        if(!string.IsNullOrWhiteSpace(detail)&&height>=58)
        {
            var line=new TextBlock{Text=detail,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=10,Margin=new Thickness(0,3,0,0)};
            line.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");stack.Children.Add(line);
        }
        return stack;
    }
    private void RenderMap()
    {
        if(closed||view!="Workspace"||!Resources.Contains("WorkspaceZone"))return;
        canvas.Children.Clear();
        bool liveMode=showLive||Current is null;
        var displays=liveMode?data.Displays:MapDisplays();
        if(displays.Count==0)
        {
            canvas.Width=300;canvas.Height=100;canvas.Children.Add(new TextBlock{Text="No displays found. Connect a display and refresh.",TextWrapping=TextWrapping.Wrap,Width=280,Margin=new Thickness(10)});return;
        }
        // Keep connected displays in their real topology. Disconnected layouts are
        // shown separately, so stale positions cannot cover a connected display.
        var connected=displays.Where(d=>data.Displays.Any(x=>x.Id==d.Id)).ToArray();
        var offline=displays.Where(d=>!data.Displays.Any(x=>x.Id==d.Id)).ToArray();
        var positions=new List<(DisplayReference Display,double X,double Y)>();
        double minX=connected.Length>0?connected.Min(d=>d.Bounds.Left):0;
        double minY=connected.Length>0?connected.Min(d=>d.Bounds.Top):0;
        double width=connected.Length>0?connected.Max(d=>d.Bounds.Right)-minX:0;
        double height=connected.Length>0?connected.Max(d=>d.Bounds.Bottom)-minY:0;
        foreach(var d in connected)positions.Add((d,d.Bounds.Left-minX,d.Bounds.Top-minY));
        if(offline.Length>0)
        {
            double x=0,y=height+(connected.Length>0?160:0);
            foreach(var d in offline){positions.Add((d,x,y));x+=d.Bounds.Width+120;}
            width=Math.Max(width,x-120);height=y+offline.Max(d=>d.Bounds.Height);
        }
        width=Math.Max(1,width);height=Math.Max(1,height);
        // The viewport can still describe the previous arranged content during a resize.
        double viewportW=mapScroll.ActualWidth;
        double viewportH=mapScroll.ActualHeight;
        double scale=Math.Max(.02,Math.Min(Math.Max(80,viewportW-38)/width,Math.Max(80,viewportH-38)/height))*zoom;
        canvas.Width=width*scale+24;canvas.Height=height*scale+24;
        foreach(var (display,px,py) in positions)
        {
            double x=px*scale+14,y=py*scale+14;
            double cardW=Math.Max(8,display.Bounds.Width*scale-8),cardH=Math.Max(8,display.Bounds.Height*scale-8);
            bool isOffline=!data.Displays.Any(d=>d.Id==display.Id);
            double headerHeight=Math.Min(24,cardH*.35),inset=Math.Min(3,Math.Min(cardW,cardH)*.06);
            var monitor=new Canvas{Width=cardW,Height=cardH,ClipToBounds=true,Background=MapBrush("WorkspaceMap"),AllowDrop=!liveMode};
            var frame=new Border{Width=cardW,Height=cardH,BorderBrush=Outline(monitorId==display.Id),BorderThickness=new Thickness(monitorId==display.Id?3:2),CornerRadius=new CornerRadius(5),Child=monitor,ClipToBounds=true};
            Canvas.SetLeft(frame,x);Canvas.SetTop(frame,y);canvas.Children.Add(frame);
            string title=display.Name+(isOffline?" · offline":"")+(display.Primary?" · primary":"");
            var header=new TextBlock{Text=title+" · "+display.Bounds.Width+"×"+display.Bounds.Height,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=11,Width=Math.Max(1,cardW-12),Height=headerHeight,Padding=new Thickness(0,Math.Min(3,headerHeight*.15),0,0),ToolTip=TileTip($"{title} · {display.Bounds.Width}×{display.Bounds.Height}")};
            Canvas.SetLeft(header,6);Canvas.SetTop(header,0);monitor.Children.Add(header);
            AutomationProperties.SetName(frame,title);
            monitor.MouseLeftButtonDown+=(_,e)=>{monitorId=display.Id;zoneId=null;monitorOptions=zoneOptions=false;RenderMap();RenderProperties();e.Handled=true;};
            monitor.Drop+=async (_,e)=>{if(!liveMode&&e.Data.GetData("WindowFocus.Inventory") is InventoryRow row){e.Handled=true;await Safe(()=>DropOnMonitor(display,row));}};
            double bodyW=Math.Max(1,cardW-2*inset),bodyH=Math.Max(1,cardH-headerHeight-2*inset);
            double wx=inset+(display.Work.Left-display.Bounds.Left)/(double)display.Bounds.Width*bodyW;
            double wy=headerHeight+inset+(display.Work.Top-display.Bounds.Top)/(double)display.Bounds.Height*bodyH;
            double ww=Math.Max(1,display.Work.Width/(double)display.Bounds.Width*bodyW),wh=Math.Max(1,display.Work.Height/(double)display.Bounds.Height*bodyH);
            var layout=liveMode?null:Current?.Layouts.FirstOrDefault(m=>m.MonitorId==display.Id);
            if(liveMode)
            {
                foreach(var window in data.Windows.Where(w=>w.Monitor?.LayoutId==display.Id&&!data.Ignored(w)&&w.CurrentDesktop==true&&w.Bounds.Intersect(display.Work).Valid).Reverse())
                {
                    var rect=NormalRect.Capture(window.Bounds,display.Work);
                    var profile=data.Profile(window);
                    var details=window.Local?.Details??profile?.Details??new Profile();
                    string name=details.Alias.Length>0?details.Alias:window.Title;
                    string? group=details.Group;
                    bool active=windows.SelectedItem is ListBoxItem{Tag:InventoryRow selectedRow}&&selectedRow.Live?.Key==window.Key;
                    double tileW=Math.Max(1,rect.Width*ww-2),tileH=Math.Max(1,rect.Height*wh-2);
                    var tile=new Border{BorderBrush=Outline(active),BorderThickness=new Thickness(active?2:1.5),Background=Fill(active),CornerRadius=new CornerRadius(4),Width=tileW,Height=tileH,ClipToBounds=true,ToolTip=TileTip(name+(string.IsNullOrWhiteSpace(group)?"":"\n"+group)),
                        Child=TileContent(name,group,null,tileW,tileH)};
                    AutomationProperties.SetName(tile,"Live window: "+name);
                    tile.ContextMenu=WindowMenu(new(window,profile,name,window.Title));
                    tile.MouseLeftButtonDown+=(_,e)=>{
                        monitorId=display.Id;zoneId=null;
                        windows.SelectedItem=windows.Items.OfType<ListBoxItem>().FirstOrDefault(i=>i.Tag is InventoryRow row&&row.Live?.Key==window.Key);
                        if(windows.SelectedItem is ListBoxItem item)windows.ScrollIntoView(item);
                        RenderMap();RenderProperties();e.Handled=true;
                    };
                    Canvas.SetLeft(tile,wx+rect.X*ww+1);Canvas.SetTop(tile,wy+rect.Y*wh+1);monitor.Children.Add(tile);
                }
                continue;
            }
            if(layout is null||layout.Zones.Count==0)
            {
                var empty=new TextBlock{Text="No zones",TextTrimming=TextTrimming.CharacterEllipsis,Width=ww,FontSize=11,Margin=new Thickness(5,2,0,0),IsHitTestVisible=false};
                empty.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");Canvas.SetLeft(empty,wx);Canvas.SetTop(empty,wy);monitor.Children.Add(empty);continue;
            }
            foreach(var zone in layout.Zones)
            {
                var panel=new Grid{ClipToBounds=true};
                var names=zone.Stack.Count==0?"Empty zone":string.Join("\n",zone.Stack.OrderByDescending(id=>id==zone.Active).Select(id=>(id==zone.Active?"● ":"")+ProfileLabel(id)+(data.Profile(id) is {Details.Group.Length:>0} grouped?" · "+grouped.Details.Group:"")+(Available(id)?"":" (unavailable)")));
                Guid? activeId=zone.Stack.Count==0?null:zone.Active??zone.Stack[^1];
                var profile=activeId is { } id?data.Profile(id):null;
                string compact=activeId is { } active?ProfileLabel(active):"+ Drop window";
                string? detail=zone.Stack.Count>1?"+"+(zone.Stack.Count-1)+" in stack":activeId is { } member&&!Available(member)?"Unavailable":null;
                double tileW=Math.Max(1,zone.Rect.Width*ww),tileH=Math.Max(1,zone.Rect.Height*wh);
                var button=new Button{Content=TileContent(compact,profile?.Details.Group,detail,tileW,tileH),Padding=new Thickness(0),Margin=new Thickness(1),Background=Fill(zone.Id==zoneId),BorderBrush=Outline(zone.Id==zoneId),BorderThickness=new Thickness(zone.Id==zoneId?2.5:1.5),ToolTip=TileTip(names),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,AllowDrop=true};
                OwnStyle(button,typeof(Button));
                AutomationProperties.SetName(button,"Zone "+zone.Stack.Count+" windows: "+names);
                button.Click+=(_,_)=>{if(zoneId!=zone.Id){dropMode="Stack";zoneOptions=false;}zoneId=zone.Id;monitorId=display.Id;RenderMap();RenderProperties();};
                button.Drop+=async (_,e)=>{if(e.Data.GetData("WindowFocus.Inventory") is InventoryRow row){e.Handled=true;await Safe(()=>Assign(row,zone.Id));}};
                panel.Children.Add(button);
                if(layout.Mode==LayoutMode.Freeform&&zone.Id==zoneId){AddThumb(panel,zone,layout,ww,wh,false);AddThumb(panel,zone,layout,ww,wh,true);}
                panel.Width=Math.Max(1,zone.Rect.Width*ww);panel.Height=Math.Max(1,zone.Rect.Height*wh);
                Canvas.SetLeft(panel,wx+zone.Rect.X*ww);Canvas.SetTop(panel,wy+zone.Rect.Y*wh);monitor.Children.Add(panel);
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
    private static NormalRect Snap(NormalRect rect,MonitorLayout layout)=>WorkspaceGeometry.Snap(rect,layout);
}
