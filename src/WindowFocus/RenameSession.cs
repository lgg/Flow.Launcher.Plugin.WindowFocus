namespace WindowFocus;

internal sealed record RenameDraft(Identity Target,string Title,string Alias,string Group,bool EditingGroup,long Revision,long SessionId)
{
    public string Value => EditingGroup?Group:Alias;
    public string Prompt => EditingGroup?"group":"name";
}

internal sealed class RenameSession
{
    internal const int MaxLength=120;
    private RenameDraft? draft;
    private long revision;
    public RenameDraft? Current => Volatile.Read(ref draft);

    public RenameDraft Start(Identity target,string title,string alias,string group)
    {
        long id=++revision;
        return Publish(new(target,title,alias,group,false,id,id));
    }

    private RenameDraft Publish(RenameDraft value)
    {
        Volatile.Write(ref draft,value);
        return value;
    }

    public static bool TryRead(string query,out bool group,out string value)
    {
        const string namePrefix="edit name";
        const string groupPrefix="edit group";
        group=false;value="";
        string prefix;
        if(query.Equals(namePrefix,StringComparison.OrdinalIgnoreCase) || query.StartsWith(namePrefix+" ",StringComparison.OrdinalIgnoreCase))prefix=namePrefix;
        else if(query.Equals(groupPrefix,StringComparison.OrdinalIgnoreCase) || query.StartsWith(groupPrefix+" ",StringComparison.OrdinalIgnoreCase)){group=true;prefix=groupPrefix;}
        else return false;
        value=query.Length>prefix.Length?query[(prefix.Length+1)..]:"";
        return true;
    }

    public RenameDraft? Update(bool group,string value)
    {
        if(draft is null || draft.EditingGroup!=group)return null;
        if(draft.Value==value)return draft;
        return Publish(group?draft with{Group=value,Revision=++revision}:draft with{Alias=value,Revision=++revision});
    }

    public RenameDraft? SwitchField(long expected,bool group)
    {
        if(draft is null || draft.Revision!=expected)return null;
        return Publish(draft with{EditingGroup=group,Revision=++revision});
    }

    public RenameDraft? Confirm(long expected)
    {
        if(draft is null || draft.Revision!=expected || draft.Alias.Trim().Length>MaxLength || draft.Group.Trim().Length>MaxLength)return null;
        return draft;
    }

    public bool Cancel(long expected)
    {
        if(draft?.Revision!=expected)return false;
        Volatile.Write(ref draft,null);
        ++revision;
        return true;
    }
}
