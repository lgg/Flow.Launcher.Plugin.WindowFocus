using System.Text.Json;
using System.IO;

namespace WindowFocus;

internal sealed record Profile(string Alias="",string Group="",bool Favorite=false);
internal sealed class UserSettings
{
    public UserSettings() { }
    public Dictionary<string,Profile> Profiles {get;set;}=new();
    public WorkspaceState? Workspace {get;set;}
    public Dictionary<string,string> MonitorNames {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public bool PreferNamed {get;set;}=true;
    public bool CurrentOnly {get;set;}
    public bool AdvancedDesktopActions {get;set;}
    public bool UseDialogEditor {get;set;}
}
internal sealed class Profiles
{
    private readonly object gate=new();
    private readonly string path;
    private UserSettings state=new();
    public string? LoadError {get;private set;}
    public Profiles(string? settingsPath = null)
    {
        path = Path.GetFullPath(settingsPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WindowFocus","settings.json"));
        try
        {
            if(File.Exists(path))
            {
                state=Read(path);
                if(state.Workspace is null)
                {
                    var migrated=Clone();
                    migrated.Workspace=new WorkspaceState();
                    foreach(var entry in migrated.Profiles)
                        migrated.Workspace.Profiles.Add(new(Guid.NewGuid(),entry.Value,Identity.TryParse(entry.Key,out _)?entry.Key:null));
                    migrated.Workspace.Validate();
                    string backup=path+".v1.bak";
                    if(!File.Exists(backup))File.Copy(path,backup);
                    Write(path,migrated);
                    state=migrated;
                }
            }
            else state.Workspace=new WorkspaceState();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { state=new UserSettings{Workspace=new WorkspaceState()}; LoadError=ex.Message; }
    }
    private static UserSettings Read(string source)
    {
        if(new FileInfo(source).Length>16*1024*1024)throw new InvalidDataException("Settings exceed 16 MiB.");
        var value=JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(source)) ?? throw new InvalidDataException("Settings are empty.");
        value.Workspace?.Validate();
        if(value.Profiles is null || value.MonitorNames is null || value.Profiles.Values.Any(p=>p is null || p.Alias is null || p.Group is null) || value.MonitorNames.Values.Any(n=>n is null))
            throw new InvalidDataException("Invalid settings structure.");
        var normalized=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in value.MonitorNames) normalized[entry.Key]=entry.Value;
        value.MonitorNames=normalized;
        if(value.Workspace is { } ws)value.Profiles=ws.Profiles.Where(p=>p.Binding is not null&&p.Details!=new Profile()&&Identity.TryParse(p.Binding,out var key)&&key is not null&&WindowIdentity.IsAlive(key)).ToDictionary(p=>p.Binding!,p=>p.Details);
        return value;
    }
    private static string Key(Identity k) => k.RecordKey;
    public Profile Get(Identity k)
    {
        var current=Volatile.Read(ref state);
        return k.Marker!=0 && current.Profiles.TryGetValue(Key(k),out var p)?p:new();
    }
    public string MonitorName(Monitor? m)
    {
        if(m is null) return "Monitor ?";
        var current=Volatile.Read(ref state);
        if(m.StableId is { } id&&current.MonitorNames.TryGetValue(id,out var stable))return $"M{m.Number} · {stable}";
        return current.MonitorNames.TryGetValue(m.Device,out var name)?$"M{m.Number} · {name}":$"M{m.Number}";
    }
    public bool PreferNamed => Volatile.Read(ref state).PreferNamed;
    public bool CurrentOnly => Volatile.Read(ref state).CurrentOnly;
    public bool UseDialogEditor => Volatile.Read(ref state).UseDialogEditor;
    public void SetDialogEditor(bool enabled)
    {
        lock(gate){var next=Clone();next.UseDialogEditor=enabled;Commit(next);}
    }
    public bool AdvancedDesktopActions => Volatile.Read(ref state).AdvancedDesktopActions;
    public void SetAdvancedDesktopActions(bool enabled)
    {
        lock(gate){var next=Clone();next.AdvancedDesktopActions=enabled;Commit(next);}
    }
    public void Set(Identity k,Profile p,string? application=null,string? windowClass=null)
    {
        if(k.Marker==0 || !WindowIdentity.IsAlive(k)) throw new InvalidOperationException("A durable identity is unavailable for this window. It may be elevated or closed.");
        lock(gate)
        {
            var next=Clone();
            if(p==new Profile()) next.Profiles.Remove(Key(k)); else next.Profiles[Key(k)]=p;
            var ws=next.Workspace??=new WorkspaceState();
            int index=ws.Profiles.FindIndex(x=>x.Binding==Key(k));
            if(index>=0)ws.Profiles[index]=ws.Profiles[index] with{Details=p,Application=application??ws.Profiles[index].Application,WindowClass=windowClass??ws.Profiles[index].WindowClass};
            else if(p!=new Profile())
            {
                var id=Guid.NewGuid();WorkspaceMatching.ResetBindingState(ws,id,null,Key(k));
                ws.Profiles.Add(new(id,p,Key(k),application,windowClass));
            }
            Commit(next);
        }
    }
    public void RenameMonitor(Monitor m,string name)
    {
        lock(gate)
        {
            var next=Clone();
            string key=m.StableId??m.Device;
            if(m.StableId is not null)next.MonitorNames.Remove(m.Device);
            if(string.IsNullOrWhiteSpace(name)) next.MonitorNames.Remove(key); else next.MonitorNames[key]=name.Trim();
            Commit(next);
        }
    }
    public void Options(bool prefer,bool currentOnly)
    {
        lock(gate){var next=Clone();next.PreferNamed=prefer;next.CurrentOnly=currentOnly;Commit(next);}
    }
    public void RequireExternalPath(string destination)
    {
        if(string.Equals(Path.GetFullPath(destination),path,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Choose a separate file from the active settings.");
    }
    public void Export(string destination)
    {
        lock(gate)
        {
            if(string.Equals(Path.GetFullPath(destination),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a separate export file; the active settings file contains live aliases.");
            var next=Clone();
            next.Profiles.Clear();
            next.Workspace=null;
            next.AdvancedDesktopActions=false;
            Write(destination,next);
        }
    }
    public void Import(string source)
    {
        lock(gate)
        {
            var next=Read(source);
            next.Profiles=new(state.Profiles);
            next.Workspace=Clone().Workspace;
            next.AdvancedDesktopActions=state.AdvancedDesktopActions;
            Commit(next);
        }
    }
    private UserSettings Clone()=>new(){Workspace=CopyWorkspace(state.Workspace),Profiles=new(state.Profiles),MonitorNames=new(state.MonitorNames,StringComparer.OrdinalIgnoreCase),PreferNamed=state.PreferNamed,CurrentOnly=state.CurrentOnly,AdvancedDesktopActions=state.AdvancedDesktopActions,UseDialogEditor=state.UseDialogEditor};
    private static WorkspaceState? CopyWorkspace(WorkspaceState? value)=>value is null?null:
        JsonSerializer.Deserialize<WorkspaceState>(JsonSerializer.Serialize(value));
    public (Guid Id,long Revision,Guid Session,LatePolicy Policy)? LateConfiguration
    {
        get
        {
            var ws=Volatile.Read(ref state).Workspace;
            if(ws is null||ws.ActivePreset is not { } id||ws.ActiveRevision is not { } rev||ws.LatePaused||ws.Draft is not null)return null;
            var preset=ws.Presets.FirstOrDefault(p=>p.Id==id&&p.Revision==rev);
            return preset is null||preset.Late==LatePolicy.Manual?null:(id,rev,ws.ActiveSession,preset.Late);
        }
    }
    public IReadOnlyList<IgnoreRule> IgnoreRules => Volatile.Read(ref state).Workspace?.IgnoreRules.ToArray()??Array.Empty<IgnoreRule>();
    public WorkspaceState ReadWorkspace()
    {
        lock(gate)return CopyWorkspace(state.Workspace)??new WorkspaceState();
    }
    public void EditWorkspace(Action<WorkspaceState> edit)
    {
        lock(gate)
        {
            var next=Clone();
            var workspace=next.Workspace??=new WorkspaceState();
            edit(workspace);
            workspace.Validate();
            bool changed=state.Workspace is null||!state.Workspace.Profiles.SequenceEqual(workspace.Profiles);
            if(changed)next.Profiles=workspace.Profiles.Where(p=>p.Binding is not null && p.Details!=new Profile())
                .ToDictionary(p=>p.Binding!,p=>p.Details);
            next.Workspace=CopyWorkspace(workspace);
            Commit(next,changed);
        }
    }
    private void Commit(UserSettings next,bool prune=true)
    {
        if(prune)foreach(var key in next.Profiles.Keys.ToArray())
        {
            if(!Identity.TryParse(key,out var identity) || identity is null || !WindowIdentity.IsAlive(identity)) next.Profiles.Remove(key);
        }
        next.Workspace?.Validate();
        if(LoadError is not null && File.Exists(path)) File.Copy(path,path+".invalid-"+DateTime.UtcNow.Ticks);
        Write(path,next);
        Volatile.Write(ref state,next);
        LoadError=null;
    }
    private static void Write(string destination,UserSettings value)
    {
        var folder=Path.GetDirectoryName(Path.GetFullPath(destination))!;
        Directory.CreateDirectory(folder);
        string tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(value,new JsonSerializerOptions{WriteIndented=true});
            if(bytes.Length>16*1024*1024)throw new InvalidDataException("Settings exceed 16 MiB.");
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { stream.Write(bytes);stream.Flush(true); }
            File.Move(tmp,destination,true);
        }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
}
