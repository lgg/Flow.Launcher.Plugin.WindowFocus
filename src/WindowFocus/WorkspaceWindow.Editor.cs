using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WindowFocus;

internal sealed partial class WorkspaceWindow
{
    private void RenderProperties()
    {
        if(closed)return;
        right.Children.Clear();
        if(view=="Presets"){RenderPresetDetails();return;}
        if(view!="Workspace"||inventoryFilter=="Ignored"){RenderWindowDetails();return;}
        if(Current is not { } preset)
        {
            Label(right,"Start here",19);
            Hint(right,"Create a layout to organize windows across your monitors, or capture an existing arrangement of named windows.");
            Label(right,"1 · Choose a layout",16);Hint(right,"Use New or Capture above.");
            Label(right,"2 · Assign windows",16);Hint(right,"Drag a window from the list onto a zone, or select a window and a target zone.");
            Label(right,"3 · Save and apply",16);Hint(right,"Saving only stores your layout. Applying is what moves real windows.");
            return;
        }
        if(showLive)
        {
            Label(right,"Live view",19);Hint(right,"This is a read-only view of your current desktop.");
            var liveDisplay=data.Displays.FirstOrDefault(d=>d.Id==monitorId);
            if(liveDisplay is not null){Label(right,liveDisplay.Name,16);Hint(right,$"{liveDisplay.Bounds.Width} × {liveDisplay.Bounds.Height}");}
            Add(right,"Edit layout",()=>{showLive=false;Render();return Task.CompletedTask;},primary:true);
            return;
        }
        var assigned=preset.Layouts.SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).ToArray();
        Label(right,zoneId.HasValue?"Zone":monitorId is not null?"Display":"Layout details",19);
        var display=MapDisplays().FirstOrDefault(d=>d.Id==monitorId);
        if(display is null)
        {
            Hint(right,"Select a display or zone on the map to edit it.");
            Add(right,"Choose display",ChooseDisplay,MapDisplays().Count>0,primary:true);
            Label(right,"Layout",16);Hint(right,$"{preset.Layouts.Count} displays · {assigned.Length} assigned windows");
        }
        else
        {
            Label(right,display.Name,16);
            Hint(right,$"{display.Bounds.Width} × {display.Bounds.Height}"+(data.Displays.Any(d=>d.Id==display.Id)?"":" · Disconnected"));
            var layout=preset.Layouts.FirstOrDefault(m=>m.MonitorId==display.Id);
            if(layout is null)
            {
                Hint(right,"This display is not part of the layout yet.");
                Add(right,"Add display",()=>Edit(preset with{Layouts=preset.Layouts.Append(new(display.Id,LayoutMode.Grid,1,1,WorkspaceGeometry.Grid(1,1))).ToList()}),primary:true);
            }
            else
            {
                var zone=layout.Zones.FirstOrDefault(z=>z.Id==zoneId);
                if(zone is null)
                {
                    zoneId=null;
                    Hint(right,"Choose a zone to assign windows or change its size.");
                    Add(right,"Choose zone",()=>ChooseZone(layout),layout.Zones.Count>0,primary:true);
                    Add(right,"Change grid",()=>GridEdit(layout));
                    if(!data.Displays.Any(d=>d.Id==display.Id))Add(right,"Remap disconnected display",()=>Remap(layout));
                    Add(right,monitorOptions?"Hide display options":"More display options",()=>{monitorOptions=!monitorOptions;RenderProperties();return Task.CompletedTask;});
                    if(monitorOptions)RenderMonitorOptions(layout);
                }
                else RenderZoneDetails(preset,layout,zone);
            }
            Add(right,"Choose another display",ChooseDisplay,MapDisplays().Count>0);
        }
        Label(right,"Layout settings",16);
        var history=Actions(right);
        Add(history,"Undo edit",()=>EditHistory(true),undoEdits.Count>0);
        Add(history,"Redo edit",()=>EditHistory(false),redoEdits.Count>0);
        Add(right,advancedOptions?"Hide advanced settings":"Advanced settings",()=>{advancedOptions=!advancedOptions;RenderProperties();return Task.CompletedTask;});
        if(advancedOptions)RenderAdvancedOptions(preset,assigned);
    }
    private Task ChooseDisplay()
    {
        var displays=MapDisplays();
        int i=Pick("Choose display","Select the display to edit.",displays.Select(d=>d.Name).ToArray());
        if(i>=0){monitorId=displays[i].Id;zoneId=null;monitorOptions=zoneOptions=false;RenderMap();RenderProperties();}
        return Task.CompletedTask;
    }
    private Task ChooseZone(MonitorLayout layout)
    {
        int i=Pick("Choose zone","Select a zone to edit.",layout.Zones.Select((z,index)=>$"Zone {index+1} · {z.Stack.Count} windows").ToArray());
        if(i>=0){if(zoneId!=layout.Zones[i].Id){dropMode="Stack";zoneOptions=false;}zoneId=layout.Zones[i].Id;RenderMap();RenderProperties();}
        return Task.CompletedTask;
    }
    private void RenderMonitorOptions(MonitorLayout layout)
    {
        Choice(right,"Editing mode",Enum.GetValues<LayoutMode>(),layout.Mode,next=>{if(next==LayoutMode.Grid&&layout.Zones.Any(a=>layout.Zones.Any(b=>a.Id!=b.Id&&WorkspaceGeometry.Overlaps(a.Rect,b.Rect))))throw new InvalidOperationException("Overlapping zones cannot enter Grid mode. Adjust them first; no placements were removed.");return ReplaceLayout(layout with{Mode=next});});
        if(layout.Mode==LayoutMode.Freeform)
            Choice(right,"Snap to grid",new[]{false,true},layout.Snap,next=>ReplaceLayout(layout with{Snap=next}));
        Add(right,"Create freeform zone",()=>ReplaceLayout(layout with{Mode=LayoutMode.Freeform,Zones=layout.Zones.Append(new(Guid.NewGuid(),new(.2,.2,.6,.6),new())).ToList()}));
    }
    private void RenderZoneDetails(WorkspacePreset preset,MonitorLayout layout,Zone zone)
    {
        Label(right,$"Zone {layout.Zones.IndexOf(zone)+1} · {zone.Stack.Count} windows",16);
        var row=(windows.SelectedItem as ListBoxItem)?.Tag as InventoryRow;
        bool canAssign=row is not null&&(row.Profile is not null||row.Live is not null)&&
            (row.Live is not { } live||!data.Ignored(live)&&!live.Restricted&&live.Key.Started>0)&&
            (row.Profile is not { } profile||!data.Ignored(profile));
        Hint(right,row is null?"Select a window in the list or drag it here.":$"Selected window: {row.Label}");
        Add(right,"Assign selected window",AssignSelected,canAssign,primary:true);
        if(zone.Stack.Count>0)
            Choice(right,"When occupied",new[]{"Stack","Split","Swap"},dropMode,next=>{dropMode=next;return Task.CompletedTask;});
        if(zone.Stack.Count==0)Hint(right,"Empty zone. Assigned windows appear here.");
        else
        {
            Label(right,"Assigned windows",16);
            var stack=new ListBox{MaxHeight=160,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            OwnStyle(stack,typeof(ListBox));
            foreach(var id in zone.Stack)
            {
                var item=new ListBoxItem{Content=(id==zone.Active?"Active · ":"")+ProfileLabel(id)+(Available(id)?"":" · unavailable"),Tag=id,ToolTip=ProfileLabel(id)};
                OwnStyle(item,typeof(ListBoxItem));stack.Items.Add(item);
            }
            stack.SelectedIndex=0;
            AutomationProperties.SetName(stack,"Zone stack");right.Children.Add(stack);
            Guid Member()=>stack.SelectedItem is ListBoxItem{Tag:Guid id}?id:throw new InvalidOperationException("Select a stack member.");
            var sa=Actions(right);
            Add(sa,"Set active",()=>ReplaceZone(layout.MonitorId,zone with{Active=Member()}),zone.Stack.Count>1);
            Add(sa,"Unassign",()=>Edit(WorkspaceGeometry.Assign(preset,Member(),null)));
            if(zone.Stack.Count>1)
            {
                var reorder=Actions(right);Add(reorder,"Move up",()=>Reorder(layout,zone,Member(),-1));Add(reorder,"Move down",()=>Reorder(layout,zone,Member(),1));
                if(draft is null&&data.State.ActivePreset==preset.Id&&data.State.ActiveRevision==preset.Revision)
                {
                    Label(right,"Live stack",16);
                    if(data.State.SessionStacks.TryGetValue(zone.Id,out var sessionActive))Hint(right,"Last active: "+ProfileLabel(sessionActive));
                    var liveActions=Actions(right);Add(liveActions,"Previous",()=>LiveStack(zone.Id,-1));Add(liveActions,"Next",()=>LiveStack(zone.Id,1));
                }
            }
        }
        Add(right,"Back to display",()=>{zoneId=null;zoneOptions=false;RenderMap();RenderProperties();return Task.CompletedTask;});
        Add(right,zoneOptions?"Hide zone options":"Zone geometry",()=>{zoneOptions=!zoneOptions;RenderProperties();return Task.CompletedTask;});
        if(zoneOptions)
        {
            Add(right,"Coordinates / size (%)",()=>Coordinates(layout,zone));
            var za=Actions(right);
            Add(za,"Split left/right",()=>Split(layout,zone,true));Add(za,"Split top/bottom",()=>Split(layout,zone,false));
            Add(za,"Merge",()=>Merge(layout,zone),layout.Zones.Count>1);Add(za,"Delete zone",()=>DeleteZone(layout,zone));
        }
    }
    private void RenderAdvancedOptions(WorkspacePreset preset,Guid[] assigned)
    {
        Choice(right,"Outside windows",Enum.GetValues<OutsidePolicy>(),preset.Outside,next=>Edit(preset with{Outside=next,OutsideMonitor=next==OutsidePolicy.Relocate?preset.OutsideMonitor??data.Displays.FirstOrDefault()?.Id:null}));
        if(preset.Outside==OutsidePolicy.Relocate)
        {
            var displays=data.Displays.ToArray();
            Add(right,"Outside destination: "+(displays.FirstOrDefault(d=>d.Id==preset.OutsideMonitor)?.Name??"Unavailable"),async ()=>{
                int i=Pick("Outside destination","Choose a connected monitor.",displays.Select(d=>d.Name).ToArray());
                if(i>=0)await Edit(preset with{OutsideMonitor=displays[i].Id});
            },displays.Length>0);
        }
        Choice(right,"Missing display",Enum.GetValues<MissingMonitorPolicy>(),preset.Missing,next=>Edit(preset with{Missing=next}));
        Choice(right,"Late windows",Enum.GetValues<LatePolicy>(),preset.Late,next=>Edit(preset with{Late=next}));
        Choice(right,"Undo snapshot",new[]{true,false},preset.Undo,next=>Edit(preset with{Undo=next}));
        Add(right,"Gap ("+preset.Gap+" px)",async ()=>{
            var input=Editor.Edit("Layout gap","Pixels between zones",new[]{("Gap",preset.Gap.ToString(CultureInfo.InvariantCulture))},dark);
            if(input is not null)await Edit(preset with{Gap=Number(input[0],0,200)});
        });
        Add(right,"Focus: "+(preset.Focus is { } focus?ProfileLabel(focus):"None"),async ()=>{
            int i=Pick("Focus after Apply","Optional foreground activation after all placements.",new[]{"No focus"}.Concat(assigned.Select(ProfileLabel)).ToArray());
            if(i>=0)await Edit(preset with{Focus=i==0?null:assigned[i-1]});
        });
    }
    private async Task Select(WorkspacePreset preset)
    {
        if(draft is not null&&draft.Preset.Id!=preset.Id)
        {
            if(!DialogTheme.Message("Discard current draft","Switching presets discards the current autosaved draft. Save it first to keep its changes.",dark,true)){Render();return;}
            Guid id=draft.Preset.Id;
            await worker.RunAsync(()=>service.Discard(id),Token);draft=null;changed();
            data=await worker.RunAsync(()=>data.WithState(service.State()),Token);
        }
        selected=preset;zoneId=null;monitorId=null;showLive=false;advancedOptions=monitorOptions=zoneOptions=false;undoEdits.Clear();redoEdits.Clear();Render();
    }
    private bool ReplaceDraft()=>draft is null||DialogTheme.Message("Replace draft","The unsaved draft will be replaced. Save it first to keep its changes.",dark,true);
    private string? AskName(string heading,string value="")
    {
        var input=Editor.Edit(heading,"Enter a preset name.",new[]{("Name",value)},dark);
        return input is null?null:input[0].Trim();
    }
    private async Task NewPreset()
    {
        if(!ReplaceDraft())return;
        var name=AskName("New preset");if(name is null)return;
        await StartDraft(WorkspaceService.Empty(name,data.Displays));
    }
    private async Task StartDraft(WorkspacePreset preset)
    {
        await worker.RunAsync(()=>service.Draft(preset,0,data.Displays),Token);
        draft=new(preset,0);selected=null;zoneId=null;monitorId=null;showLive=false;advancedOptions=monitorOptions=zoneOptions=false;undoEdits.Clear();redoEdits.Clear();changed();await Refresh(false);Navigate("Workspace");
    }
    private async Task Capture()
    {
        if(!ReplaceDraft())return;
        var name=AskName("Capture current named windows","Captured layout");if(name is null)return;
        var preset=await worker.RunAsync(()=>service.Capture(name),Token);
        draft=new(preset,0);selected=null;zoneId=null;monitorId=null;showLive=false;advancedOptions=monitorOptions=zoneOptions=false;undoEdits.Clear();redoEdits.Clear();changed();await Refresh(false);Navigate("Workspace");
    }
    private async Task Duplicate()
    {
        if(Current is not { } preset||!ReplaceDraft())return;
        var name=AskName("Duplicate preset",preset.Name+" copy");if(name is null)return;
        await StartDraft(preset with{Id=Guid.NewGuid(),Name=name,Revision=0,Layouts=preset.Layouts.Select(m=>m with{Zones=m.Zones.Select(z=>z with{Id=Guid.NewGuid()}).ToList()}).ToList()});
    }
    private async Task RenamePreset()
    {
        if(Current is not { } preset)return;
        var name=AskName("Rename preset",preset.Name);if(name is not null)await Edit(preset with{Name=name});
    }
    private async Task DeletePreset()
    {
        if(selected is not { } preset)return;
        if(!DialogTheme.Message("Delete preset","Delete "+preset.Name+"? Windows will not be moved.",dark,true))return;
        await worker.RunAsync(()=>service.Delete(preset.Id,preset.Revision),Token);
        if(draft?.Preset.Id==preset.Id)draft=null;selected=null;undoEdits.Clear();redoEdits.Clear();changed();await Refresh();
    }
    private async Task Edit(WorkspacePreset next,bool history=true)
    {
        var current=Current??throw new InvalidOperationException("Create a preset first.");
        long revision=draft?.BaseRevision??selected?.Revision??0;
        await worker.RunAsync(()=>service.Draft(next,revision,data.Displays),Token);
        if(history)
        {
            undoEdits.Push(current);redoEdits.Clear();
            if(undoEdits.Count>100){var keep=undoEdits.Take(100).Reverse().ToArray();undoEdits.Clear();foreach(var p in keep)undoEdits.Push(p);}
        }
        draft=new(next,revision);data=await worker.RunAsync(()=>data.WithState(service.State()),Token);changed();Render();
    }
    private async Task EditHistory(bool undo)
    {
        var source=undo?undoEdits:redoEdits;var target=undo?redoEdits:undoEdits;
        if(source.Count==0||Current is not { } current)return;
        var next=source.Peek();await Edit(next,false);source.Pop();target.Push(current);RenderProperties();
    }
    private async Task Save()
    {
        if(draft is not { } pending){status.Text="No draft changes to save.";return;}
        selected=await worker.RunAsync(()=>service.Save(pending),Token);
        draft=null;undoEdits.Clear();redoEdits.Clear();changed();await Refresh();
    }
    private async Task Discard()
    {
        if(draft is null)return;
        if(!DialogTheme.Message("Discard draft","Discard unsaved layout changes?",dark,true))return;
        Guid id=draft.Preset.Id;await worker.RunAsync(()=>service.Discard(id),Token);
        draft=null;undoEdits.Clear();redoEdits.Clear();changed();await Refresh();
    }
    private async Task Apply()
    {
        if(draft is not null){status.Text="Save or discard the draft before applying.";return;}
        if(selected is not { } preset)return;
        var preview=await worker.RunAsync(()=>service.Preview(preset.Id,preset.Revision),Token);
        string message=$"{preview.Placements.Count} planned placement(s), {preview.Skipped.Count} skipped. Only verified windows on the current desktop are eligible.\n"+
            string.Join("\n",preview.Placements.Select(p=>ProfileLabel(p.ProfileId)+": "+(p.Minimize?"Minimize":$"{p.Target.Width}×{p.Target.Height} @ {p.Target.Left},{p.Target.Top}")).Concat(preview.Skipped.Select(s=>ProfileLabel(s.ProfileId)+": "+s.Reason)));
        if(!DialogTheme.Message("Apply "+preset.Name,message,dark,true))return;
        var report=await worker.RunAsync(()=>service.Apply(preset.Id,preset.Revision,Token),Token);
        changed();await Refresh(afterOperation:true);
        if(!closed)DialogTheme.Message(report.Complete?"Layout applied":"Layout partially applied",Report(report),dark);
    }
    private string Report(LayoutReport report)=>string.Join("\n",report.Results.Select(r=>ProfileLabel(r.ProfileId)+": "+r.Status+(r.Reason is null?"":" — "+r.Reason)))+(report.Canceled?"\nCanceled.":"");
    private async Task UndoApply()
    {
        if(!DialogTheme.Message("Undo last Apply","Restore the verified original windows and placements?",dark,true))return;
        var errors=await worker.RunAsync(()=>service.Undo(Token),Token);
        changed();await Refresh(afterOperation:true);
        if(!closed)DialogTheme.Message("Undo",errors.Count==0?"Verified windows restored.":string.Join("\n",errors),dark);
    }
    private async Task Import()
    {
        if(!ReplaceDraft())return;
        var dialog=new OpenFileDialog{Filter="Workspace preset (*.json)|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        var preset=await worker.RunAsync(()=>service.Import(dialog.FileName),Token);
        draft=new(preset,0);selected=null;undoEdits.Clear();redoEdits.Clear();changed();await Refresh();
    }
    private async Task Export()
    {
        if(draft is not null){status.Text="Save the preset before exporting.";return;}
        if(selected is not { } preset)return;
        var dialog=new SaveFileDialog{Filter="Workspace preset (*.json)|*.json",FileName="workspace-preset.json"};
        if(dialog.ShowDialog(this)!=true)return;
        await worker.RunAsync(()=>service.Export(preset.Id,preset.Revision,dialog.FileName),Token);
        status.Text="Preset exported without live identities or application paths.";
    }
    private Task RenameSelected()=>RenameRow(Row());
    private async Task RenameRow(InventoryRow row)
    {
        var input=Editor.Edit("Name window",row.Label+(row.Live is { } observed&&(observed.Restricted||observed.Key.Started<=0)?" · Local name only":""),new[]{("Alias",row.Details.Alias),("Group",row.Details.Group)},dark);
        if(input is null)return;
        if(row.Live is { } live)
        {
            if(live.Restricted||live.Key.Started<=0)await worker.RunAsync(()=>service.NameLocal(live,input[0],input[1]),Token);
            else await worker.RunAsync(()=>service.Name(live,input[0],input[1]),Token);
        }
        else if(row.Profile is { } profile)await worker.RunAsync(()=>service.RenameProfile(profile.Id,input[0],input[1]),Token);
        changed();await Refresh();
    }
    private Task FocusSelected()=>FocusRow(Row());
    private async Task FocusRow(InventoryRow row)
    {
        var live=row.Live??throw new InvalidOperationException("Window is unavailable.");
        await worker.RunAsync(()=>service.Focus(live),Token);changed();
    }
    private async Task AssignSelected()
    {
        if(zoneId is not { } id)throw new InvalidOperationException("Choose a target zone on the map.");
        await Assign(Row(),id);
    }
    private async Task DropOnMonitor(DisplayReference display,InventoryRow row)
    {
        var preset=Current??throw new InvalidOperationException("Create a preset before assigning windows.");
        var layout=preset.Layouts.FirstOrDefault(m=>m.MonitorId==display.Id);
        if(layout is null)
        {
            layout=new(display.Id,LayoutMode.Grid,1,1,WorkspaceGeometry.Grid(1,1));
            preset=preset with{Layouts=preset.Layouts.Append(layout).ToList()};
        }
        else if(layout.Zones.Count==0)
        {
            var next=layout with{Zones=WorkspaceGeometry.Grid(1,1)};
            preset=preset with{Layouts=preset.Layouts.Select(m=>m.MonitorId==layout.MonitorId?next:m).ToList()};
            layout=next;
        }
        Zone zone;
        if(layout.Zones.Count==1)zone=layout.Zones[0];
        else
        {
            int i=Pick("Choose target zone","Drop onto a specific zone or choose its destination here.",layout.Zones.Select((z,index)=>$"Zone {index+1} · {z.Stack.Count} windows").ToArray());
            if(i<0)return;zone=layout.Zones[i];
        }
        await Assign(row,zone.Id,preset);
    }
    private async Task Assign(InventoryRow row,Guid destination,WorkspacePreset? proposed=null)
    {
        var preset=proposed??Current??throw new InvalidOperationException("Create a preset first.");
        var zone=preset.Layouts.SelectMany(m=>m.Zones).SingleOrDefault(z=>z.Id==destination)??throw new InvalidOperationException("Zone unavailable.");
        if(row.Live is { } live&&(data.Ignored(live)||live.Restricted||live.Key.Started<=0)||row.Profile is { } ignoredProfile&&data.Ignored(ignoredProfile))throw new InvalidOperationException("Ignored or restricted windows cannot be assigned.");
        string mode=zoneId==destination?dropMode:"Stack";
        if(zoneId!=destination)dropMode="Stack";
        if(row.Profile is null&&zone.Stack.Count>0&&mode=="Swap")throw new InvalidOperationException("Swap requires a profile already assigned to another zone.");
        Guid? profileId=row.Profile?.Id;
        if(profileId is { } existing&&zone.Stack.Contains(existing)){await Edit(preset with{Layouts=preset.Layouts.Select(m=>m with{Zones=m.Zones.Select(z=>z.Id==destination?z with{Active=existing}:z).ToList()}).ToList()});return;}
        if(zone.Stack.Count>0&&mode=="Split")
        {
            var pair=WorkspaceGeometry.Split(zone,true);
            preset=preset with{Layouts=preset.Layouts.Select(m=>m with{Zones=m.Zones.SelectMany(z=>z.Id==zone.Id?new[]{pair.First,pair.Second}:new[]{z}).ToList()}).ToList()};
            destination=pair.Second.Id;
        }
        else if(zone.Stack.Count>0&&mode=="Swap")
        {
            var old=preset.Layouts.SelectMany(m=>m.Zones).FirstOrDefault(z=>z.Stack.Contains(profileId!.Value));
            if(old is null)throw new InvalidOperationException("Swap requires a window already assigned to another zone.");
            Guid other=zone.Active??zone.Stack[^1];
            zoneId=destination;monitorId=preset.Layouts.Single(m=>m.Zones.Any(z=>z.Id==destination)).MonitorId;
            await Edit(WorkspaceGeometry.Swap(preset,profileId!.Value,other));return;
        }
        if(profileId is { } existingId)
        {
            zoneId=destination;monitorId=preset.Layouts.Single(m=>m.Zones.Any(z=>z.Id==destination)).MonitorId;
            await Edit(WorkspaceGeometry.Assign(preset,existingId,destination));changed();await Refresh();return;
        }
        if(row.Live is not { } unnamed)throw new InvalidOperationException("Window unavailable.");
        var input=Editor.Edit("Assign window","Confirm the identity and optionally enter a private name.",new[]{("Alias",row.Details.Alias),("Group",row.Details.Group)},dark);
        if(input is null)return;
        var current=Current??throw new InvalidOperationException("Create a preset first.");
        long revision=draft?.BaseRevision??selected?.Revision??0;
        var assigned=await worker.RunAsync(()=>service.AssignNew(unnamed,input[0],input[1],preset,revision,destination,data.Displays),Token);
        zoneId=destination;monitorId=assigned.Layouts.Single(m=>m.Zones.Any(z=>z.Id==destination)).MonitorId;
        undoEdits.Push(current);redoEdits.Clear();
        if(undoEdits.Count>100){var keep=undoEdits.Take(100).Reverse().ToArray();undoEdits.Clear();foreach(var previous in keep)undoEdits.Push(previous);}
        draft=new(assigned,revision);changed();await Refresh();
    }
    private async Task BindSelected()
    {
        var profile=Row().Profile??throw new InvalidOperationException("Select the durable profile. Unavailable profiles are shown in Inbox.");
        var matches=data.Matches().FirstOrDefault(m=>m.ProfileId==profile.Id)?.Candidates??Array.Empty<Identity>();
        var candidates=data.Windows.Where(w=>!data.Ignored(w)&&w.Key.Started>0&&!w.Restricted&&data.Profile(w) is null).OrderByDescending(w=>matches.Any(k=>k.SameWindow(w.Key))).ToArray();
        var labels=candidates.Select(w=>w.Title+" · "+w.App+" · M"+(w.Monitor?.Number.ToString()??"?")+" · "+w.Key.Handle.ToInt64().ToString("X")).ToArray();
        var index=Pick("Bind "+ProfileLabel(profile),"Select the exact live window. Titles alone are never used for automatic binding.",labels);
        if(index<0||!DialogTheme.Message("Confirm binding","Bind "+ProfileLabel(profile)+" to "+labels[index]+"?",dark,true))return;
        await worker.RunAsync(()=>service.Bind(profile.Id,candidates[index]),Token);changed();await Refresh();
    }
    private int Pick(string heading,string detail,IReadOnlyList<string> labels)
    {
        if(labels.Count==0){status.Text="No eligible choices.";return -1;}
        var dialog=new Window{Title=heading,Width=620,Height=430,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        var dock=new DockPanel{Margin=new Thickness(14)};dialog.Content=dock;
        var text=new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(text,Dock.Top);dock.Children.Add(text);
        var controls=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(controls,Dock.Bottom);dock.Children.Add(controls);
        var list=new ListBox{ItemsSource=labels,SelectedIndex=0};dock.Children.Add(list);
        var accept=new Button{Content="Confirm",IsDefault=true,Margin=new Thickness(4),Padding=new Thickness(10,6,10,6)};
        accept.Click+=(_,_)=>{if(list.SelectedIndex>=0)dialog.DialogResult=true;};
        controls.Children.Add(new Button{Content="Cancel",IsCancel=true,Margin=new Thickness(4),Padding=new Thickness(10,6,10,6)});controls.Children.Add(accept);
        DialogTheme.Apply(dialog,dark);
        list.Style=(Style)dialog.Resources[typeof(ListBox)];list.ItemContainerStyle=(Style)dialog.Resources[typeof(ListBoxItem)];
        return dialog.ShowDialog()==true?list.SelectedIndex:-1;
    }
    private async Task UnbindSelected()
    {
        var profile=Row().Profile??throw new InvalidOperationException("Select a profile.");
        if(!DialogTheme.Message("Unbind profile","Keep the profile and all preset references, but remove its live binding?",dark,true))return;
        await worker.RunAsync(()=>service.Unbind(profile.Id),Token);changed();await Refresh();
    }
    private async Task DeleteProfile()
    {
        var profile=Row().Profile??throw new InvalidOperationException("Select a profile.");
        if(!DialogTheme.Message("Delete durable profile","Delete "+ProfileLabel(profile)+" and remove its references from every preset? The real window is not closed.",dark,true))return;
        await worker.RunAsync(()=>service.DeleteProfile(profile.Id),Token);changed();await Refresh();
    }
    private async Task IgnoreSelected()=>await IgnoreByRule(Row());
    private async Task IgnoreByRule(InventoryRow row)
    {
        var live=row.Live??throw new InvalidOperationException("Select a live window.");
        var kinds=Enum.GetValues<IgnoreKind>().Where(k=>k!=IgnoreKind.LiveWindow||CanEditLocal(row)).ToArray();
        int index=Pick("Ignore window","Choose rule scope. All matching windows will be excluded from normal search and layout execution.",kinds.Select(k=>k switch{IgnoreKind.LiveWindow=>"This window only",IgnoreKind.Application=>"Application",IgnoreKind.Class=>"Window class",_=>"Title pattern"}).ToArray());
        if(index<0)return;
        string? pattern=null;
        if(kinds[index]==IgnoreKind.TitlePattern)
        {
            var input=Editor.Edit("Title pattern","Use * and ? as wildcards; other characters are literal.",new[]{("Pattern","")},dark);
            if(input is null)return;pattern=input[0];
        }
        var kind=kinds[index];
        string value=kind switch{IgnoreKind.Application=>live.Path??live.App,IgnoreKind.Class=>live.WindowClass,IgnoreKind.TitlePattern=>pattern??"",_=>live.Key.RecordKey};
        int count=kind==IgnoreKind.LiveWindow?1:data.Windows.Count(w=>WorkspaceMatching.IsIgnored(new[]{new IgnoreRule(Guid.Empty,kind,value)},w.Key,w.Path??w.App,w.WindowClass,w.Title));
        if(!DialogTheme.Message("Confirm ignore rule",$"{kind} · {value}\nMatches {count} currently discovered window(s). Existing preset references remain.",dark,true))return;
        await worker.RunAsync(()=>service.Ignore(live,kind,pattern),Token);changed();await Refresh();
    }
    private async Task IgnoreOne(InventoryRow row)
    {
        var live=row.Live??throw new InvalidOperationException("Select a live window.");
        await worker.RunAsync(()=>service.Ignore(live,IgnoreKind.LiveWindow),Token);
        changed();await Refresh();
        if(!closed)status.Text="Window ignored. Restore it from the Ignored section.";
    }
    private async Task RestoreOne(InventoryRow row)
    {
        var live=row.Live??throw new InvalidOperationException("Select an ignored live window.");
        var rules=data.MatchingRules(live);
        if(rules.Count==0&&live.Local?.Ignored!=true)throw new InvalidOperationException("No matching ignore rules. Refresh.");
        if(rules.Any(r=>r.Kind!=IgnoreKind.LiveWindow))
        {
            string detail="This window is excluded by a broader rule. Restoring it removes the following matching rules and may also restore other windows:\n"+
                string.Join("\n",rules.Select(r=>r.Kind+" · "+r.Pattern));
            if(!DialogTheme.Message("Restore ignored window",detail,dark,true))return;
        }
        await worker.RunAsync(()=>service.RestoreIgnored(live,rules.Select(r=>r.Id).ToArray()),Token);
        changed();await Refresh();
        if(!closed)status.Text="Window restored to the normal inventory.";
    }
    private async Task ApproveLate()
    {
        var live=Row().Live??throw new InvalidOperationException("Select a live window.");
        var suggestion=WorkspaceService.Suggestions(data).FirstOrDefault(s=>s.Key==live.Key)
            ??throw new InvalidOperationException("This window has no pending layout suggestion.");
        if(!DialogTheme.Message("Approve late window","Place the selected window into the already applied preset without activating it?",dark,true))return;
        var report=await worker.RunAsync(()=>service.ApplyLate(suggestion,true),Token);
        changed();await Refresh();
        if(!closed)DialogTheme.Message("Late window",Report(report),dark);
    }
    private async Task Acknowledge()
    {
        var keys=windows.Items.OfType<ListBoxItem>().Select(i=>i.Tag).OfType<InventoryRow>().Where(row=>row.Live is not null).Select(row=>row.Live!.Key).ToArray();
        await worker.RunAsync(()=>service.Acknowledge(keys),Token);await Refresh();
    }
    private void RenderRules(Panel panel)
    {
        if(data.State.IgnoreRules.Count==0)Hint(panel,"No ignore rules. Select a window in Windows to create one.");
        foreach(var rule in data.State.IgnoreRules)
        {
            int matching=data.Windows.Count(w=>WorkspaceMatching.IsIgnored(new[]{rule with{Enabled=true}},w.Key,w.Path??w.App,w.WindowClass,w.Title));
            Label(panel,$"{rule.Kind} · {rule.Pattern} · {matching} match(es)"+(rule.Enabled?"":" · disabled"));
            var actions=new WrapPanel();panel.Children.Add(actions);
            Add(actions,rule.Enabled?"Disable":"Enable",async ()=>{await worker.RunAsync(()=>service.SetRule(rule with{Enabled=!rule.Enabled}),Token);changed();await Refresh();});
            Add(actions,"Edit",async ()=>{
                var value=Editor.Edit("Edit rule","Preview is refreshed after saving.",new[]{("Pattern",rule.Pattern)},dark);
                if(value is not null)
                {
                    var updated=rule with{Pattern=value[0]};
                    int count=data.Windows.Count(w=>WorkspaceMatching.IsIgnored(new[]{updated with{Enabled=true}},w.Key,w.Path??w.App,w.WindowClass,w.Title));
                    if(!DialogTheme.Message("Confirm rule edit",$"Updated rule matches {count} current window(s).",dark,true))return;
                    await worker.RunAsync(()=>service.SetRule(updated),Token);changed();await Refresh();
                }
            });
            Add(actions,"Remove",async ()=>{await worker.RunAsync(()=>service.RemoveRule(rule.Id),Token);changed();await Refresh();});
        }
    }
    private Task ReplaceLayout(MonitorLayout layout)
    {
        var preset=Current??throw new InvalidOperationException("No preset selected.");
        return Edit(preset with{Layouts=preset.Layouts.Select(m=>m.MonitorId==layout.MonitorId?layout:m).ToList()});
    }
    private Task ReplaceZone(string display,Zone zone)
    {
        var layout=Current?.Layouts.Single(m=>m.MonitorId==display)??throw new InvalidOperationException("Monitor layout unavailable.");
        return ReplaceLayout(layout with{Zones=layout.Zones.Select(z=>z.Id==zone.Id?zone:z).ToList()});
    }
    private static int Number(string value,int min,int max)
    {
        if(!int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int result)||result<min||result>max)throw new InvalidDataException($"Enter an integer from {min} to {max}.");
        return result;
    }
    private static double Decimal(string value)
    {
        if(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double result)||!double.IsFinite(result))throw new InvalidDataException("Enter a finite number using a decimal point.");
        return result;
    }
    private static List<double>? Weights(string value,int count)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        var result=value.Split(',').Select(Decimal).ToList();WorkspaceGeometry.ValidateWeights(count,result);return result;
    }
    private async Task GridEdit(MonitorLayout layout)
    {
        var input=Editor.Edit("Grid geometry","Changing grid dimensions redistributes existing stacks by their previous zone centers.",
            new[]{("Rows (1–5)",layout.Rows.ToString()),("Columns (1–5)",layout.Columns.ToString()),
            ("Row weights (comma-separated)",layout.RowWeights is null?"":string.Join(",",layout.RowWeights.Select(v=>v.ToString(CultureInfo.InvariantCulture)))),
            ("Column weights (comma-separated)",layout.ColumnWeights is null?"":string.Join(",",layout.ColumnWeights.Select(v=>v.ToString(CultureInfo.InvariantCulture))))},dark);
        if(input is null)return;
        int rows=Number(input[0],1,5),columns=Number(input[1],1,5);
        var rw=Weights(input[2],rows);var cw=Weights(input[3],columns);
        var zones=WorkspaceGeometry.Grid(rows,columns,rw,cw);
        foreach(var old in layout.Zones.Where(z=>z.Stack.Count>0))
        {
            double x=old.Rect.X+old.Rect.Width/2,y=old.Rect.Y+old.Rect.Height/2;
            int index=zones.FindIndex(z=>x>=z.Rect.X&&x<=z.Rect.X+z.Rect.Width&&y>=z.Rect.Y&&y<=z.Rect.Y+z.Rect.Height);
            if(index<0)throw new InvalidDataException("Unable to redistribute a zone.");
            zones[index]=zones[index] with{Stack=zones[index].Stack.Concat(old.Stack).ToList(),Active=zones[index].Active??old.Active};
        }
        zoneId=null;await ReplaceLayout(layout with{Mode=LayoutMode.Grid,Rows=rows,Columns=columns,RowWeights=rw,ColumnWeights=cw,Zones=zones});
    }
    private async Task Coordinates(MonitorLayout layout,Zone zone)
    {
        string Format(double value)=>(value*100).ToString("0.####",CultureInfo.InvariantCulture);
        var input=Editor.Edit("Zone coordinates","Percentages relative to the monitor work area. Freeform mode allows overlap.",
            new[]{("X",Format(zone.Rect.X)),("Y",Format(zone.Rect.Y)),("Width",Format(zone.Rect.Width)),("Height",Format(zone.Rect.Height))},dark);
        if(input is null)return;
        var rect=new NormalRect(Decimal(input[0])/100,Decimal(input[1])/100,Decimal(input[2])/100,Decimal(input[3])/100);
        await ReplaceZone(layout.MonitorId,zone with{Rect=layout.Snap?Snap(rect,layout):rect});
    }
    private Task Split(MonitorLayout layout,Zone zone,bool vertical)
    {
        var pair=WorkspaceGeometry.Split(zone,vertical);
        return ReplaceLayout(layout with{Zones=layout.Zones.SelectMany(z=>z.Id==zone.Id?new[]{pair.First,pair.Second}:new[]{z}).ToList()});
    }
    private async Task Merge(MonitorLayout layout,Zone zone)
    {
        var others=layout.Zones.Where(z=>z.Id!=zone.Id).ToArray();
        int i=Pick("Merge zones","Select an adjacent zone.",others.Select(z=>z.Stack.Count+" windows · "+z.Rect).ToArray());
        if(i<0)return;
        var merged=WorkspaceGeometry.Merge(new[]{zone,others[i]});zoneId=merged.Id;
        await ReplaceLayout(layout with{Zones=layout.Zones.Where(z=>z.Id!=zone.Id&&z.Id!=others[i].Id).Append(merged).ToList()});
    }
    private async Task DeleteZone(MonitorLayout layout,Zone zone)
    {
        if(zone.Stack.Count>0&&!DialogTheme.Message("Delete zone","Unassign the windows in this zone?",dark,true))return;
        var preset=Current??throw new InvalidOperationException("No preset selected.");
        foreach(var id in zone.Stack)preset=WorkspaceGeometry.Assign(preset,id,null);
        await Edit(preset with{Layouts=preset.Layouts.Select(m=>m.MonitorId==layout.MonitorId?m with{Zones=m.Zones.Where(z=>z.Id!=zone.Id).ToList()}:m).ToList()});
    }
    private Task Reorder(MonitorLayout layout,Zone zone,Guid id,int direction)
    {
        var stack=zone.Stack.ToList();int index=stack.IndexOf(id),next=index+direction;
        if(index<0||next<0||next>=stack.Count)return Task.CompletedTask;
        (stack[index],stack[next])=(stack[next],stack[index]);
        return ReplaceZone(layout.MonitorId,zone with{Stack=stack});
    }
    private async Task Remap(MonitorLayout layout)
    {
        var preset=Current??throw new InvalidOperationException("No preset selected.");
        var targets=data.Displays.Where(d=>!preset.Layouts.Any(m=>m.MonitorId==d.Id)).ToArray();
        int i=Pick("Map disconnected monitor","Choose an unused connected display.",targets.Select(d=>d.Name+" · "+d.Bounds.Width+"×"+d.Bounds.Height).ToArray());
        if(i<0)return;
        monitorId=targets[i].Id;
        await Edit(preset with{Layouts=preset.Layouts.Select(m=>m.MonitorId==layout.MonitorId?m with{MonitorId=targets[i].Id}:m).ToList(),
            OutsideMonitor=preset.OutsideMonitor==layout.MonitorId?targets[i].Id:preset.OutsideMonitor});
    }
    private async Task LiveStack(Guid zone,int direction)
    {
        await worker.RunAsync(()=>service.Stack(direction,selectedZone:zone),Token);changed();await Refresh();
    }
}
