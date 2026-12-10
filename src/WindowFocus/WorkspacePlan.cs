using System.IO;

namespace WindowFocus;

internal sealed record LayoutWindow(Identity Key,string? MonitorId,Area Bounds,bool Current,bool Ignored,bool Restricted,
    bool Minimized,bool Maximized,bool Topmost);
internal sealed record LayoutPlacement(Guid ProfileId,Identity Key,string MonitorId,Area Target,bool Minimize,Guid? ZoneId,bool Raise,IReadOnlyList<Identity>? Peers=null);
internal sealed record LayoutNotice(Guid ProfileId,string Reason);
internal sealed record LateSuggestion(Guid ProfileId,Identity Key,Guid ZoneId,Guid PresetId,long Revision,Guid Session,string MonitorId,Area Target);
internal sealed record LayoutPlan(IReadOnlyList<LayoutPlacement> Placements,IReadOnlyList<LayoutNotice> Skipped);
internal static class WorkspacePlanner
{
    public static IReadOnlyList<LayoutPlacement> LatePlacements(WorkspaceState state,IReadOnlyList<DisplayReference> displays,IReadOnlyList<LayoutWindow> windows)
    {
        if(state.LatePaused||state.Draft is not null||state.ActivePreset is not { } id||state.ActiveRevision is not { } revision)return Array.Empty<LayoutPlacement>();
        var preset=state.Presets.FirstOrDefault(p=>p.Id==id&&p.Revision==revision&&p.Late!=LatePolicy.Manual);
        if(preset is null)return Array.Empty<LayoutPlacement>();
        var handled=state.LateHandled.ToHashSet(StringComparer.Ordinal);
        return Plan(state,preset,displays,windows).Placements.Where(p=>p.ZoneId.HasValue&&!handled.Contains(p.Key.RecordKey)).ToArray();
    }
    public static IReadOnlyList<LateSuggestion> LateSuggestions(WorkspaceState state,IReadOnlyList<DisplayReference> displays,IReadOnlyList<LayoutWindow> windows)
    {
        if(state.ActivePreset is not { } id||state.ActiveRevision is not { } revision)return Array.Empty<LateSuggestion>();
        return LatePlacements(state,displays,windows).Select(p=>new LateSuggestion(p.ProfileId,p.Key,p.ZoneId!.Value,id,revision,state.ActiveSession,p.MonitorId,p.Target)).ToArray();
    }
    public static IReadOnlyList<LayoutPlacement> PlacedPeers(WorkspaceState state,LayoutPlan plan,LayoutPlacement target,IReadOnlyList<LayoutWindow> windows)
        =>target.ZoneId is { } zone?PlacedMembers(state,plan,zone,windows).Where(p=>p.Key!=target.Key).ToArray():Array.Empty<LayoutPlacement>();
    public static IReadOnlyList<LayoutPlacement> PlacedMembers(WorkspaceState state,LayoutPlan plan,Guid zone,IReadOnlyList<LayoutWindow> windows,bool includeMinimized=false)
    {
        var handled=state.LateHandled.ToHashSet(StringComparer.Ordinal);
        var live=windows.Where(w=>(includeMinimized||!w.Minimized)&&!w.Maximized&&w.Current&&!w.Restricted&&!w.Ignored)
            .GroupBy(w=>w.Key).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        return plan.Placements.Where(p=>p.ZoneId==zone&&handled.Contains(p.Key.RecordKey)&&
            live.TryGetValue(p.Key,out var w)&&w.MonitorId==p.MonitorId&&Geometry.PlacementMatches(w.Bounds,p.Target)).ToArray();
    }
    public static LayoutPlan Plan(WorkspaceState state,WorkspacePreset preset,IReadOnlyList<DisplayReference> displays,IReadOnlyList<LayoutWindow> windows)
    {
        WorkspaceState.ValidatePreset(preset,state.Profiles.Select(p=>p.Id).ToHashSet());
        var live=windows.Where(w=>w.Key.Marker>0).GroupBy(w=>w.Key.RecordKey).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        var placements=new List<LayoutPlacement>();
        var skipped=new List<LayoutNotice>();
        var assigned=preset.Layouts.SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).ToHashSet();
        var primary=displays.FirstOrDefault(d=>d.Primary);
        var profiles=state.Profiles.ToDictionary(p=>p.Id);
        var reserved=new List<(string Monitor,NormalRect Rect,bool Fallback)>();
        foreach(var layout in preset.Layouts.OrderByDescending(m=>displays.Any(d=>d.Id==m.MonitorId)))
        {
            var display=displays.SingleOrDefault(d=>d.Id==layout.MonitorId);
            bool fallback=display is null;
            if(fallback&&preset.Missing==MissingMonitorPolicy.Primary)display=primary;
            foreach(var zone in layout.Zones)
            {
                if(zone.Stack.Count==0)continue;
                if(display is null){SkipZone(zone,"Monitor unavailable");continue;}
                if(reserved.Any(x=>x.Monitor==display.Id&&(fallback||x.Fallback)&&WorkspaceGeometry.Overlaps(x.Rect,zone.Rect)))
                {SkipZone(zone,"Fallback would overlap another zone");continue;}
                Area target;
                try{target=zone.Rect.ToPixels(display.Work,preset.Gap);}
                catch(InvalidDataException ex){SkipZone(zone,ex.Message);continue;}
                reserved.Add((display.Id,zone.Rect,fallback));
                var members=new List<(Guid Id,LayoutWindow Window)>();
                foreach(var id in zone.Stack)
                {
                    if(TryWindow(id,out var window))members.Add((id,window!));
                }
                Guid? selected=preset.Focus is { } focus&&zone.Stack.Contains(focus)?focus:zone.Active;
                var ordered=members.OrderBy(m=>m.Id==selected).ToArray();
                bool mixed=ordered.Select(m=>m.Window.Topmost).Distinct().Count()>1;
                for(int i=0;i<ordered.Length;i++)
                {
                    var member=ordered[i];
                    placements.Add(new(member.Id,member.Window.Key,display.Id,target,false,zone.Id,!mixed&&i>0,ordered.Take(i).Select(m=>m.Window.Key).ToArray()));
                }
                if(mixed)skipped.Add(new(zone.Active??zone.Stack[^1],"Mixed always-on-top stack: z-order cannot safely be guaranteed"));
            }
        }
        if(preset.Outside!=OutsidePolicy.Keep)
        {
            foreach(var profile in state.Profiles.Where(p=>!assigned.Contains(p.Id)&&p.Binding is not null))
            {
                // Outside rules never act on unverified, ignored or other-desktop windows.
                if(!TryWindow(profile.Id,out var w,false))continue;
                var window=w!;
                if(preset.Outside==OutsidePolicy.Minimize)
                {
                    if(window.MonitorId is not null&&displays.Any(d=>d.Id==window.MonitorId))
                        placements.Add(new(profile.Id,window.Key,window.MonitorId,window.Bounds,true,null,false));
                    else skipped.Add(new(profile.Id,"Original monitor unavailable"));
                }
                else
                {
                    var dest=displays.SingleOrDefault(d=>d.Id==preset.OutsideMonitor);
                    if(dest is null){skipped.Add(new(profile.Id,"Outside destination unavailable"));continue;}
                    var source=displays.SingleOrDefault(d=>d.Id==window.MonitorId);
                    if(!window.Bounds.Valid){skipped.Add(new(profile.Id,"Window geometry unavailable"));continue;}
                    placements.Add(new(profile.Id,window.Key,dest.Id,Geometry.Transfer(window.Bounds,source?.Work??default,dest.Work),false,null,false));
                }
            }
        }
        return new(placements,skipped);
        void SkipZone(Zone zone,string reason){foreach(var id in zone.Stack)skipped.Add(new(id,reason));}
        bool TryWindow(Guid id,out LayoutWindow? window,bool report=true)
        {
            window=null;
            string? reason=null;
            if(!profiles.TryGetValue(id,out var profile)||profile.Binding is null||!live.TryGetValue(profile.Binding,out window))reason="Missing or needs matching";
            else if(window.Ignored)reason="Ignored";
            else if(!window.Current)reason="Not on verified current desktop";
            else if(window.Restricted||window.Key.Started<=0)reason="Restricted";
            else if(!window.Bounds.Valid)reason="Window geometry unavailable";
            if(reason is null)return true;
            if(report)skipped.Add(new(id,reason));
            window=null;return false;
        }
    }
}

