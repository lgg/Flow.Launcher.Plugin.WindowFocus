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
}
internal sealed class Profiles
{
    private readonly object gate=new();
    private readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WindowFocus","settings.json");
    private UserSettings state=new();
    public string? LoadError {get;private set;}
    public Profiles()
    {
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
        value.MonitorNames=new(value.MonitorNames,StringComparer.OrdinalIgnoreCase);
        return value;
    }
    private static string Key(Identity k) => $"{k.Handle.ToInt64():X}:{k.Pid}:{k.Thread}:{k.Started}:{k.Marker:X}";
    public Profile Get(Identity k)
    {
        lock(gate) return k.Marker!=0 && state.Profiles.TryGetValue(Key(k),out var p)?p:new();
    }
    public string MonitorName(Monitor? m)
    {
        if(m is null) return "Monitor ?";
        lock(gate) return state.MonitorNames.TryGetValue(m.Device,out var n)?$"M{m.Number} · {n}":$"M{m.Number}";
    }
    public bool PreferNamed {get {lock(gate)return state.PreferNamed;}}
    public bool CurrentOnly {get {lock(gate)return state.CurrentOnly;}}
    public void Set(Identity k,Profile p)
    {
        if(k.Marker==0 || !WindowRegistry.Alive(k)) throw new InvalidOperationException("A durable identity is unavailable for this window. It may be elevated or closed.");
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
            var next=Clone();
            next.Profiles.Clear();
            Write(destination,next);
        }
    }
    public void Import(string source)
    {
        lock(gate)
        {
            var next=Read(source);
            next.Profiles=new(state.Profiles);
            Commit(next);
        }
    }
    private UserSettings Clone()=>new(){Profiles=new(state.Profiles),MonitorNames=new(state.MonitorNames,StringComparer.OrdinalIgnoreCase),PreferNamed=state.PreferNamed,CurrentOnly=state.CurrentOnly};
    private void Commit(UserSettings next)
    {
        foreach(var key in next.Profiles.Keys.ToArray())
        {
            var fields=key.Split(':');
            if(fields.Length!=5 || !long.TryParse(fields[0],System.Globalization.NumberStyles.HexNumber,null,out long handle) ||
               !uint.TryParse(fields[1],out uint pid) || !uint.TryParse(fields[2],out uint thread) || !long.TryParse(fields[3],out long started) ||
               !long.TryParse(fields[4],System.Globalization.NumberStyles.HexNumber,null,out long marker) || marker==0 ||
               !WindowRegistry.Alive(new Identity(new nint(handle),pid,thread,started,marker))) next.Profiles.Remove(key);
        }
        if(LoadError is not null && File.Exists(path)) File.Copy(path,path+".invalid-"+DateTime.UtcNow.Ticks);
        Write(path,next);
        state=next;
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
