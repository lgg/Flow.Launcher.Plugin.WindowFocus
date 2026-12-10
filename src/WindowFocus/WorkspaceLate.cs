namespace WindowFocus;

internal sealed partial class WorkspaceService
{
    internal static IReadOnlyList<LateSuggestion> Suggestions(WorkspaceInventory data)
    {
        return WorkspacePlanner.LateSuggestions(data.State,data.Displays,Live(data));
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
        var activeWindow=WorkspacePlanner.PlacedPeers(state,plan,target,Live(data))
            .Where(p=>WindowIdentity.IsAlive(p.Key)).OrderBy(p=>WorkspaceNative.ZIndex(p.Key.Handle)).FirstOrDefault();
        var native=new WorkspaceNative(desktops,profiles,data.Displays);
        var adapter=new LateAdapter(native,activeWindow);
        var now=DateTimeOffset.UtcNow;
        var previous=state.Undo is { } undo&&undo.Created<=now&&now-undo.Created<TimeSpan.FromHours(24)?undo:null;
        var original=previous?.Windows??new List<PlacementSnapshot>();
        var created=previous?.Created??DateTimeOffset.UtcNow;
        bool began=false;
        void RecordAttempt(WorkspaceState s)
        {
            RequirePreset(s,id,revision);
            if(s.ActivePreset!=id||s.ActiveRevision!=revision||s.ActiveSession!=suggestion.Session||s.LatePaused||s.Draft is not null||s.LateHandled.Contains(target.Key.RecordKey))
                throw new InvalidOperationException("Active layout changed.");
            var bound=s.Profiles.Where(p=>p.Binding is not null).Select(p=>p.Binding!).ToHashSet(StringComparer.Ordinal);
            s.LateHandled.RemoveAll(key=>!bound.Contains(key));
            s.LateHandled.Add(target.Key.RecordKey);
        }
        void Persist(IReadOnlyList<PlacementSnapshot> snapshots)
        {
            var merged=original.Concat(snapshots.Where(x=>!original.Any(o=>o.Binding==x.Binding))).ToList();
            profiles.EditWorkspace(s=>{
                if(!began)RecordAttempt(s);
                if(preset.Undo)s.Undo=merged.Count==0?null:new(created,merged);
            });
            began=true;
        }
        var report=WorkspaceExecution.Apply(new(new[]{target with{Raise=false}},Array.Empty<LayoutNotice>()),adapter,Persist,CancellationToken.None);
        profiles.EditWorkspace(s=>{
            if(!began)RecordAttempt(s);
            if(!report.Complete)s.Partial=true;
            else s.SessionStacks[zone.Id]=activeWindow?.ProfileId??suggestion.ProfileId;
        });
        return report;
    }
    private sealed class LateAdapter(WorkspaceNative native,LayoutPlacement? active):IWorkspacePlacement
    {
        public PlacementSnapshot Capture(LayoutPlacement placement)=>native.Capture(placement);
        public bool Changed(PlacementSnapshot before)=>native.Changed(before);
        public void Restore(PlacementSnapshot before)=>native.Restore(before);
        public void Move(LayoutPlacement placement)
        {
            if(active is not null)
            {
                native.VerifyZoneMember(active);
                native.RequireStackBand(placement.Key,active.Key);
            }
            native.Move(placement);
            if(active is not null)
            {
                native.VerifyZoneMember(active);
                native.Below(placement.Key,active.Key);
            }
        }
    }
}