internal sealed class LateBatch
{
    private readonly HashSet<LateSuggestion> blocked=new();
    public void Reset()=>blocked.Clear();
    public IReadOnlyList<LateSuggestion> Eligible(IReadOnlyList<LateSuggestion> suggestions)
    {
        blocked.IntersectWith(suggestions);
        return suggestions.Where(s=>!blocked.Contains(s)).ToArray();
    }
    public void Block(LateSuggestion suggestion)=>blocked.Add(suggestion);
}
internal sealed record PlacementResult(Guid ProfileId,string Status,string? Reason=null);
internal sealed record LayoutReport(IReadOnlyList<PlacementResult> Results,bool Canceled)
{
    public bool Complete=>!Canceled&&Results.All(r=>r.Status=="Applied");
}
internal interface IWorkspacePlacement
{
    PlacementSnapshot Capture(LayoutPlacement placement);
    void Move(LayoutPlacement placement);
    void VerifyPlacement(LayoutPlacement placement);
    bool Changed(PlacementSnapshot before);
    bool IsRestored(PlacementSnapshot before)=>!Changed(before);
    void Restore(PlacementSnapshot before);
}
internal static class WorkspaceRecovery
{
    public static WorkspaceUndo? Current(WorkspaceUndo? undo,DateTimeOffset now)
        =>undo is not null&&undo.Created<=now&&now-undo.Created<=TimeSpan.FromHours(24)?undo:null;
    public static WorkspaceUndo? Extend(WorkspaceUndo? original,IEnumerable<PlacementSnapshot> snapshots,DateTimeOffset now)
    {
        var existing=Current(original,now);
        var merged=(existing?.Windows??new List<PlacementSnapshot>()).Concat(snapshots)
            .DistinctBy(s=>s.Binding,StringComparer.Ordinal).ToList();
        return merged.Count==0?null:new(existing?.Created??now,merged);
    }
    public static IReadOnlyList<PlacementSnapshot> CaptureMissing(WorkspaceUndo? original,IEnumerable<LayoutPlacement> affected,IWorkspacePlacement native)
    {
        var known=(original?.Windows??new List<PlacementSnapshot>()).Select(s=>s.Binding).ToHashSet(StringComparer.Ordinal);
        return affected.Where(p=>known.Add(p.Key.RecordKey)).Select(native.Capture).ToArray();
    }
}
internal static class WorkspaceExecution
{
    public static LayoutReport Apply(LayoutPlan plan,IWorkspacePlacement native,Action<IReadOnlyList<PlacementSnapshot>> persistUndo,CancellationToken token,
        Func<IReadOnlyList<PlacementResult>,PlacementResult?>? finish=null,
        IReadOnlyList<PlacementSnapshot>? passive=null)
    {
        var results=plan.Skipped.Select(s=>new PlacementResult(s.ProfileId,"Skipped",s.Reason)).ToList();
        if(token.IsCancellationRequested)return new(results,true);
        var originals=new List<(LayoutPlacement Placement,PlacementSnapshot Before)>();
        foreach(var placement in plan.Placements)
        {
            if(token.IsCancellationRequested)return new(results,true);
            try{originals.Add((placement,native.Capture(placement)));}
            catch(Exception ex) when(IsExpected(ex)){results.Add(new(placement.ProfileId,"Failed",ex.Message));}
        }
        if(token.IsCancellationRequested)return new(results,true);
        if(originals.Count==0)return new(results,token.IsCancellationRequested);
        var undo=originals.Select(x=>x.Before).Concat(passive??Array.Empty<PlacementSnapshot>()).DistinctBy(s=>s.Binding,StringComparer.Ordinal).ToArray();
        // One window's native movement can change another window's z-order before its own turn.
        // Persist the entire captured set before the first mutation, including on partial cancellation.
        if(undo.Length>0)persistUndo(undo);
        bool canceled=false;
        foreach(var (placement,_) in originals)
        {
            if(token.IsCancellationRequested){canceled=true;break;}
            try
            {
                native.Move(placement);
                results.Add(new(placement.ProfileId,"Applied"));
            }
            catch(Exception ex) when(IsExpected(ex))
            {
                results.Add(new(placement.ProfileId,"Failed",ex.Message));
            }
        }
        canceled|=token.IsCancellationRequested;
        if(!canceled&&finish?.Invoke(results) is { } finalResult)results.Add(finalResult);
        // A later move or focus can invalidate a previously successful placement.
        var moved=results.Where(r=>r.Status=="Applied").Select(r=>r.ProfileId).ToHashSet();
        foreach(var (placement,_) in originals.Where(x=>moved.Contains(x.Placement.ProfileId)))
        {
            try{native.VerifyPlacement(placement);}
            catch(Exception ex) when(IsExpected(ex))
            {results.Add(new(placement.ProfileId,"Failed","Final placement verification failed: "+ex.Message));}
        }
        // Compare originals only after all native operations have finished.
        bool anyChanged=false;
        foreach(var (placement,before) in originals)
        {
            try{anyChanged|=native.Changed(before);}
            catch(Exception ex) when(IsExpected(ex))
            {
                anyChanged=true;
                results.Add(new(placement.ProfileId,"Failed","Could not verify original window after placement: "+ex.Message));
            }
        }
        // Unchanged members are part of the original ordering baseline. A subsequent
        // stack switch must not replace their original state with a later snapshot.
        foreach(var snapshot in passive??Array.Empty<PlacementSnapshot>())
        {
            try{anyChanged|=native.Changed(snapshot);}
            catch(Exception ex) when(IsExpected(ex))
            {
                anyChanged=true;
                results.Add(new(originals[0].Placement.ProfileId,"Failed","Could not verify affected window: "+ex.Message));
            }
        }
        if(!anyChanged)persistUndo(Array.Empty<PlacementSnapshot>());
        return new(results,canceled||token.IsCancellationRequested);
    }
    public static IReadOnlyList<string> Undo(IReadOnlyList<PlacementSnapshot> snapshots,IWorkspacePlacement native,Action<IReadOnlyList<PlacementSnapshot>> persist,CancellationToken token=default)
    {
        var errors=new List<string>();
        if(snapshots.Count==0)return errors;
        if(token.IsCancellationRequested)return new[]{"Undo canceled; remaining snapshot preserved."};
        // Check the store before touching HWNDs. Keep the entire write-ahead batch
        // until final verification because later restores can change earlier ones.
        try{persist(snapshots);}
        catch(Exception ex) when(IsExpected(ex)||ex is IOException)
        {return new[]{"Undo stopped because recovery state could not be saved: "+ex.Message};}
        var attempted=new HashSet<string>(StringComparer.Ordinal);
        var failures=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var snapshot in snapshots.OrderBy(s=>s.ZOrder))
        {
            if(token.IsCancellationRequested)break;
            attempted.Add(snapshot.Binding);
            try
            {
                if(!native.IsRestored(snapshot))native.Restore(snapshot);
            }
            catch(Exception ex) when(IsExpected(ex)){failures[snapshot.Binding]=ex.Message;}
        }
        foreach(var snapshot in snapshots)
        {
            if(!attempted.Contains(snapshot.Binding))continue;
            try
            {
                if(native.IsRestored(snapshot))continue;
                errors.Add(failures.GetValueOrDefault(snapshot.Binding,"Original window state changed during another restore: "+snapshot.Binding));
            }
            catch(Exception ex) when(IsExpected(ex))
            {errors.Add(failures.GetValueOrDefault(snapshot.Binding,ex.Message));}
        }
        if(token.IsCancellationRequested)errors.Add("Undo canceled; complete recovery snapshot preserved.");
        // A retry can reorder an entry that is already correct. Do not lose its
        // original state by consuming only part of this dependent batch.
        if(errors.Count>0||attempted.Count!=snapshots.Count)return errors;
        try{persist(Array.Empty<PlacementSnapshot>());}
        catch(Exception ex) when(IsExpected(ex)||ex is IOException)
        {errors.Add("Undo stopped because recovery state could not be saved: "+ex.Message);}
        return errors;
    }
    private static bool IsExpected(Exception ex)=>ex is InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException or UnauthorizedAccessException or ArgumentException;
}
