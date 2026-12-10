using WindowFocus;

internal static class WorkspacePlanTests
{
    public static void Run(Action<bool,string> assert)
    {
        var first=new Identity(10,20,30,40,50);
        var second=new Identity(11,20,30,40,51);
        var third=new Identity(12,20,30,40,52);
        var state=new WorkspaceState();
        var a=new DurableProfile(Guid.NewGuid(),new Profile("A"),first.RecordKey);
        var b=new DurableProfile(Guid.NewGuid(),new Profile("B"),second.RecordKey);
        var c=new DurableProfile(Guid.NewGuid(),new Profile("C"),third.RecordKey);
        state.Profiles.AddRange(new[]{a,b,c});
        var zone=new Zone(Guid.NewGuid(),new(0,0,1,1),new(){a.Id,b.Id},a.Id);
        var preset=new WorkspacePreset(Guid.NewGuid(),"Layout",0,new(){new("primary",LayoutMode.Freeform,1,1,new(){zone})},Outside:OutsidePolicy.Minimize);
        var work=new Area(-100,0,900,800);
        var displays=new[]{new DisplayReference("primary","Primary",work,work,true)};
        var bounds=new Area(10,10,110,110);
        var windows=new[]{new LayoutWindow(first,"primary",bounds,true,false,false,false,false,false),
            new LayoutWindow(second,"primary",bounds,true,false,false,false,false,false),
            new LayoutWindow(third,"primary",bounds,true,true,false,false,false,false)};
        var plan=WorkspacePlanner.Plan(state,preset,displays,windows);
        assert(plan.Placements.Count==2&&plan.Placements[0].ProfileId==b.Id&&plan.Placements[1].ProfileId==a.Id,"Stack bottom-to-top, ignored outsider untouched");
        assert(plan.Placements.All(p=>p.Target==work)&&plan.Placements[1].Raise&&plan.Placements[1].Peers!.SequenceEqual(new[]{second}),"Stack shares target rectangle");
        var focusPlan=WorkspacePlanner.Plan(state,preset with{Focus=b.Id},displays,windows);
        assert(focusPlan.Placements.Last().ProfileId==b.Id,"Explicit focus target becomes the active member of its stack");
        var missing=WorkspacePlanner.Plan(state,preset,Array.Empty<DisplayReference>(),windows);
        assert(missing.Placements.Count==0&&missing.Skipped.Count==2,"Missing display safely skipped");
        var outside=WorkspacePlanner.Plan(state,preset,displays,windows.Select(w=>w.Key==third?w with{Ignored=false}:w).ToArray());
        assert(outside.Placements.Single(p=>p.ProfileId==c.Id).Minimize,"Outside policy affects only verified eligible windows");
        var restricted=WorkspacePlanner.Plan(state,preset,displays,windows.Select(w=>w.Key==first?w with{Restricted=true}:w).ToArray());
        assert(restricted.Placements.All(p=>p.ProfileId!=a.Id)&&restricted.Skipped.Any(n=>n.ProfileId==a.Id&&n.Reason=="Restricted"),"Restricted target skipped");
        var fallbackPreset=preset with{Missing=MissingMonitorPolicy.Primary,Layouts=new(){new("offline",LayoutMode.Freeform,1,1,new(){zone})}};
        assert(WorkspacePlanner.Plan(state,fallbackPreset,displays,windows).Placements.Count==2,"Primary fallback is explicit");
        var conflicting=fallbackPreset with{Layouts=new(){new("primary",LayoutMode.Freeform,1,1,new(){new(Guid.NewGuid(),new(0,0,1,1),new(){c.Id},c.Id)}),fallbackPreset.Layouts[0]}};
        assert(WorkspacePlanner.Plan(state,conflicting,displays,windows).Skipped.Any(n=>n.Reason.Contains("overlap")),"Fallback cannot overwrite an existing zone");
        var automatic=preset with{Revision=1,Late=LatePolicy.Automatic};
        state.Presets.Add(automatic);state.ActivePreset=automatic.Id;state.ActiveRevision=1;state.LateHandled.Add(second.RecordKey);
        assert(WorkspacePlanner.LatePlacements(state,displays,windows).Single().ProfileId==a.Id,"Late policy only places exact unprocessed assigned windows");
        var suggestion=WorkspacePlanner.LateSuggestions(state,displays,windows).Single();
        state.ActiveSession=Guid.NewGuid();
        assert(!WorkspacePlanner.LateSuggestions(state,displays,windows).Contains(suggestion),"Reapplying the same revision invalidates old late approvals");
        var fresh=WorkspacePlanner.LateSuggestions(state,displays,windows).Single();
        var differentWork=new Area(-100,0,800,700);
        assert(!WorkspacePlanner.LateSuggestions(state,new[]{new DisplayReference("primary","Primary",differentWork,differentWork,true)},windows).Contains(fresh),"Changed target geometry invalidates late approval");
        var target=plan.Placements.Single(p=>p.ProfileId==a.Id);
        assert(WorkspacePlanner.PlacedPeers(state,plan,target,windows).Count==0,"Attempted but unplaced stack member is not a late placement anchor");
        var placedWindows=windows.Select(w=>w.Key==second?w with{Bounds=work}:w).ToArray();
        assert(WorkspacePlanner.PlacedPeers(state,plan,target,placedWindows).Single().ProfileId==b.Id,"Late placement uses only verified colocated members");
        assert(WorkspacePlanner.PlacedPeers(state,plan,target,placedWindows.Select(w=>w.Key==second?w with{Minimized=true}:w).ToArray()).Count==0,"Minimized member cannot serve as a late placement anchor");
        var sameZone=windows.Select(w=>w with{Bounds=work}).ToArray();
        assert(WorkspacePlanner.PlacedMembers(state,plan,zone.Id,sameZone,true).Single().ProfileId==b.Id,"Stack navigation excludes unapproved members even when already colocated");
        state.LateHandled.Add(first.RecordKey);
        assert(WorkspacePlanner.PlacedMembers(state,plan,zone.Id,sameZone,true).Count==2,"Both placed stack members are eligible");
        assert(WorkspacePlanner.PlacedMembers(state,plan,zone.Id,sameZone.Select(w=>w.Key==first?w with{Bounds=bounds}:w).ToArray(),true).Count==1,"Displaced member is excluded from stack navigation");
        assert(WorkspacePlanner.PlacedMembers(state,plan,zone.Id,sameZone.Select(w=>w.Key==first?w with{Minimized=true}:w).ToArray(),true).Count==2,"Minimized member with matching normal bounds remains eligible for explicit switching");
        state.LateHandled.Remove(first.RecordKey);
        var batch=new LateBatch();
        var requests=Enumerable.Range(0,6).Select(i=>fresh with{ProfileId=Guid.NewGuid()}).ToArray();
        foreach(var request in requests.Take(4))batch.Block(request);
        assert(batch.Eligible(requests).SequenceEqual(requests.Skip(4)),"Failed first batch cannot starve independent late windows");
        assert(batch.Eligible(requests).Count==2,"Failed automatic requests do not retry endlessly on the same event state");
        batch.Eligible(requests.Skip(4).ToArray());
        assert(batch.Eligible(requests).Count==6,"A request which disappears and returns becomes eligible again");
        batch.Block(fresh);batch.Reset();
        assert(batch.Eligible(new[]{fresh}).Count==1,"A new session clears automatic retry suppression");
        state.Draft=new(automatic,1);
        assert(WorkspacePlanner.LatePlacements(state,displays,windows).Count==0,"Editing pauses late placement");
        state.Draft=null;state.LatePaused=true;
        assert(WorkspacePlanner.LatePlacements(state,displays,windows).Count==0,"Canceled apply pauses late placement");
        state.LatePaused=false;state.Presets[0]=automatic with{Late=LatePolicy.Manual};
        assert(WorkspacePlanner.LatePlacements(state,displays,windows).Count==0,"Manual policy never generates late placement");
        state.Presets[0]=automatic with{Revision=2};
        assert(WorkspacePlanner.LatePlacements(state,displays,windows).Count==0,"Changed preset revision disables stale late placement");
        var adapter=new Fake(bounds,second);
        var saved=new List<PlacementSnapshot>();
        var report=WorkspaceExecution.Apply(plan,adapter,s=>saved=s.ToList(),CancellationToken.None);
        assert(!report.Complete&&report.Results.Count(r=>r.Status=="Applied")==1&&saved.Count==2,"Partial failure does not block independent placement; undo retains complete original ordering baseline");
        assert(WorkspaceExecution.Undo(saved,adapter,s=>saved=s.ToList()).Count==0&&saved.Count==0,"Undo consumes verified snapshot");
        using var midCancel=new CancellationTokenSource();
        var moved=new Fake(bounds,third,midCancel);
        var partial=WorkspaceExecution.Apply(plan,moved,s=>saved=s.ToList(),midCancel.Token);
        assert(partial.Canceled&&partial.Results.Count(r=>r.Status=="Applied")==1&&saved.Count==2,"Mid-apply cancellation preserves original ordering baseline");
        using var sideEffectCancel=new CancellationTokenSource();
        var sideEffect=new Fake(bounds,third,sideEffectCancel,first);
        int writes=0;
        var sideEffectReport=WorkspaceExecution.Apply(plan,sideEffect,s=>{
            if(writes++==0)assert(s.Count==2,"All original snapshots are durable before the first native mutation");
            saved=s.ToList();
        },sideEffectCancel.Token);
        assert(sideEffectReport.Canceled&&saved.Count==2&&saved.Any(s=>s.Binding==first.RecordKey),"Cancellation preserves unattempted window changed indirectly by a native operation");
        using var lastCancel=new CancellationTokenSource();
        var lastMove=new Fake(bounds,third,lastCancel);
        bool finished=false;
        var one=new LayoutPlan(new[]{plan.Placements[0]},Array.Empty<LayoutNotice>());
        var lastResult=WorkspaceExecution.Apply(one,lastMove,s=>saved=s.ToList(),lastCancel.Token,_=>{finished=true;return null;});
        assert(lastResult.Canceled&&!finished&&saved.Count==1,"Cancellation during final move skips focus and preserves undo");
        using var focusCancel=new CancellationTokenSource();
        var focusCanceled=WorkspaceExecution.Apply(one,new Fake(bounds,third),s=>saved=s.ToList(),focusCancel.Token,_=>{focusCancel.Cancel();return null;});
        assert(focusCanceled.Canceled&&saved.Count==1,"Cancellation during focus is reported with undo retained");
        var focusAdapter=new Fake(bounds,third);
        var focusResult=WorkspaceExecution.Apply(one,focusAdapter,s=>saved=s.ToList(),CancellationToken.None,
            _=>new PlacementResult(one.Placements[0].ProfileId,"Failed","Focus refused"));
        assert(!focusResult.Complete&&focusResult.Results.Count==2&&saved.Count==1,"Post-placement focus failure is included in report without losing undo");
        var failedWrite=new Fake(bounds,third);
        bool writeRejected=false;
        try{WorkspaceExecution.Apply(plan,failedWrite,_=>throw new UnauthorizedAccessException("Fixture write failure"),CancellationToken.None);}
        catch(UnauthorizedAccessException){writeRejected=true;}
        assert(writeRejected&&plan.Placements.All(p=>!failedWrite.Changed(failedWrite.Capture(p))),"Failed write-ahead persistence prevents every native move");
        var now=DateTimeOffset.UtcNow;
        var continuation=new Fake(bounds,third);
        var baseline=continuation.Capture(plan.Placements[0]);
        var oldUndo=new WorkspaceUndo(now.AddHours(-1),new(){baseline});
        var allSnapshots=WorkspaceRecovery.CaptureMissing(null,plan.Placements,continuation);
        assert(allSnapshots.Count==2&&WorkspaceRecovery.Extend(null,allSnapshots,now)!.Windows.Count==2,"A continuation after no-op Apply can create recovery for all affected members");
        var missingSnapshots=WorkspaceRecovery.CaptureMissing(oldUndo,plan.Placements,continuation);
        assert(missingSnapshots.Count==1&&missingSnapshots[0].Binding!=baseline.Binding,"Continuation captures only members missing from original recovery");
        var extended=WorkspaceRecovery.Extend(oldUndo,missingSnapshots.Append(baseline with{Bounds=work}),now)!;
        assert(extended.Created==oldUndo.Created&&extended.Windows.Count==2&&extended.Windows[0]==baseline,"Continuation preserves first snapshot and original expiry");
        assert(WorkspaceRecovery.Current(oldUndo with{Created=now.AddHours(-24)},now) is not null&&WorkspaceRecovery.Current(oldUndo with{Created=now.AddHours(-24).AddTicks(-1)},now) is null&&WorkspaceRecovery.Current(oldUndo with{Created=now.AddTicks(1)},now) is null,"All recovery operations use identical expiry and reject future timestamps");
        var newUndo=WorkspaceRecovery.Extend(oldUndo with{Created=now.AddHours(-25)},missingSnapshots,now)!;
        assert(newUndo.Created==now&&newUndo.Windows.SequenceEqual(missingSnapshots),"Expired original is not revived by a continuation");
        var recovery=new Fake(bounds,third);
        WorkspaceExecution.Apply(plan,recovery,s=>saved=s.ToList(),CancellationToken.None);
        var pending=saved.ToArray();
        int attempts=0;
        var errors=WorkspaceExecution.Undo(pending,recovery,_=>{attempts++;throw new UnauthorizedAccessException("Fixture write failure");});
        assert(errors.Count==1&&errors[0].Contains("recovery state")&&attempts==1&&pending.All(recovery.Changed)&&recovery.Restores==0,"Undo preflight write failure prevents every native restore");
        int finalWrites=0;
        var finalFailure=WorkspaceExecution.Undo(pending,recovery,s=>{
            if(++finalWrites==2)throw new UnauthorizedAccessException("Fixture final write failure");
            saved=s.ToList();
        });
        assert(finalFailure.Count==1&&finalFailure[0].Contains("recovery state")&&saved.Count==2&&!pending.Any(recovery.Changed),"Failed final persistence retains the complete durable batch");
        int restoredBefore=recovery.Restores;
        assert(WorkspaceExecution.Undo(pending,recovery,s=>saved=s.ToList()).Count==0&&saved.Count==0&&recovery.Restores==restoredBefore,"Retry consumes already restored write-ahead snapshots without another native move");
        var indirect=new Fake(bounds,third,restoreSideEffect:second);
        WorkspaceExecution.Apply(plan,indirect,s=>saved=s.ToList(),CancellationToken.None);
        var indirectOriginals=saved.ToArray();
        var indirectErrors=WorkspaceExecution.Undo(indirectOriginals,indirect,s=>saved=s.ToList());
        assert(indirectErrors.Count==1&&saved.SequenceEqual(indirectOriginals),"Partial Undo retains the entire baseline for a dependent retry");
        int indirectRestores=indirect.Restores;
        assert(WorkspaceExecution.Undo(saved,indirect,s=>saved=s.ToList()).Count==0&&saved.Count==0&&indirect.Restores==indirectRestores+1,"Retry verifies the full batch and skips an already restored member");
        using var cancelRestore=new CancellationTokenSource();
        var cancelingRestore=new Fake(bounds,third,cancelAfterRestore:cancelRestore);
        WorkspaceExecution.Apply(plan,cancelingRestore,s=>saved=s.ToList(),CancellationToken.None);
        var canceledOriginals=saved.ToArray();
        var undoCanceled=WorkspaceExecution.Undo(canceledOriginals,cancelingRestore,s=>saved=s.ToList(),cancelRestore.Token);
        assert(undoCanceled.Count==1&&undoCanceled[0].Contains("canceled")&&saved.SequenceEqual(canceledOriginals)&&cancelingRestore.Restores==1,"Mid-Undo cancellation retains all original entries");
        assert(WorkspaceExecution.Undo(saved,cancelingRestore,s=>saved=s.ToList()).Count==0&&saved.Count==0&&cancelingRestore.Restores==2,"Canceled Undo resumes without redundant native movement");
        var invalidated=new Fake(bounds,third,invalidFinal:second);
        var invalidReport=WorkspaceExecution.Apply(plan,invalidated,s=>saved=s.ToList(),CancellationToken.None);
        assert(!invalidReport.Complete&&invalidReport.Results.Any(r=>r.ProfileId==b.Id&&r.Status=="Failed"&&r.Reason?.StartsWith("Final placement verification failed:",StringComparison.Ordinal)==true)&&saved.Count==2,"A later action invalidating an earlier placement reports failure and retains the original baseline");
        var noOp=new Fake(bounds,third,skipMove:true);
        WorkspaceExecution.Apply(plan,noOp,s=>saved=s.ToList(),CancellationToken.None);
        assert(saved.Count==0,"Completely unchanged Apply does not create recovery");
        var passiveAdapter=new Fake(bounds,third,sideEffect:first,skipMove:true);
        var passiveOriginal=passiveAdapter.Capture(plan.Placements[1]);
        WorkspaceExecution.Apply(one,passiveAdapter,s=>saved=s.ToList(),CancellationToken.None,passive:new[]{passiveOriginal});
        assert(saved.Count==2&&saved.Contains(passiveOriginal),"Passive member participates in the same durable baseline and final comparison");
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        assert(WorkspaceExecution.Apply(plan,adapter,_=>{},cancel.Token).Canceled,"Cancellation stops before placement");
    }
    private sealed class Fake(Area bounds,Identity fail,CancellationTokenSource? cancelAfterMove=null,Identity? sideEffect=null,Identity? restoreSideEffect=null,bool skipMove=false,Identity? invalidFinal=null,CancellationTokenSource? cancelAfterRestore=null):IWorkspacePlacement
    {
        private readonly HashSet<string> changed=new();
        public int Restores {get;private set;}
        public PlacementSnapshot Capture(LayoutPlacement p)=>new(p.Key.RecordKey,p.MonitorId,bounds,false,false,0);
        public void Move(LayoutPlacement p)
        {
            if(p.Key==fail)throw new InvalidOperationException("Fixture refused move.");
            if(!skipMove)changed.Add(p.Key.RecordKey);
            if(sideEffect is not null)changed.Add(sideEffect.RecordKey);
            cancelAfterMove?.Cancel();
        }
        public void VerifyPlacement(LayoutPlacement p)
        {
            if(p.Key==invalidFinal)throw new InvalidOperationException("Fixture placement changed after move.");
        }
        public bool Changed(PlacementSnapshot s)=>changed.Contains(s.Binding);
        public void Restore(PlacementSnapshot s)
        {
            Restores++;changed.Remove(s.Binding);
            cancelAfterRestore?.Cancel();
            if(restoreSideEffect is not null&&s.Binding!=restoreSideEffect.RecordKey)changed.Add(restoreSideEffect.RecordKey);
        }
    }
}
