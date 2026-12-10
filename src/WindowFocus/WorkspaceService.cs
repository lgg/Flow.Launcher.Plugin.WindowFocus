using System.IO;
using System.Text.Json;

namespace WindowFocus;

internal sealed class WorkspaceInventory
{
    public WorkspaceState State {get;}
    public IReadOnlyList<OpenWindow> Windows {get;}
    public IReadOnlyList<DisplayReference> Displays {get;}
    private readonly Dictionary<Guid,DurableProfile> byId;
    private readonly Dictionary<string,DurableProfile> byBinding;
    private readonly HashSet<Identity> ignored;
    private readonly HashSet<string> reviewed,visible,available,ignoredBindings;
    private readonly HashSet<Guid> assigned;
    private readonly IReadOnlyList<BindingResolution> matches;
    public WorkspaceInventory(WorkspaceState state,IReadOnlyList<OpenWindow> windows,IReadOnlyList<DisplayReference> displays)
    {
        State=state;Windows=windows;Displays=displays;
        byId=state.Profiles.ToDictionary(p=>p.Id);
        byBinding=state.Profiles.Where(p=>p.Binding is not null).ToDictionary(p=>p.Binding!);
        ignored=windows.Where(w=>w.Local?.Ignored==true||WorkspaceMatching.IsIgnored(state.IgnoreRules,w.Key,w.Path??w.App,w.WindowClass,w.Title)).Select(w=>w.Key).ToHashSet();
        ignoredBindings=windows.Where(w=>Ignored(w)&&w.Key.Marker>0).Select(w=>w.Key.RecordKey).ToHashSet(StringComparer.Ordinal);
        reviewed=state.Acknowledged.ToHashSet(StringComparer.Ordinal);
        assigned=state.Presets.SelectMany(p=>p.Layouts).SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).ToHashSet();
        visible=windows.Where(w=>!Ignored(w)&&w.Key.Marker>0).Select(w=>w.Key.RecordKey).ToHashSet(StringComparer.Ordinal);
        available=windows.Where(w=>!Ignored(w)&&!w.Restricted&&w.CurrentDesktop==true&&w.Key.Marker>0).Select(w=>w.Key.RecordKey).ToHashSet(StringComparer.Ordinal);
        matches=WorkspaceMatching.Resolve(state.Profiles,windows.Where(w=>!Ignored(w)&&!w.Restricted)
            .Select(w=>new WindowEvidence(w.Key,w.Path??w.App,w.WindowClass)).ToArray());
    }
    public bool Ignored(OpenWindow w)=>ignored.Contains(w.Key);
    public IReadOnlyList<IgnoreRule> MatchingRules(OpenWindow w)=>State.IgnoreRules.Where(r=>r.Enabled&&WorkspaceMatching.IsIgnored(new[]{r},w.Key,w.Path??w.App,w.WindowClass,w.Title)).ToArray();
    public DurableProfile? Profile(OpenWindow w)=>w.Key.Marker==0?null:byBinding.GetValueOrDefault(w.Key.RecordKey);
    public DurableProfile? Profile(Guid id)=>byId.GetValueOrDefault(id);
    public bool Ignored(DurableProfile p)=>p.Binding is { } binding&&ignoredBindings.Contains(binding);
    public bool Visible(DurableProfile p)=>p.Binding is { } binding&&visible.Contains(binding);
    public bool Available(Guid id)=>Profile(id)?.Binding is { } binding&&available.Contains(binding);
    public bool New(OpenWindow w)=>w.Key.Started>0&&!reviewed.Contains(w.Key.Observation.RecordKey);
    public bool Assigned(Guid id)=>assigned.Contains(id);
    public IReadOnlyList<BindingResolution> Matches()=>matches;
    public WorkspaceInventory WithState(WorkspaceState state)=>new(state,Windows,Displays);
}
internal sealed record PresetBundle(int Schema,WorkspacePreset Preset,List<DurableProfile> Profiles,List<DisplayReference> Displays);
internal sealed partial class WorkspaceService(Profiles profiles,DesktopService desktops,Func<(IReadOnlyList<OpenWindow> Windows,IReadOnlyList<Monitor> Monitors)> refresh,ObservedWindows observations)
{
    public WorkspaceInventory Read()
    {
        var live=refresh();
        return new(profiles.ReadWorkspace(),live.Windows,WorkspaceNative.Displays(live.Monitors,profiles));
    }
    public WorkspaceState State()=>profiles.ReadWorkspace();
    public static WorkspacePreset Empty(string name,IReadOnlyList<DisplayReference> displays)=>new(Guid.NewGuid(),name.Trim(),0,
        displays.Select(d=>new MonitorLayout(d.Id,LayoutMode.Grid,1,1,WorkspaceGeometry.Grid(1,1))).ToList());

