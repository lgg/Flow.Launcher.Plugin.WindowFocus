namespace WindowFocus;

internal sealed record LateSuggestion(Guid ProfileId,Identity Key,Guid ZoneId);
internal sealed partial class WorkspaceService
{
    internal static IReadOnlyList<LateSuggestion> Suggestions(WorkspaceInventory data)
    {
        var state=data.State;
        if(state.LatePaused||state.Draft is not null||state.ActivePreset is not { } id||state.ActiveRevision is not { } revision)return Array.Empty<LateSuggestion>();
        var preset=state.Presets.FirstOrDefault(p=>p.Id==id&&p.Revision==revision&&p.Late!=LatePolicy.Manual);
        if(preset is null)return Array.Empty<LateSuggestion>();
        var plan=WorkspacePlanner.Plan(state,preset,data.Displays,Live(data));
        var handled=state.LateHandled.ToHashSet(StringComparer.Ordinal);
        return plan.Placements.Where(p=>p.ZoneId.HasValue&&!handled.Contains(p.Key.RecordKey))
            .Select(p=>new LateSuggestion(p.ProfileId,p.Key,p.ZoneId!.Value)).ToArray();
    }
    public IReadOnlyList<LateSuggestion> LateSuggestions()=>Suggestions(Read());
    public LayoutReport ApplyLate(LateSuggestion suggestion,bool confirmed)
    {
        var data=Read();
        var state=data.State;
        if(state.ActivePreset is not { } id||state.ActiveRevision is not { } revision||state.LatePaused||state.Draft is not null)
            throw new InvalidOperationException("There is no eligible active layout.");
        var preset=RequirePreset(state,id,revision);
        if(preset.Late==LatePolicy.Manual||preset.Late==LatePolicy.Confirm&&!confirmed)
            throw new InvalidOperationException("The active layout requires explicit approval.");
        if(!Suggestions(data).Contains(suggestion))throw new InvalidOperationException("The late-window suggestion is no longer available.");
        var plan=WorkspacePlanner.Plan(state,preset,data.Displays,Live(data));
        var target=plan.Placements.Single(p=>p.ProfileId==suggestion.ProfileId&&p.Key==suggestion.Key&&p.ZoneId==suggestion.ZoneId);
        var zone=preset.Layouts.SelectMany(m=>m.Zones).Single(z=>z.Id==suggestion.ZoneId);
        var active=state.SessionStacks.GetValueOrDefault(zone.Id,zone.Active??suggestion.ProfileId);
        var activeWindow=plan.Placements.FirstOrDefault(p=>p.ProfileId==active&&p.ZoneId==zone.Id);
        var native=new WorkspaceNative(desktops,profiles,data.Displays);
        var adapter=new LateAdapter(native,activeWindow?.Key,active==suggestion.ProfileId);
        var previous=state.Undo is { } undo&&DateTimeOffset.UtcNow-undo.Created<TimeSpan.FromHours(24)?undo:null;
        var original=previous?.Windows??new List<PlacementSnapshot>();
        var created=previous?.Created??DateTimeOffset.UtcNow;
        profiles.EditWorkspace(s=>{
            RequirePreset(s,id,revision);
            if(s.ActivePreset!=id||s.ActiveRevision!=revision||s.Draft is not null||s.LateHandled.Contains(target.Key.RecordKey))
                throw new InvalidOperationException("Active layout changed.");
            s.LateHandled.Add(target.Key.RecordKey);
        });
        void Persist(IReadOnlyList<PlacementSnapshot> snapshots)
        {
            if(!preset.Undo)return;
            var merged=original.Concat(snapshots.Where(x=>!original.Any(o=>o.Binding==x.Binding))).ToList();
            profiles.EditWorkspace(s=>s.Undo=merged.Count==0?null:new(created,merged));
        }
        var report=WorkspaceExecution.Apply(new(new[]{target with{Raise=false}},Array.Empty<LayoutNotice>()),adapter,Persist,CancellationToken.None);
        if(!report.Complete)profiles.EditWorkspace(s=>s.Partial=true);
        return report;
    }
    private sealed class LateAdapter(WorkspaceNative native,Identity? active,bool targetActive):IWorkspacePlacement
    {
        public PlacementSnapshot Capture(LayoutPlacement placement)=>native.Capture(placement);
        public bool Changed(PlacementSnapshot before)=>native.Changed(before);
        public void Restore(PlacementSnapshot before)=>native.Restore(before);
        public void Move(LayoutPlacement placement)
        {
            native.Move(placement);
            if(targetActive)native.Raise(placement.Key);
            else if(active is not null)native.Below(placement.Key,active);
        }
    }
}
