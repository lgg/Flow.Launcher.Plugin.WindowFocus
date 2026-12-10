using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowFocus;

internal sealed partial class WorkspaceWindow
{
    private static void Detach(FrameworkElement element)
    {
        if(element.Parent is Panel panel)panel.Children.Remove(element);
    }
    private void BuildShell()
    {
        var root=new DockPanel{Margin=new Thickness(18,12,18,12)};Content=root;
        var top=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        var global=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(global,Dock.Right);top.Children.Add(global);
        Add(global,"Refresh",()=>Refresh());cancel.Visibility=Visibility.Collapsed;
        cancel.Click+=(_,_)=>operation?.Cancel();global.Children.Add(cancel);
        top.Children.Add(heading);
        DockPanel.SetDock(navigation,Dock.Top);navigation.Margin=new Thickness(0,0,0,12);root.Children.Add(navigation);
        foreach(var name in new[]{"Workspace","Presets","Windows","Inbox","Ignored"})
            navButtons[name]=Add(navigation,name,()=>{Navigate(name);return Task.CompletedTask;});
        DockPanel.SetDock(pageHeader,Dock.Top);pageHeader.Margin=new Thickness(0,0,0,12);root.Children.Add(pageHeader);
        DockPanel.SetDock(status,Dock.Bottom);status.Margin=new Thickness(0,10,0,0);status.FontSize=12;
        status.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");root.Children.Add(status);
        root.Children.Add(body);
        foreach(var width in new[]{new GridLength(250),new GridLength(12),new GridLength(1,GridUnitType.Star),new GridLength(12),new GridLength(290)})
        {var col=new ColumnDefinition{Width=width};panels.Add(col);body.ColumnDefinitions.Add(col);}
        var inspectorScroll=new ScrollViewer{Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top};
        inspectorScroll.SetResourceReference(StyleProperty,"WorkspaceScroll");
        ConfigureFrame(leftFrame,left);ConfigureFrame(rightFrame,inspectorScroll);
        ConfigureFrame(mapFrame,mapHost);
        Grid.SetColumn(leftFrame,0);Grid.SetColumn(mapFrame,2);Grid.SetColumn(rightFrame,4);
        body.Children.Add(leftFrame);body.Children.Add(mapFrame);body.Children.Add(rightFrame);
        mapHost.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        mapHost.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        mapHost.Children.Add(mapTools);
        mapScroll.PanningMode=PanningMode.Both;mapScroll.Content=canvas;AutomationProperties.SetName(mapScroll,"Monitor map");
        mapScroll.HorizontalContentAlignment=HorizontalAlignment.Stretch;mapScroll.VerticalContentAlignment=VerticalAlignment.Stretch;
        canvas.HorizontalAlignment=HorizontalAlignment.Center;canvas.VerticalAlignment=VerticalAlignment.Center;
        mapScroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;mapScroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        Grid.SetRow(mapScroll,1);mapHost.Children.Add(mapScroll);
        mapScroll.SizeChanged+=(_,_)=>RenderMap();
        SizeChanged+=(_,_)=>ResizeShell();
    }
    private static void ConfigureFrame(Border frame,UIElement child)
    {
        frame.Child=child;frame.Padding=new Thickness(12);frame.CornerRadius=new CornerRadius(8);frame.BorderThickness=new Thickness(1);
        frame.SetResourceReference(Border.BackgroundProperty,"WorkspaceSurface");
        frame.SetResourceReference(Border.BorderBrushProperty,"WorkspaceLine");
    }
    private void ResizeShell()
    {
        bool editor=view=="Workspace";bool compact=ActualWidth>0&&ActualWidth<1040;
        panels[0].Width=editor?new GridLength(compact?205:250):new GridLength(1,GridUnitType.Star);
        panels[1].Width=new GridLength(editor?12:0);
        panels[2].Width=new GridLength(editor?1:0,editor?GridUnitType.Star:GridUnitType.Pixel);
        panels[3].Width=new GridLength(12);
        panels[4].Width=new GridLength(compact?235:300);
        mapFrame.Visibility=editor?Visibility.Visible:Visibility.Collapsed;
    }
    private static void Hint(Panel panel,string text)
    {
        var block=new TextBlock{Text=text,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,10)};
        block.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");panel.Children.Add(block);
    }
    private static WrapPanel Actions(Panel parent)
    {
        var actions=new WrapPanel{Margin=new Thickness(0,3,0,4)};parent.Children.Add(actions);return actions;
    }
    private void DockAtTop(UIElement element){DockPanel.SetDock(element,Dock.Top);left.Children.Add(element);}
    private void RenderShell()
    {
        ResizeShell();pageHeader.Children.Clear();mapTools.Children.Clear();left.Children.Clear();
        foreach(var (name,button) in navButtons)
        {
            button.SetResourceReference(StyleProperty,name==view?"WorkspaceSelectedButton":"WorkspaceQuietButton");
            AutomationProperties.SetHelpText(button,name==view?"Current section":"Open "+name);
        }
        var header=new DockPanel{LastChildFill=true};pageHeader.Children.Add(header);
        var commands=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(commands,Dock.Right);header.Children.Add(commands);
        var copy=new StackPanel();header.Children.Add(copy);
        var titles=view switch{
            "Workspace"=>("Layout editor","Choose a layout, assign windows to zones, then save and apply."),
            "Presets"=>("Saved layouts","Create, capture, organize and share layouts."),
            "Windows"=>("Windows","Find a window, name it or manage its saved profile."),
            "Inbox"=>("Inbox","Review new windows, missing profiles and pending placements."),
            _=>("Ignored","Review excluded windows and manage ignore rules.")};
        Label(copy,titles.Item1,20);Hint(copy,titles.Item2);
        if(view=="Workspace")
        {
            if(Current is null){Add(commands,"New",NewPreset,primary:true);Add(commands,"Capture",Capture);}
            else if(draft is not null){Add(commands,"Save preset",Save,primary:true);Add(commands,"Discard",Discard);}
            else Add(commands,"Apply layout",Apply,primary:true);
            if(WorkspaceRecovery.Current(data.State.Undo,DateTimeOffset.UtcNow) is not null)Add(commands,"Undo Apply",UndoApply);
            var chooser=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,7)};pageHeader.Children.Add(chooser);
            var options=LayoutOptions();
            if(options.Count>0)
            {
                var caption=new TextBlock{Text="Layout",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};caption.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");chooser.Children.Add(caption);
                var pick=new ComboBox{ItemsSource=options,DisplayMemberPath="Name",SelectedItem=options.FirstOrDefault(p=>p.Id==Current?.Id),MinWidth=220,MaxWidth=420,HorizontalAlignment=HorizontalAlignment.Left,MinHeight=32};
                pick.SetResourceReference(StyleProperty,typeof(ComboBox));pick.ItemContainerStyle=(Style)Resources[typeof(ComboBoxItem)];
                AutomationProperties.SetName(pick,"Current layout");
                pick.SelectionChanged+=async (_,_)=>{if(pick.SelectedItem is WorkspacePreset p&&p.Id!=Current?.Id)await Safe(()=>Select(p));};
                chooser.Children.Add(pick);
            }
            else Hint(chooser,"No layouts yet. Start with New or Capture.");
            var toolRow=Actions(mapTools);
            bool live=showLive||Current is null;
            Add(toolRow,"Layout",()=>{showLive=false;Render();return Task.CompletedTask;},Current is not null,!live);
            Add(toolRow,"Live",()=>{showLive=true;Render();return Task.CompletedTask;},true,live);
            var minus=Add(toolRow,"−",()=>{zoom=Math.Max(.3,zoom/1.2);RenderMap();return Task.CompletedTask;});AutomationProperties.SetName(minus,"Zoom out");
            Add(toolRow,"Fit",()=>{zoom=1;RenderMap();mapScroll.ScrollToHorizontalOffset(0);mapScroll.ScrollToVerticalOffset(0);return Task.CompletedTask;});
            var plus=Add(toolRow,"+",()=>{zoom=Math.Min(5,zoom*1.2);RenderMap();return Task.CompletedTask;});AutomationProperties.SetName(plus,"Zoom in");
            Hint(mapTools,live?"Live positions · read-only":"Select a display or zone. Drag a window onto a zone to assign it.");
        }
        else if(view=="Presets")
        {
            Add(commands,"New",NewPreset,primary:true);Add(commands,"Capture",Capture);Add(commands,"Import",Import);
            RenderPresetList();return;
        }
        else if(view=="Inbox")Add(commands,"Review visible",Acknowledge);
        RenderWindowList();
    }
    private List<WorkspacePreset> LayoutOptions()
    {
        var options=data.State.Presets.Where(p=>p.Id!=draft?.Preset.Id).ToList();
        if(draft is { } pending)options.Add(pending.Preset);
        return options.OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    private void RenderPresetList()
    {
        var head=new StackPanel();Label(head,"Your layouts",17);Hint(head,"Select a layout to view its actions.");DockAtTop(head);
        var presets=new ListBox{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        presets.SetResourceReference(StyleProperty,typeof(ListBox));
        var options=LayoutOptions();
        foreach(var preset in options)
        {
            var row=new StackPanel();Label(row,preset.Name,16);
            Hint(row,draft?.Preset.Id==preset.Id?"Unsaved draft":preset.Id==data.State.ActivePreset?"Applied layout":$"{preset.Layouts.Count} displays · {preset.Layouts.Sum(m=>m.Zones.Sum(z=>z.Stack.Count))} windows");
            var item=new ListBoxItem{Content=row,Tag=preset};item.SetResourceReference(StyleProperty,typeof(ListBoxItem));presets.Items.Add(item);
            if(preset.Id==Current?.Id)presets.SelectedItem=item;
        }
        AutomationProperties.SetName(presets,"Saved presets");
        presets.SelectionChanged+=async (_,_)=>{if(presets.SelectedItem is ListBoxItem{Tag:WorkspacePreset p})await Safe(()=>Select(p));};
        if(options.Count==0)Hint(head,"There are no saved layouts. Create or capture one to get started.");
        left.Children.Add(presets);
    }
    private void RenderWindowList()
    {
        Detach(filter);Detach(windows);Detach(inventoryCount);
        var head=new StackPanel();Label(head,view=="Workspace"?"Windows":view=="Ignored"?"Excluded windows":"Window inventory",17);
        Hint(head,view=="Workspace"?"Right-click for actions · Drag to a zone":"Right-click a window for quick actions.");
        DockAtTop(head);
        var searchLabel=new TextBlock{Text="Search windows",FontSize=12,Margin=new Thickness(0,4,0,0)};searchLabel.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");DockAtTop(searchLabel);
        filter.MinHeight=32;filter.Padding=new Thickness(8,5,8,5);filter.ToolTip=TileTip("Search by name, app or status");DockAtTop(filter);
        var filters=new StackPanel();DockAtTop(filters);
        if(view is "Workspace" or "Windows")
            Choice(filters,"Show",new[]{"All","Named","Unnamed","New","Assigned","Unassigned","Unavailable","Needs matching","Read-only","Ignored"},inventoryFilter,next=>{inventoryFilter=next;RenderInventory();return Task.CompletedTask;});
        if(view!="Workspace")Choice(filters,"Sort by",new[]{"Name","Application","Monitor","Status"},inventorySort,next=>{inventorySort=next;RenderInventory();return Task.CompletedTask;});
        inventoryCount.Margin=new Thickness(0,5,0,7);inventoryCount.SetResourceReference(TextBlock.ForegroundProperty,"WorkspaceMuted");DockAtTop(inventoryCount);
        left.Children.Add(windows);
    }
    private void RenderPresetDetails()
    {
        Label(right,Current?.Name??"No layout selected",19);
        if(Current is null){Hint(right,"Create, capture or import a layout to begin.");return;}
        Hint(right,draft is not null?"Draft saved locally. Save it before applying.":"Saved layout. Opening it does not move windows.");
        Add(right,"Open in editor",()=>{Navigate("Workspace");return Task.CompletedTask;},primary:true);
        if(draft is not null){Add(right,"Save preset",Save);Add(right,"Discard draft",Discard);}
        else Add(right,"Apply layout",Apply);
        Label(right,"Manage",16);
        Add(right,"Rename",RenamePreset);Add(right,"Duplicate",Duplicate);Add(right,"Export",Export,draft is null);Add(right,"Delete preset",DeletePreset,selected is not null);
    }
    private void RenderWindowDetails()
    {
        if(view=="Ignored"||inventoryFilter=="Ignored")
        {
            Label(right,"Ignored windows",18);Hint(right,"Select an excluded window to restore it, or manage its rules below.");
            if(windows.SelectedItem is ListBoxItem{Tag:InventoryRow ignoredRow}&&ignoredRow.Live is not null)
            {Label(right,ignoredRow.Label,16);Add(right,"Restore window",()=>RestoreOne(ignoredRow),primary:true);}
            Label(right,"Ignore rules",16);RenderRules(right);return;
        }
        Label(right,"Window details",18);
        if(windows.SelectedItem is not ListBoxItem{Tag:InventoryRow row})
        {Hint(right,"Select a window to see available actions.");return;}
        Label(right,row.Label,17);Hint(right,row.Status);
        bool eligible=row.Live is { } live&&!data.Ignored(live)&&!live.Restricted&&live.Key.Started>0;
        Add(right,"Rename",RenameSelected,CanRename(row),primary:true);
        if(row.Live is { } local&&(local.Restricted||local.Key.Started<=0))
            Hint(right,"Local name and ignore are available. Window control is restricted. Without a verified marker, these local changes last while this window is observed in the current plugin session.");
        Add(right,"Focus window",FocusSelected,eligible&&row.Live?.CurrentDesktop==true);
        Label(right,"Profile",16);
        Add(right,"Bind / rebind",BindSelected,row.Profile is not null);
        Add(right,"Unbind",UnbindSelected,row.Profile?.Binding is not null);
        Add(right,"Delete profile",DeleteProfile,row.Profile is not null);
        Label(right,"Other actions",16);
        if(row.Live is { } ignoredLive&&data.Ignored(ignoredLive))Add(right,"Restore window",()=>RestoreOne(row),primary:true);
        else
        {
            Add(right,"Ignore this window",()=>IgnoreOne(row),CanEditLocal(row));
            Add(right,"Ignore by rule…",IgnoreSelected,row.Live is not null);
        }
        if(view=="Inbox")Add(right,"Approve late window",ApproveLate,row.Live is not null&&WorkspaceService.Suggestions(data).Any(s=>s.Key==row.Live.Key));
        Add(right,"Open layout editor",()=>{Navigate("Workspace");return Task.CompletedTask;});
    }
}
