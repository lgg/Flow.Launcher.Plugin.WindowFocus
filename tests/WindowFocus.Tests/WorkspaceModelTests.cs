using System.IO;
using WindowFocus;

internal static class WorkspaceModelTests
{
    public static void Run(Action<bool,string> assert)
    {
        var work=new Area(-1001,-700,0,0);
        var grid=WorkspaceGeometry.Grid(5,5);
        assert(grid.Count==25,"Workspace 25 cell grid");
        var pixels=grid.Select(z=>z.Rect.ToPixels(work)).ToArray();
        assert(pixels.Sum(a=>(long)a.Width*a.Height)==(long)work.Width*work.Height,"Odd size grid exactly covers negative work area");
        assert(pixels.All(a=>a.Intersect(work)==a),"Grid stays in work area");
        var weighted=WorkspaceGeometry.Grid(1,2,null,new[]{1.0,3.0});
        assert(weighted[0].Rect.Width==.25&&weighted[1].Rect.Width==.75,"Unequal grid proportions");
        var weightedLayout=new MonitorLayout("display",LayoutMode.Freeform,1,2,weighted,ColumnWeights:new(){1,3});
        assert(WorkspaceGeometry.Snap(new(.23,0,.76,1),weightedLayout)==new NormalRect(.25,0,.75,1),"Freeform snap uses weighted grid edges");
        Reject(()=>WorkspaceGeometry.Grid(1,2,null,new[]{double.Epsilon,double.MaxValue}),assert,"Reject grid proportions that round to an empty cell");
        Reject(()=>WorkspaceState.ValidatePreset(new(Guid.NewGuid(),"Bad weights",0,new(){weightedLayout with{ColumnWeights=new(){double.Epsilon,double.MaxValue}}}),new HashSet<Guid>()),assert,"Imported presets reject collapsed grid weights before UI interaction");
        var merged=WorkspaceGeometry.Merge(weighted);
        assert(merged.Rect==new NormalRect(0,0,1,1),"Merge contiguous grid");
        var split=WorkspaceGeometry.Split(merged,true,.25);
        assert(split.First.Rect.Width==.25&&split.Second.Rect.X==.25,"Split merged grid");
        Reject(()=>WorkspaceGeometry.Split(new(Guid.NewGuid(),new(.5,0,Math.BitIncrement(.5)-.5,1),new()),true,.1),assert,"Split rejects a child smaller than representable geometry");
        var capture=NormalRect.Capture(new(-1100,-800,-500,-350),work);
        assert(capture.ToPixels(work)==new Area(-1001,-700,-500,-350),"Capture clips spanning windows");
        Reject(()=>new NormalRect(double.NaN,0,1,1).ToPixels(work),assert,"Reject nonfinite geometry");
        assert(!new NormalRect(1,0,1e-12,1).Valid&&!new NormalRect(.5,0,double.Epsilon,1).Valid,"Reject zones with no representable interior before freeform dragging");
        Reject(()=>WorkspaceGeometry.Merge(new[]{grid[0],grid[6]}),assert,"Reject noncontiguous merge");
        var id=Guid.NewGuid();
        var ws=new WorkspaceState();
        ws.Profiles.Add(new(id,new Profile("Same"),null));
        var preset=new WorkspacePreset(Guid.NewGuid(),"Layout",0,new(){new("display",LayoutMode.Grid,5,5,grid)});
        preset=WorkspaceGeometry.Assign(preset,id,grid[0].Id);
        preset=WorkspaceGeometry.Assign(preset,id,grid[1].Id);
        ws.Presets.Add(preset);
        ws.Validate();
        assert(preset.Layouts[0].Zones[0].Stack.Count==0&&preset.Layouts[0].Zones[1].Active==id,"Reassignment never duplicates profile");
        var second=Guid.NewGuid();
        ws.Profiles.Add(new(second,new Profile("Same"),null));
        preset=WorkspaceGeometry.Assign(preset,second,grid[1].Id);
        ws.Presets[0]=preset;ws.Validate();
        assert(preset.Layouts[0].Zones[1].Stack.SequenceEqual(new[]{id,second}),"Same alias profiles stack independently");
        var third=Guid.NewGuid();ws.Profiles.Add(new(third,new Profile("Third"),null));
        preset=WorkspaceGeometry.Assign(preset,third,grid[0].Id);
        var swapped=WorkspaceGeometry.Swap(preset,third,second);
        ws.Presets[0]=swapped;ws.Validate();
        assert(swapped.Layouts[0].Zones[0].Stack.SequenceEqual(new[]{second})&&swapped.Layouts[0].Zones[1].Stack.SequenceEqual(new[]{id,third}),"Swap preserves stack positions and other members");
        assert(swapped.Layouts[0].Zones[1].Active==third,"Swap preserves the active stack position");
        var repeated=WorkspaceGeometry.Assign(swapped,third,grid[0].Id);
        repeated=WorkspaceGeometry.Assign(repeated,third,grid[0].Id);
        assert(repeated.Layouts.SelectMany(m=>m.Zones).SelectMany(z=>z.Stack).Count(x=>x==third)==1,"Repeated assignment remains unique");
        var overlap=new WorkspacePreset(Guid.NewGuid(),"Overlap",0,new(){new("display",LayoutMode.Freeform,1,1,new(){new(Guid.NewGuid(),new(0,0,.8,.8),new()),new(Guid.NewGuid(),new(.2,.2,.8,.8),new())})});
        WorkspaceState.ValidatePreset(overlap,new HashSet<Guid>());
        Reject(()=>WorkspaceState.ValidatePreset(overlap with{Layouts=new(){overlap.Layouts[0] with{Mode=LayoutMode.Grid}}},new HashSet<Guid>()),assert,"Grid rejects overlapping freeform zones");
        var oldDisplay=new DisplayReference("display","Saved",work,work,true);
        var outsideDisplay=new DisplayReference("outside","Outside",work,work,false);
        ws.Presets[0]=repeated with{Outside=OutsidePolicy.Relocate,OutsideMonitor=outsideDisplay.Id};
        ws.Displays.AddRange(new[]{oldDisplay,outsideDisplay});
        for(int i=0;i<150;i++)ws.RememberDisplays(new[]{new DisplayReference("session:"+i,"Current",work,work,true,false)});
        assert(ws.Displays.Count==3&&ws.Displays.Any(d=>d.Id=="display")&&ws.Displays.Any(d=>d.Id=="outside")&&ws.Displays.Any(d=>d.Id=="session:149"),"Monitor history retains referenced disconnected displays without leaking session-only IDs");
        ws.Validate();
        var history=new WorkspaceState();
        for(int i=0;i<150;i++)
        {
            string displayId="offline:"+i;
            history.Presets.Add(new(Guid.NewGuid(),"Saved "+i,1,new(){new(displayId,LayoutMode.Grid,1,1,WorkspaceGeometry.Grid(1,1))}));
            history.RememberDisplays(new[]{new DisplayReference(displayId,"Saved",work,work,true,false)});
        }
        history.Validate();
        assert(history.Displays.Count==150,"Display limit is aggregate-safe across many individually valid presets");
        ws.Profiles.Add(ws.Profiles[0]);
        Reject(ws.Validate,assert,"Reject duplicate durable IDs");
        string folder=Path.Combine(Path.GetTempPath(),"WindowFocus-workspace-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"settings.json");
            File.WriteAllText(path,"{\"Profiles\":{\"4D2:22:33:4567:37A\":{\"Alias\":\"Work\",\"Group\":\"Dev\",\"Favorite\":true}},\"MonitorNames\":{\"test\":\"Main\"}}");
            var store=new Profiles(path);
            var migrated=store.ReadWorkspace().Profiles.Single();
            assert(migrated.Details.Alias=="Work"&&File.Exists(path+".v1.bak"),"Migrate closed legacy profile and retain original");
            assert(new Profiles(path).ReadWorkspace().Profiles.Single().Id==migrated.Id,"Migration is idempotent");
            store.EditWorkspace(state=>state.Draft=new(new(Guid.NewGuid(),"Draft",0,new()),0));
            assert(new Profiles(path).ReadWorkspace().Draft?.Preset.Name=="Draft","Draft survives restart");
            var read=store.ReadWorkspace();read.Profiles.Clear();
            assert(store.ReadWorkspace().Profiles.Count==1,"Read snapshot cannot mutate store");
            Reject(()=>store.EditWorkspace(state=>state.Profiles.Add(state.Profiles[0])),assert,"Invalid edit rejected");
            assert(new Profiles(path).ReadWorkspace().Profiles.Count==1,"Invalid edit leaves disk intact");
            File.WriteAllText(Path.Combine(folder,"interrupted.tmp"),"{");
            assert(new Profiles(path).ReadWorkspace().Draft?.Preset.Name=="Draft","Interrupted temporary write does not replace valid settings");
            File.WriteAllText(path,"{\"Workspace\":{\"Schema\":1}}");
            var previousVersion=new Profiles(path);
            var activeSession=previousVersion.ReadWorkspace().ActiveSession;
            assert(previousVersion.LoadError is null&&activeSession!=Guid.Empty&&previousVersion.ReadWorkspace().ActiveSession==activeSession,"Settings without the newer session field remain readable");
            previousVersion.EditWorkspace(state=>state.Partial=false);
            assert(new Profiles(path).ReadWorkspace().ActiveSession==activeSession,"Generated compatibility session persists on subsequent save");
            File.WriteAllText(path,"{\"Workspace\":{\"Schema\":999}}");
            var corrupt=new Profiles(path);
            assert(corrupt.LoadError is not null,"Unsupported schema reported");
            corrupt.EditWorkspace(state=>state.Draft=new(new(Guid.NewGuid(),"Recovered",0,new()),0));
            assert(Directory.GetFiles(folder,"settings.json.invalid-*").Length==1,"Damaged original preserved before recovery");
            assert(new Profiles(path).ReadWorkspace().Draft?.Preset.Name=="Recovered","Recovery writes a valid aggregate");
        }
        finally { if(Directory.Exists(folder))Directory.Delete(folder,true); }
    }
    private static void Reject(Action action,Action<bool,string> assert,string label)
    {
        bool rejected=false;
        try{action();}catch(InvalidDataException){rejected=true;}
        assert(rejected,label);
    }
}