    public void Draft(WorkspacePreset preset,long baseRevision,IReadOnlyList<DisplayReference>? displays=null)
        =>profiles.EditWorkspace(state=>SetDraft(state,preset,baseRevision,displays));
    private static void SetDraft(WorkspaceState state,WorkspacePreset preset,long baseRevision,IReadOnlyList<DisplayReference>? displays)
    {
        var current=state.Presets.FirstOrDefault(p=>p.Id==preset.Id);
        if(current is not null&&current.Revision!=baseRevision||current is null&&baseRevision!=0)
            throw new InvalidOperationException("The saved preset changed. Reload or discard the draft.");
        state.Draft=new(preset,baseRevision);
        if(displays is not null)state.RememberDisplays(displays);
    }
    public WorkspacePreset AssignNew(OpenWindow window,string alias,string group,WorkspacePreset preset,long baseRevision,Guid destination,IReadOnlyList<DisplayReference> displays)
    {
        var live=Current(window);
        var bound=WindowActions.Bind(live);
        WorkspacePreset? result=null;
        profiles.EditWorkspace(state=>{
            if(state.Profiles.Any(p=>p.Binding==bound.Key.RecordKey))throw new InvalidOperationException("This window already has a profile. Refresh the inventory.");
            var id=Guid.NewGuid();
            var next=WorkspaceGeometry.Assign(preset,id,destination);
            WorkspaceMatching.ResetBindingState(state,id,null,bound.Key.RecordKey);
            state.Profiles.Add(new(id,new Profile(alias.Trim(),group.Trim()),bound.Key.RecordKey,bound.Path??bound.App,bound.WindowClass));
            SetDraft(state,next,baseRevision,displays);
            result=next;
        });
        if(live.ObservationId!=Guid.Empty)observations.Edit(live.ObservationId,live.Key,x=>x with{Details=null});
        return result??throw new InvalidOperationException("Assignment was not saved.");
    }
    public WorkspacePreset Save(WorkspaceDraft draft)
    {
        WorkspacePreset? saved=null;
        profiles.EditWorkspace(state=>{
            if(state.Draft is not { } persisted||persisted.Preset.Id!=draft.Preset.Id||persisted.BaseRevision!=draft.BaseRevision||
                JsonSerializer.Serialize(persisted.Preset)!=JsonSerializer.Serialize(draft.Preset))
                throw new InvalidOperationException("The draft changed. Reopen Workspace before saving.");
            var current=state.Presets.FirstOrDefault(p=>p.Id==draft.Preset.Id);
            if(current is not null&&current.Revision!=draft.BaseRevision||current is null&&draft.BaseRevision!=0)
                throw new InvalidOperationException("The saved preset changed. Reload or discard the draft.");
            var next=draft.Preset with{Revision=checked((current?.Revision??0)+1),Name=draft.Preset.Name.Trim()};
            saved=next;
            state.Presets.RemoveAll(p=>p.Id==draft.Preset.Id);
            state.Presets.Add(next);
            state.Draft=null;
            if(state.ActivePreset==next.Id)ClearActive(state);
        });
        return saved??throw new InvalidOperationException("Preset was not saved.");
    }
    public void Discard(Guid id)=>profiles.EditWorkspace(state=>{
        if(state.Draft?.Preset.Id==id)state.Draft=null;
    });
    public void Delete(Guid id,long revision)
    {
        profiles.EditWorkspace(state=>{
            var preset=RequirePreset(state,id,revision);
            state.Presets.Remove(preset);
            if(state.Draft?.Preset.Id==id)state.Draft=null;
            if(state.ActivePreset==id)ClearActive(state);
        });
    }
    private static void ClearActive(WorkspaceState state)
    {
        state.ActivePreset=null;state.ActiveRevision=null;state.ActiveSession=Guid.NewGuid();state.Partial=false;state.LatePaused=false;state.SessionStacks.Clear();state.LateHandled.Clear();
    }
    private static WorkspacePreset RequirePreset(WorkspaceState state,Guid id,long revision)
    {
        return state.Presets.FirstOrDefault(p=>p.Id==id&&p.Revision==revision)??
            throw new InvalidOperationException("The preset has changed or been deleted. Select it again.");
    }
    public WorkspacePreset Capture(string name)
    {
        var data=Read();
        var layouts=new List<MonitorLayout>();
        foreach(var display in data.Displays)
        {
            var zones=new List<Zone>();
            foreach(var w in data.Windows.Where(w=>w.CurrentDesktop==true&&w.Monitor?.LayoutId==display.Id&&!data.Ignored(w)))
            {
                var profile=data.Profile(w);
                if(profile is null||w.Restricted||w.Key.Started<=0||!w.Bounds.Intersect(display.Work).Valid)continue;
                var rect=NormalRect.Capture(w.Bounds,display.Work);
                int index=zones.FindIndex(z=>z.Rect==rect);
                if(index<0)zones.Add(new(Guid.NewGuid(),rect,new(){profile.Id},profile.Id));
                else zones[index].Stack.Insert(0,profile.Id);
            }
            layouts.Add(new(display.Id,LayoutMode.Freeform,1,1,zones));
        }
        var preset=new WorkspacePreset(Guid.NewGuid(),name.Trim(),0,layouts);
        Draft(preset,0,data.Displays);
        return preset;
    }
    private OpenWindow ObserveCurrent(OpenWindow candidate,bool allowIgnored=false)
    {
        var data=Read();
        var live=data.Windows.FirstOrDefault(w=>w.ObservationId!=Guid.Empty&&w.ObservationId==candidate.ObservationId&&w.Key.SameWindow(candidate.Key));
        if(live is null||!allowIgnored&&data.Ignored(live))
            throw new InvalidOperationException("The selected window changed or is ignored. Refresh.");
        return live;
    }
    public Profile LocalNameDetails(OpenWindow candidate)
    {
        var live=ObserveCurrent(candidate);
        return live.Local?.Details??profiles.Get(live.Key);
    }
    public void NameLocal(OpenWindow candidate,string alias,string group)
    {
        var live=ObserveCurrent(candidate);
        var details=new Profile(alias.Trim(),group.Trim(),(live.Local?.Details??profiles.Get(live.Key)).Favorite);
        if(details.Alias.Length>120||details.Group.Length>120)throw new InvalidOperationException("Name and group must be at most 120 characters.");
        var existing=profiles.ReadWorkspace().Profiles.FirstOrDefault(p=>live.Key.Marker>0&&p.Binding==live.Key.RecordKey);
        if(existing is not null)
        {
            RenameProfile(existing.Id,details.Alias,details.Group);
            observations.Edit(live.ObservationId,live.Key,x=>x with{Details=null});
        }
        else observations.Edit(live.ObservationId,live.Key,x=>x with{Details=details});
    }
    public Guid Name(OpenWindow window,string alias,string group)
    {
        var live=Current(window);
        var bound=WindowActions.Bind(live);
        var data=profiles.ReadWorkspace();
        var existing=data.Profiles.FirstOrDefault(p=>p.Binding==bound.Key.RecordKey);
        Guid id=existing?.Id??Guid.NewGuid();
        profiles.EditWorkspace(state=>{
            int index=state.Profiles.FindIndex(p=>p.Id==id);
            var details=new Profile(alias.Trim(),group.Trim(),existing?.Details.Favorite??false);
            var profile=new DurableProfile(id,details,bound.Key.RecordKey,bound.Path??bound.App,bound.WindowClass);
            if(index<0){WorkspaceMatching.ResetBindingState(state,id,null,bound.Key.RecordKey);state.Profiles.Add(profile);}
            else state.Profiles[index]=profile;
        });
        if(live.ObservationId!=Guid.Empty)observations.Edit(live.ObservationId,live.Key,x=>x with{Details=null});
        return id;
    }
    public void RenameProfile(Guid id,string alias,string group)
    {
        profiles.EditWorkspace(state=>{
            int i=state.Profiles.FindIndex(p=>p.Id==id);
            if(i<0)throw new InvalidOperationException("Profile no longer exists.");
            state.Profiles[i]=state.Profiles[i] with{Details=state.Profiles[i].Details with{Alias=alias.Trim(),Group=group.Trim()}};
        });
    }
    public void Bind(Guid id,OpenWindow candidate)
    {
        var live=Current(candidate);
        if(live.Key.Marker>0&&profiles.ReadWorkspace().Profiles.Any(p=>p.Id!=id&&p.Binding==live.Key.RecordKey))throw new InvalidOperationException("This window is already bound to another profile.");
        var bound=WindowActions.Bind(live);
        profiles.EditWorkspace(state=>WorkspaceMatching.Bind(state,id,new(bound.Key,bound.Path??bound.App,bound.WindowClass)));
        if(live.ObservationId!=Guid.Empty)observations.Edit(live.ObservationId,live.Key,x=>x with{Details=null});
    }
    public void Unbind(Guid id)=>profiles.EditWorkspace(state=>WorkspaceMatching.Unbind(state,id));
    public void DeleteProfile(Guid id)
    {
        profiles.EditWorkspace(state=>{
            var removed=state.Profiles.SingleOrDefault(p=>p.Id==id)??throw new InvalidOperationException("Profile no longer exists.");
            WorkspaceMatching.ResetBindingState(state,id,removed.Binding,null);
            state.Profiles.Remove(removed);
            var draftBase=state.Presets.FirstOrDefault(p=>p.Id==state.Draft?.Preset.Id)?.Revision;
            for(int i=0;i<state.Presets.Count;i++)
            {
                var preset=state.Presets[i];
                if(preset.Layouts.SelectMany(m=>m.Zones).Any(z=>z.Stack.Contains(id)))
                    state.Presets[i]=WorkspaceGeometry.Assign(preset,id,null) with{Revision=checked(preset.Revision+1)};
            }
            if(state.Draft is { } draft)
            {
                var saved=state.Presets.FirstOrDefault(p=>p.Id==draft.Preset.Id);
                long revision=draftBase==draft.BaseRevision&&saved is not null?saved.Revision:draft.BaseRevision;
                state.Draft=new(WorkspaceGeometry.Assign(draft.Preset,id,null),revision);
            }
            if(state.ActivePreset is { } active&&!state.Presets.Any(p=>p.Id==active&&p.Revision==state.ActiveRevision))ClearActive(state);
        });
    }
    public void Ignore(OpenWindow candidate,IgnoreKind kind,string? pattern=null)
    {
        // Broad rules change settings only; even an elevated window can be excluded
        // without attempting to write a marker to its HWND.
        var live=kind==IgnoreKind.LiveWindow?ObserveCurrent(candidate):Read().Windows.FirstOrDefault(w=>
            w.Key.SameWindow(candidate.Key)&&w.Key.Marker==candidate.Key.Marker&&
            w.Title==candidate.Title&&w.WindowClass==candidate.WindowClass&&
            string.Equals(w.Path??w.App,candidate.Path??candidate.App,StringComparison.OrdinalIgnoreCase))
            ??throw new InvalidOperationException("The selected window changed. Refresh.");
        if(kind==IgnoreKind.LiveWindow&&live.Key.Marker==0)
        {
            observations.Edit(live.ObservationId,live.Key,x=>x with{Ignored=true});
            return;
        }
        string value=kind switch{
            IgnoreKind.LiveWindow=>live.Key.RecordKey,
            IgnoreKind.Application=>live.Path??live.App,
            IgnoreKind.Class=>live.WindowClass,
            IgnoreKind.TitlePattern=>pattern??throw new InvalidOperationException("Enter a title pattern."),
            _=>throw new InvalidOperationException("Invalid ignore rule.")
        };
        var rule=new IgnoreRule(Guid.NewGuid(),kind,value);
        profiles.EditWorkspace(state=>{
            if(!state.IgnoreRules.Any(r=>r.Enabled&&r.Kind==rule.Kind&&r.Pattern==rule.Pattern))state.IgnoreRules.Add(rule);
        });
    }
    public void RestoreIgnored(OpenWindow candidate,IReadOnlyList<Guid> expectedRules)
    {
        var live=ObserveCurrent(candidate,true);
        var data=Read();
        live=data.Windows.FirstOrDefault(w=>w.ObservationId==live.ObservationId)??throw new InvalidOperationException("The selected window changed. Refresh.");
        var rules=data.MatchingRules(live);
        if((rules.Count==0&&live.Local?.Ignored!=true)||!rules.Select(r=>r.Id).ToHashSet().SetEquals(expectedRules))
            throw new InvalidOperationException("The matching ignore rules changed. Refresh and review them.");
        if(rules.Count>0)profiles.EditWorkspace(state=>{
            if(rules.Any(rule=>!state.IgnoreRules.Contains(rule)))
                throw new InvalidOperationException("The ignore rules changed. Refresh.");
            state.IgnoreRules.RemoveAll(r=>expectedRules.Contains(r.Id));
        });
        if(live.Local?.Ignored==true)observations.Edit(live.ObservationId,live.Key,x=>x with{Ignored=false});
    }
    public void SetRule(IgnoreRule rule)=>profiles.EditWorkspace(state=>{
        int index=state.IgnoreRules.FindIndex(r=>r.Id==rule.Id);
        if(index<0)state.IgnoreRules.Add(rule);else state.IgnoreRules[index]=rule;
    });
    public void RemoveRule(Guid id)=>profiles.EditWorkspace(state=>state.IgnoreRules.RemoveAll(r=>r.Id==id));
    public void Acknowledge(IEnumerable<Identity> keys)=>profiles.EditWorkspace(state=>{
        var next=state.Acknowledged.Concat(keys.Where(k=>k.Started>0).Select(k=>k.Observation.RecordKey)).Distinct().TakeLast(20000).ToList();
        state.Acknowledged=next;
    });
    private OpenWindow Current(OpenWindow candidate)
    {
        var data=Read();
        var live=data.Windows.FirstOrDefault(w=>w.Key.SameWindow(candidate.Key)&&
            (candidate.Key.Marker==0?w.Title==candidate.Title:w.Key.Marker==candidate.Key.Marker));
        if(live is null||data.Ignored(live)||live.Restricted||live.Key.Started<=0)
            throw new InvalidOperationException("The selected window is unavailable, ignored or changed. Refresh.");
        return live;
    }
    public void Focus(OpenWindow candidate)
    {
        var w=WindowActions.Bind(Current(candidate));
        var data=Read();
        new WorkspaceNative(desktops,profiles,data.Displays).Focus(w.Key);
    }
    private static LayoutWindow[] Live(WorkspaceInventory data)=>data.Windows.Select(w=>new LayoutWindow(w.Key,w.Monitor?.LayoutId,w.Bounds,
        w.CurrentDesktop==true,data.Ignored(w),w.Restricted||w.Key.Started<=0,w.Minimized,w.Maximized,w.Topmost)).ToArray();
    public LayoutPlan Preview(Guid id,long revision)
    {
        var data=Read();
        return WorkspacePlanner.Plan(data.State,RequirePreset(data.State,id,revision),data.Displays,Live(data));
    }
    public LayoutReport Apply(Guid id,long revision,CancellationToken token)
    {
        var data=Read();
        var preset=RequirePreset(data.State,id,revision);
        if(data.State.Draft?.Preset.Id==id)throw new InvalidOperationException("Save or discard this preset's draft before applying.");
        var plan=WorkspacePlanner.Plan(data.State,preset,data.Displays,Live(data));
        var adapter=new WorkspaceNative(desktops,profiles,data.Displays);
        var created=DateTimeOffset.UtcNow;
        if(token.IsCancellationRequested)return new(Array.Empty<PlacementResult>(),true);
        bool began=false;
        void Persist(IReadOnlyList<PlacementSnapshot> snapshots)
        {
            profiles.EditWorkspace(s=>{
                if(!began){RequirePreset(s,id,revision);ClearActive(s);s.Undo=null;}
                if(preset.Undo)s.Undo=snapshots.Count==0?null:new(created,snapshots.ToList());
            });
            began=true;
        }
        PlacementResult? FocusAfterMoves(IReadOnlyList<PlacementResult> results)
        {
            if(preset.Focus is not { } focus||!results.Any(r=>r.ProfileId==focus&&r.Status=="Applied"))return null;
            try{adapter.Focus(plan.Placements.Single(p=>p.ProfileId==focus).Key);return null;}
            catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
            {return new(focus,"Failed",ex.Message);}
        }
        var report=WorkspaceExecution.Apply(plan,adapter,Persist,token,FocusAfterMoves);
        if(report.Canceled&&!began)return report;
        var applied=report.Results.GroupBy(r=>r.ProfileId).Where(g=>g.All(r=>r.Status=="Applied")).Select(g=>g.Key).ToHashSet();
        profiles.EditWorkspace(state=>{
            if(!began){ClearActive(state);state.Undo=null;}
            state.ActivePreset=id;state.ActiveRevision=revision;state.Partial=!report.Complete;state.LatePaused=report.Canceled;
            var attempted=report.Results.Where(r=>r.Status is "Applied" or "Failed").Select(r=>r.ProfileId).ToHashSet();
            state.LateHandled=plan.Placements.Where(p=>attempted.Contains(p.ProfileId)).Select(p=>p.Key.RecordKey).Distinct().ToList();
            state.SessionStacks=preset.Layouts.SelectMany(m=>m.Zones).Select(z=>(Zone:z,Active:z.Stack.Where(applied.Contains).OrderBy(profileId=>profileId==(preset.Focus is { } focusId&&z.Stack.Contains(focusId)?focusId:z.Active)).LastOrDefault())).Where(x=>x.Active!=Guid.Empty).ToDictionary(x=>x.Zone.Id,x=>x.Active);
        });
        return report;
    }
    public IReadOnlyList<string> Undo()=>Undo(CancellationToken.None);
    public IReadOnlyList<string> Undo(CancellationToken token)
    {
        var data=Read();
        if(token.IsCancellationRequested)return new[]{"Undo canceled."};
        if(data.State.Undo is not { } undo)return new[]{"No undo snapshot is available."};
        if(WorkspaceRecovery.Current(undo,DateTimeOffset.UtcNow) is null)
            throw new InvalidOperationException("Undo has expired.");
        var adapter=new WorkspaceNative(desktops,profiles,data.Displays);
        bool began=false;
        return WorkspaceExecution.Undo(undo.Windows,adapter,remaining=>{
            profiles.EditWorkspace(s=>{
                if(!began)ClearActive(s);
                s.Undo=remaining.Count==0?null:undo with{Windows=remaining.ToList()};
            });
            began=true;
        },token);
    }
    public Guid Stack(int direction,Identity? previous=null,Guid? selectedZone=null)
    {
        var data=Read();
        var state=data.State;
        if(state.ActivePreset is not { } id||state.ActiveRevision is not { } revision)throw new InvalidOperationException("Apply a preset first.");
        var preset=RequirePreset(state,id,revision);
        var zones=preset.Layouts.SelectMany(m=>m.Zones).Where(z=>z.Stack.Count>1).ToArray();
        var previousId=previous is null?null:state.Profiles.FirstOrDefault(p=>p.Binding==previous.RecordKey)?.Id;
        var zone=selectedZone.HasValue?zones.FirstOrDefault(z=>z.Id==selectedZone):zones.FirstOrDefault(z=>previousId.HasValue&&z.Stack.Contains(previousId.Value));
        if(zone is null&&selectedZone is null&&zones.Length==1)zone=zones[0];
        if(zone is null)throw new InvalidOperationException("Select a window in a stack or choose a stack in Workspace.");
        if(direction is not (1 or -1))throw new ArgumentOutOfRangeException(nameof(direction));
        var live=Live(data);
        var plan=WorkspacePlanner.Plan(state,preset,data.Displays,live);
        var members=WorkspacePlanner.PlacedMembers(state,plan,zone.Id,live,includeMinimized:true);
        var byProfile=members.ToDictionary(p=>p.ProfileId);
        var available=zone.Stack.Where(byProfile.ContainsKey).ToArray();
        if(available.Length<2)throw new InvalidOperationException("Fewer than two placed stack members are available. Apply or approve the missing members first.");
        var bindings=members.ToDictionary(p=>p.Key.RecordKey,p=>p.ProfileId);
        var peers=data.Windows.Where(w=>bindings.ContainsKey(w.Key.RecordKey)).ToArray();
        if(peers.Select(w=>w.Topmost).Distinct().Count()>1)throw new InvalidOperationException("Mixed always-on-top stack cannot be reordered safely.");
        var front=peers.Where(w=>!w.Minimized&&WindowIdentity.IsAlive(w.Key)).OrderBy(w=>WorkspaceNative.ZIndex(w.Key.Handle)).FirstOrDefault();
        var active=front is not null?bindings[front.Key.RecordKey]:state.SessionStacks.GetValueOrDefault(zone.Id,zone.Active??available[0]);
        int index=Array.IndexOf(available,active);
        var next=available[index<0?(direction>0?0:available.Length-1):(index+direction+available.Length)%available.Length];
        var selected=byProfile[next];
        var adapter=new WorkspaceNative(desktops,profiles,data.Displays);
        adapter.VerifyZoneMember(selected,allowMinimized:true);
        if(preset.Undo)
        {
            var now=DateTimeOffset.UtcNow;
            var original=WorkspaceRecovery.Current(state.Undo,now);
            var additional=WorkspaceRecovery.CaptureMissing(original,members,adapter);
            if(additional.Count>0)
                profiles.EditWorkspace(s=>{
                    if(s.ActiveSession!=state.ActiveSession)throw new InvalidOperationException("Active layout changed.");
                    s.Undo=WorkspaceRecovery.Extend(original,additional,now);
                });
        }
        adapter.Raise(selected.Key,peers.Where(w=>w.Key!=selected.Key).Select(w=>w.Key).ToArray());
        adapter.VerifyZoneMember(selected);
        profiles.EditWorkspace(s=>s.SessionStacks[zone.Id]=next);
        return next;
    }
    public void Export(Guid id,long revision,string destination)
    {
        profiles.RequireExternalPath(destination);
        var state=State();
        var preset=RequirePreset(state,id,revision);
        var ids=preset.Layouts.SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).ToHashSet();
        var bundle=new PresetBundle(1,preset,state.Profiles.Where(p=>ids.Contains(p.Id)).Select(p=>p with{Binding=null,Application=null,WindowClass=null}).ToList(),
            state.Displays.Where(d=>preset.Layouts.Any(m=>m.MonitorId==d.Id)||preset.OutsideMonitor==d.Id).ToList());
        string target=Path.GetFullPath(destination),tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(bundle,new JsonSerializerOptions{WriteIndented=true}));File.Move(tmp,target,true);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public WorkspacePreset Import(string source)
    {
        profiles.RequireExternalPath(source);
        if(new FileInfo(source).Length>16*1024*1024)throw new InvalidDataException("Preset file is too large.");
        var bundle=JsonSerializer.Deserialize<PresetBundle>(File.ReadAllText(source))??throw new InvalidDataException("Empty preset file.");
        if(bundle.Schema!=1||bundle.Preset is null||bundle.Profiles is null||bundle.Displays is null)throw new InvalidDataException("Invalid preset bundle.");
        if(bundle.Profiles.Any(p=>p is null||p.Binding is not null||p.Application is not null||p.WindowClass is not null))throw new InvalidDataException("Portable preset must not contain live identities.");
        var temporary=new WorkspaceState{Profiles=bundle.Profiles,Displays=bundle.Displays,Presets=new(){bundle.Preset}};
        temporary.Validate();
        WorkspacePreset? imported=null;
        profiles.EditWorkspace(state=>{
            var mapping=new Dictionary<Guid,Guid>();
            var assigned=bundle.Preset.Layouts.SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).ToHashSet();
            foreach(var profile in bundle.Profiles.Where(p=>assigned.Contains(p.Id)))
            {
                var local=state.Profiles.FirstOrDefault(p=>p.Id==profile.Id);
                var mapped=local is null?profile.Id:local.Details==profile.Details?local.Id:Guid.NewGuid();
                mapping.Add(profile.Id,mapped);
                if(local is null||mapped!=local.Id)state.Profiles.Add(profile with{Id=mapped});
            }
            var layouts=bundle.Preset.Layouts.Select(m=>m with{Zones=m.Zones.Select(z=>z with{Id=Guid.NewGuid(),Stack=z.Stack.Select(id=>mapping[id]).ToList(),Active=z.Active is { } a?mapping[a]:null}).ToList()}).ToList();
            var next=bundle.Preset with{Id=Guid.NewGuid(),Revision=0,Layouts=layouts,Focus=bundle.Preset.Focus is { } focus?mapping[focus]:null};
            imported=next;
            state.Draft=new(next,0);
            state.RememberDisplays(state.Displays.Concat(bundle.Displays.Where(d=>!state.Displays.Any(s=>s.Id==d.Id))).ToArray(),keepUnreferenced:false);
        });
        return imported??throw new InvalidOperationException("Import failed.");
    }
}
