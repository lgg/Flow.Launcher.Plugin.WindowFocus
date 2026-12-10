using System.IO;

namespace WindowFocus;

internal sealed record WindowEvidence(Identity Key,string Application,string WindowClass);
internal sealed record BindingResolution(Guid ProfileId,Identity? Exact,IReadOnlyList<Identity> Candidates);
internal static class WorkspaceMatching
{
    // A native marker is proof only for the lifetime of the original window. App/class matches are suggestions.
    public static IReadOnlyList<BindingResolution> Resolve(IReadOnlyList<DurableProfile> profiles,IReadOnlyList<WindowEvidence> windows)
    {
        var byKey=windows.Where(w=>w.Key.Marker>0).GroupBy(w=>w.Key.RecordKey).ToDictionary(g=>g.Key,g=>g.ToArray());
        var reserved=new HashSet<string>(StringComparer.Ordinal);
        var exact=new Dictionary<Guid,Identity>();
        foreach(var p in profiles)
            if(p.Binding is not null&&byKey.TryGetValue(p.Binding,out var found)&&found.Length==1&&reserved.Add(p.Binding))
                exact.Add(p.Id,found[0].Key);
        var candidates=windows.Where(w=>!reserved.Contains(w.Key.RecordKey)&&w.Key.Started>0)
            .GroupBy(w=>(w.Application.ToUpperInvariant(),w.WindowClass)).ToDictionary(g=>g.Key,g=>g.Select(w=>w.Key).Distinct().ToArray());
        return profiles.Select(p=>new BindingResolution(p.Id,exact.GetValueOrDefault(p.Id),
            exact.ContainsKey(p.Id)||string.IsNullOrWhiteSpace(p.Application)||string.IsNullOrWhiteSpace(p.WindowClass)
                ?Array.Empty<Identity>():candidates.GetValueOrDefault((p.Application.ToUpperInvariant(),p.WindowClass))??Array.Empty<Identity>())).ToArray();
    }
    public static void Bind(WorkspaceState state,Guid profileId,WindowEvidence window)
    {
        if(window.Key.Marker<=0||window.Key.Started<=0)throw new InvalidDataException("A verified native binding is required.");
        int index=state.Profiles.FindIndex(p=>p.Id==profileId);
        if(index<0)throw new InvalidDataException("The selected profile no longer exists.");
        if(state.Profiles.Any(p=>p.Id!=profileId&&p.Binding==window.Key.RecordKey))
            throw new InvalidDataException("This window already belongs to another profile. Unbind it first.");
        if(state.Profiles[index].Binding!=window.Key.RecordKey)
            ResetBindingState(state,profileId,state.Profiles[index].Binding,window.Key.RecordKey);
        state.Profiles[index]=state.Profiles[index] with{Binding=window.Key.RecordKey,Application=window.Application,WindowClass=window.WindowClass};
    }
    public static void Unbind(WorkspaceState state,Guid profileId)
    {
        int index=state.Profiles.FindIndex(p=>p.Id==profileId);
        if(index<0)throw new InvalidDataException("The selected profile no longer exists.");
        if(state.Profiles[index].Binding is { } binding)ResetBindingState(state,profileId,binding,null);
        state.Profiles[index]=state.Profiles[index] with{Binding=null};
    }
    internal static void ResetBindingState(WorkspaceState state,Guid profileId,string? oldBinding,string? newBinding)
    {
        state.LateHandled.RemoveAll(key=>key==oldBinding||key==newBinding);
        foreach(var zone in state.SessionStacks.Where(pair=>pair.Value==profileId).Select(pair=>pair.Key).ToArray())
            state.SessionStacks.Remove(zone);
        if(state.ActivePreset.HasValue)state.ActiveSession=Guid.NewGuid();
    }
    public static bool IsIgnored(IReadOnlyList<IgnoreRule> rules,Identity key,string application,string windowClass,string title)
    {
        foreach(var rule in rules)
        {
            if(!rule.Enabled)continue;
            bool matched=rule.Kind switch
            {
                IgnoreKind.LiveWindow=>key.Marker>0&&string.Equals(rule.Pattern,key.RecordKey,StringComparison.Ordinal),
                IgnoreKind.Application=>string.Equals(rule.Pattern,application,StringComparison.OrdinalIgnoreCase),
                IgnoreKind.Class=>string.Equals(rule.Pattern,windowClass,StringComparison.Ordinal),
                IgnoreKind.TitlePattern=>TitleMatches(rule.Pattern,title),
                _=>false
            };
            if(matched)return true;
        }
        return false;
    }
    // Wildcards '*' and '?' only; all other characters are literal. Bounded wildcard matching, no regex backtracking.
    internal static bool TitleMatches(string pattern,string title)
    {
        if(pattern.Length>1024||title.Length>4096)return false;
        int p=0,t=0,star=-1,retry=0;
        while(t<title.Length)
        {
            if(p<pattern.Length&&(pattern[p]=='?'||char.ToUpperInvariant(pattern[p])==char.ToUpperInvariant(title[t]))&&pattern[p]!='*'){p++;t++;continue;}
            if(p<pattern.Length&&pattern[p]=='*'){star=p++;retry=t;continue;}
            if(star<0)return false;
            p=star+1;t=++retry;
        }
        while(p<pattern.Length&&pattern[p]=='*')p++;
        return p==pattern.Length;
    }
}
