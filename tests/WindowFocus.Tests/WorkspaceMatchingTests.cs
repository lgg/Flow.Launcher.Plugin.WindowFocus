using WindowFocus;

internal static class WorkspaceMatchingTests
{
    public static void Run(Action<bool,string> assert)
    {
        var first=new Identity(10,20,30,40,50);
        var second=new Identity(11,20,30,40,51);
        var a=new DurableProfile(Guid.NewGuid(),new Profile("Work"),first.RecordKey,"chrome","Chrome_WidgetWin_1");
        var b=new DurableProfile(Guid.NewGuid(),new Profile("Personal"),null,"chrome","Chrome_WidgetWin_1");
        var windows=new[]{new WindowEvidence(first,"chrome","Chrome_WidgetWin_1"),new WindowEvidence(second,"chrome","Chrome_WidgetWin_1")};
        var results=WorkspaceMatching.Resolve(new[]{a,b},windows);
        assert(results[0].Exact==first&&results[1].Exact is null&&results[1].Candidates.SequenceEqual(new[]{second}),"Exact identity reserved globally; even one candidate requires confirmation");
        var reused=first with{Marker=52};
        results=WorkspaceMatching.Resolve(new[]{a,b},new[]{windows[0] with{Key=reused},windows[1]});
        assert(results.All(x=>x.Exact is null&&x.Candidates.Count==2),"Reused HWND and identical app windows remain ambiguous");
        var ws=new WorkspaceState();ws.Profiles.AddRange(new[]{a,b});
        bool conflict=false;
        try{WorkspaceMatching.Bind(ws,b.Id,windows[0]);}catch(System.IO.InvalidDataException){conflict=true;}
        assert(conflict,"Cannot bind one live window to two profiles");
        ws.ActivePreset=Guid.NewGuid();
        var session=ws.ActiveSession;
        ws.LateHandled.AddRange(new[]{first.RecordKey,second.RecordKey});
        var zone=Guid.NewGuid();ws.SessionStacks[zone]=a.Id;
        WorkspaceMatching.Unbind(ws,a.Id);
        assert(!ws.LateHandled.Contains(first.RecordKey)&&ws.LateHandled.Contains(second.RecordKey)&&!ws.SessionStacks.ContainsKey(zone)&&ws.ActiveSession!=session,"Unbind clears only affected placement state and invalidates outstanding approvals");
        WorkspaceMatching.Bind(ws,b.Id,windows[0]);
        assert(ws.Profiles[1].Binding==first.RecordKey&&ws.Profiles[1].Id==b.Id,"Rebind retains durable ID");
        ws.LateHandled.Add(first.RecordKey);session=ws.ActiveSession;
        WorkspaceMatching.Bind(ws,b.Id,windows[0]);
        assert(ws.ActiveSession==session&&ws.LateHandled.Contains(first.RecordKey),"Binding the unchanged identity does not reset processing");
        var rule=new IgnoreRule(Guid.NewGuid(),IgnoreKind.TitlePattern,"*GitHub? [Work]");
        assert(WorkspaceMatching.IsIgnored(new[]{rule},first,"chrome","class","Open github! [work]"),"Wildcard rule with literal punctuation");
        assert(!WorkspaceMatching.IsIgnored(new[]{rule with{Enabled=false}},first,"chrome","class","Open github! [work]"),"Disabled rule restored");
        assert(!WorkspaceMatching.IsIgnored(new[]{new IgnoreRule(Guid.NewGuid(),IgnoreKind.LiveWindow,first.RecordKey)},reused,"chrome","class","same"),"Live rule rejects reused HWND");
    }
}
