namespace WindowFocus;

internal sealed record SearchItem(string Alias,string Title,string App,string Group,string Monitor,string Desktop,int MonitorNumber,int DesktopNumber,bool Named,bool Favorite,bool Lost,bool Minimized,bool Current,bool Recent);
internal readonly record struct SearchTerm(string Value, bool Literal);

internal static class Search
{
    public static bool TryRenameQuery(string query,out string filter)
    {
        query=query.Trim();
        const string command="rename";
        if(query.Equals(command,StringComparison.OrdinalIgnoreCase))
        {
            filter="";return true;
        }
        if(query.Length>command.Length && query.StartsWith(command,StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(query[command.Length]))
        {
            filter=query[command.Length..].Trim();return true;
        }
        filter=query;return false;
    }

    public static IEnumerable<SearchTerm> Parse(string query)
    {
        var value = new System.Text.StringBuilder();
        bool quoted = false, literal = false;
        foreach (char ch in query)
        {
            if (ch == '"')
            {
                if (!quoted && value.Length == 0) literal = true;
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (value.Length > 0) yield return new(value.ToString(), literal);
                value.Clear();
                literal = false;
            }
            else value.Append(ch);
        }
        if (value.Length > 0) yield return new(value.ToString(), literal);
    }

    public static bool HasLostFilter(string query) => Parse(query).Any(t => !t.Literal && t.Value.Equals("lost", StringComparison.OrdinalIgnoreCase));

    public static int? Score(SearchItem w,string query,bool preferNamed) => Score(w,Parse(query).ToArray(),preferNamed);

    public static int? Score(SearchItem w,IReadOnlyList<SearchTerm> terms,bool preferNamed)
    {
        int score = 100 + (w.Favorite ? 70 : 0) + (preferNamed && w.Named ? 45 : 0) + (w.Recent ? 20 : 0) + (w.Current ? 5 : 0);
        foreach (var term in terms)
        {
            string t = term.Value.ToLowerInvariant();
            if (!term.Literal)
            {
                bool? filter = t switch { "named" => w.Named, "favorites" => w.Favorite, "lost" => w.Lost, "minimized" => w.Minimized, "current" => w.Current, _ => null };
                if (filter.HasValue) { if (!filter.Value) return null; continue; }
                if (t.Length > 1 && (t[0] == 'm' || t[0] == 'd') && int.TryParse(t[1..], out int number))
                {
                    if (number <= 0 || (t[0] == 'm' ? w.MonitorNumber : w.DesktopNumber) != number) return null;
                    continue;
                }
                if (t.StartsWith("group:"))
                {
                    if (t.Length == 6 ? string.IsNullOrWhiteSpace(w.Group) : !w.Group.Contains(t[6..], StringComparison.OrdinalIgnoreCase)) return null;
                    continue;
                }
            }
            int match = Math.Max(Math.Max(Match(w.Alias,t,90),Match(w.Title,t,55)),Math.Max(Match(w.App,t,45),Math.Max(Match(w.Group,t,35),Math.Max(Match(w.Monitor,t,20),Match(w.Desktop,t,20)))));
            if (match == 0) return null;
            score += match;
        }
        return score;
    }

    private static int Match(string text, string token, int weight)
    {
        if (text.Equals(token, StringComparison.OrdinalIgnoreCase)) return weight + 20;
        if (text.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return weight + 10;
        return text.Contains(token, StringComparison.OrdinalIgnoreCase) ? weight : 0;
    }
}
