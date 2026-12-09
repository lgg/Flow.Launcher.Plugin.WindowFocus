namespace WindowFocus;

internal sealed record SearchItem(string Alias,string Title,string App,string Group,string Monitor,string Desktop,int MonitorNumber,int DesktopNumber,bool Named,bool Favorite,bool Lost,bool Minimized,bool Current,bool Recent);
internal static class Search
{
    public static int? Score(SearchItem w,string query,bool preferNamed)
    {
        int score=100+(w.Favorite?70:0)+(preferNamed&&w.Named?45:0)+(w.Recent?20:0)+(w.Current?5:0);
        foreach(var term in query.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            string t=term.ToLowerInvariant();
            bool? filter=t switch {"named"=>w.Named,"favorites"=>w.Favorite,"lost"=>w.Lost,"minimized"=>w.Minimized,"current"=>w.Current,_=>null};
            if(filter.HasValue){if(!filter.Value)return null;continue;}
            if(t.Length>1 && (t[0]=='m'||t[0]=='d') && int.TryParse(t[1..],out int number))
            { if((t[0]=='m'?w.MonitorNumber:w.DesktopNumber)!=number)return null;continue; }
            if(t.StartsWith("group:")){if(!w.Group.Contains(t[6..],StringComparison.OrdinalIgnoreCase))return null;continue;}
            int match=Math.Max(Math.Max(Match(w.Alias,t,90),Match(w.Title,t,55)),Math.Max(Match(w.App,t,45),Math.Max(Match(w.Group,t,35),Math.Max(Match(w.Monitor,t,20),Match(w.Desktop,t,20)))));
            if(match==0)return null;
            score+=match;
        }
        return score;
    }
    private static int Match(string text,string token,int weight)
    {
        if(text.Equals(token,StringComparison.OrdinalIgnoreCase))return weight+20;
        if(text.StartsWith(token,StringComparison.OrdinalIgnoreCase))return weight+10;
        if(text.Contains(token,StringComparison.OrdinalIgnoreCase))return weight;
        return 0;
    }
}
