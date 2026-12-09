using System.Text.Json;
using System.IO;

namespace WindowFocus;

internal sealed record Profile(string Alias="",string Group="",bool Favorite=false);
internal sealed class UserSettings
{
    public UserSettings() { }
    public Dictionary<string,Profile> Profiles {get;set;}=new();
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
            if(File.Exists(path)) state=Read(path);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { LoadError=ex.Message; }
    }
    private static UserSettings Read(string source)
    {
        var value=JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(source)) ?? throw new InvalidDataException("Settings are empty.");
        if(value.Profiles is null || value.MonitorNames is null || value.Profiles.Values.Any(p=>p is null || p.Alias is null || p.Group is null) || value.MonitorNames.Values.Any(n=>n is null))
            throw new InvalidDataException("Invalid settings structure.");
        var normalized=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in value.MonitorNames) normalized[entry.Key]=entry.Value;
        value.MonitorNames=normalized;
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
        return current.MonitorNames.TryGetValue(m.Device,out var n)?$"M{m.Number} · {n}":$"M{m.Number}";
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
    public void Set(Identity k,Profile p)
    {
        if(k.Marker==0 || !WindowIdentity.IsAlive(k)) throw new InvalidOperationException("A durable identity is unavailable for this window. It may be elevated or closed.");
        lock(gate)
        {
            var next=Clone();
            if(p==new Profile()) next.Profiles.Remove(Key(k)); else next.Profiles[Key(k)]=p;
            Commit(next);
        }
    }
    public void RenameMonitor(Monitor m,string name)
    {
        lock(gate)
        {
            var next=Clone();
            if(string.IsNullOrWhiteSpace(name)) next.MonitorNames.Remove(m.Device); else next.MonitorNames[m.Device]=name.Trim();
            Commit(next);
        }
    }
    public void Options(bool prefer,bool currentOnly)
    {
        lock(gate){var next=Clone();next.PreferNamed=prefer;next.CurrentOnly=currentOnly;Commit(next);}
    }
    public void Export(string destination)
    {
        lock(gate)
        {
            if(string.Equals(Path.GetFullPath(destination),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a separate export file; the active settings file contains live aliases.");
            var next=Clone();
            next.Profiles.Clear();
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
            next.AdvancedDesktopActions=state.AdvancedDesktopActions;
            Commit(next);
        }
    }
    private UserSettings Clone()=>new(){Profiles=new(state.Profiles),MonitorNames=new(state.MonitorNames,StringComparer.OrdinalIgnoreCase),PreferNamed=state.PreferNamed,CurrentOnly=state.CurrentOnly,AdvancedDesktopActions=state.AdvancedDesktopActions,UseDialogEditor=state.UseDialogEditor};
    private void Commit(UserSettings next)
    {
        foreach(var key in next.Profiles.Keys.ToArray())
        {
            if(!Identity.TryParse(key,out var identity) || identity is null || !WindowIdentity.IsAlive(identity)) next.Profiles.Remove(key);
        }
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
        try { File.WriteAllText(tmp,JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true})); File.Move(tmp,destination,true); }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
}
