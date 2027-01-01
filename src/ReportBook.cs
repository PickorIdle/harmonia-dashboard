// Keeps the hunt reports: what a team earned at a place, at which levels, and with which routines.
// A report is written down once, when the user asks for it, and stays until the user deletes it. Here it is also turned into text.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Serialization;

// Each: gold for one, 0 when nobody buys it.
public class ReportItem { [XmlAttribute] public string Name = ""; [XmlAttribute] public int Count, Each; }

// One character at the moment of the report. A value is null when it was not read with certainty.
public class ReportMember
{
    public int Index;                        // the game, 0 to 11
    public string Name = "", Vocation = "";
    public int? Level;
    public double? XpHour, ProfitHour, TotalXp;
    public double? Loot;                     // what all its loot is worth, as the game shows it
    public string Code = "", CodeNote = "";  // the code of its routine, and something like "14 waypoints"
    // Only older reports have these. They are kept in the file, but no longer read or shown.
    public int Coins;
    public List<ReportItem> Items = new List<ReportItem>();
    public bool LootWhole;                   // false: something may be missing in Items
    public string Trouble = "";              // what could not be read, in plain words
}

public class HuntReport
{
    public DateTime At;
    public int Team;                         // 0 is the first team
    public string TeamName = "", Place = "";
    public int? Minutes;                     // how long the hunt went on
    public List<ReportMember> Members = new List<ReportMember>();
}

// One line of a report. Text is for the window, Chat is the same for Discord, where signs make the headings and bold words; null: only in the window.
enum ReportInk { Plain, Title, Head, Dim, Note }
class ReportLine { public string Text, Chat; public ReportInk Kind; }

// Only for the thread of the window, like the other logs.
public class ReportBook
{
    // One for all, because Windows compiles a new one each time and never lets go of it.
    static readonly XmlSerializer Xml = new XmlSerializer(typeof(List<HuntReport>), new XmlRootAttribute("reports"));

    readonly string path;
    readonly List<HuntReport> all = new List<HuntReport>();   // newest first

    public IList<HuntReport> All { get { return all.AsReadOnly(); } }
    public int Version { get; private set; }

    ReportBook(string folder) { path = Path.Combine(folder, "reports.xml"); }

    // A report that is in here already is not doubled, only saved again with what was added to it.
    public void Add(HuntReport r)
    {
        if (r == null) return;
        Mend(r); all.Remove(r); Insert(r); Recall();
        Version++; Save();
    }

    public void Remove(HuntReport r) { if (!all.Remove(r)) return; Version++; Save(); }

    void Insert(HuntReport r)
    {
        int i = 0; while (i < all.Count && all[i].At > r.At) i++;
        all.Insert(i, r);
    }

    // A game that was closed or not read whole does not tell its vocation. An older report of the same character does.
    void Recall()
    {
        var known = new Dictionary<string, string>();
        foreach (var r in all) foreach (var m in r.Members) if (m.Vocation != "" && !known.ContainsKey(m.Index + " " + m.Name)) known[m.Index + " " + m.Name] = m.Vocation;
        foreach (var r in all) foreach (var m in r.Members) if (m.Vocation == "") { string v; if (known.TryGetValue(m.Index + " " + m.Name, out v)) m.Vocation = v; }
    }

    // The rest may count on lists and texts that are there. A character that a file cannot hold would keep all reports from being saved.
    static void Mend(HuntReport r)
    {
        r.TeamName = Clean(r.TeamName); r.Place = Clean(r.Place);
        if (r.Members == null) r.Members = new List<ReportMember>();
        r.Members.RemoveAll(delegate(ReportMember m) { return m == null; });
        foreach (var m in r.Members)
        {
            m.Name = Clean(m.Name); m.Vocation = Clean(m.Vocation); m.Code = Clean(m.Code); m.CodeNote = Clean(m.CodeNote); m.Trouble = Clean(m.Trouble);
            if (m.Items == null) m.Items = new List<ReportItem>();
            m.Items.RemoveAll(delegate(ReportItem i) { return i == null; });
            foreach (var i in m.Items) i.Name = Clean(i.Name);
        }
    }

    // All of these are short words on one line.
    static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var b = new StringBuilder();
        foreach (char c in s) if (char.IsWhiteSpace(c)) b.Append(' '); else if (!char.IsControl(c) && XmlConvert.IsXmlChar(c)) b.Append(c);
        return b.ToString().Trim();
    }

    // ---- Text ----

    // One report for a chat.
    public static string Text(HuntReport r) { return Chat(Lines(r)); }

    static string Chat(List<ReportLine> lines)
    {
        var b = new StringBuilder();
        foreach (var l in lines) if (l.Chat != null) b.Append(b.Length == 0 ? "" : Environment.NewLine).Append(l.Chat);
        return b.ToString();
    }

    // All places of a team as one message, the best XP first. Of a place with more reports only the newest counts.
    public string TeamText(int team)
    {
        var places = new List<HuntReport>();
        foreach (var r in all) if (r.Team == team && !places.Exists(delegate(HuntReport o) { return string.Equals(o.Place, r.Place, StringComparison.OrdinalIgnoreCase); })) places.Add(r);
        if (places.Count == 0) return "";
        HuntReport newest = places[0]; var b = new StringBuilder("# " + TeamOf(newest));
        int low = int.MaxValue; foreach (var m in newest.Members) if (m.Level != null) low = Math.Min(low, m.Level.Value);
        if (low < int.MaxValue) b.Append(" - level ").Append(low < 10 ? low : low / 10 * 10).Append("+");
        string kinds = ""; bool sure = newest.Members.Count > 0;
        foreach (string c in new[] { "Knight", "Sorcerer", "Druid", "Paladin" }) foreach (var m in newest.Members) if (Calling(m) == c) kinds += (kinds == "" ? "" : ", ") + (c == "Knight" ? "EK" : c == "Sorcerer" ? "MS" : c == "Druid" ? "ED" : "RP");
        foreach (var m in newest.Members) if (Calling(m) == "") sure = false;
        if (sure) b.Append(" (").Append(kinds).Append(")");
        var order = new List<HuntReport>(places);
        places.Sort(delegate(HuntReport x, HuntReport y) { int by = Xp(y).CompareTo(Xp(x)); return by != 0 ? by : order.IndexOf(x).CompareTo(order.IndexOf(y)); });
        foreach (var r in places) b.Append(Environment.NewLine).Append(Environment.NewLine).Append(Chat(Lines(r, false)));
        return b.ToString();
    }

    static string TeamOf(HuntReport r) { return r.TeamName != "" ? r.TeamName : "Team " + (r.Team + 1); }
    // For each one that was read, so that a closed game does not push a good place down.
    static double Xp(HuntReport r) { List<double> v = Read(r, delegate(ReportMember m) { return m.XpHour; }); return v.Count == 0 ? double.MinValue : Middle(v); }

    static readonly string[] Callings = { "Knight", "Druid", "Sorcerer", "Paladin" };
    // "Elder Druid" is a druid too.
    static string Calling(ReportMember m) { foreach (string c in Callings) if (m.Vocation.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0) return c; return ""; }

    // Reports never show the names of the characters, only what they are. Two of a kind in one team get a number, in the order of the games.
    static string NameOf(ReportMember m, List<ReportMember> team)
    {
        string c = Calling(m); if (c == "") return "Character " + (m.Index + 1);
        int same = 0, before = 0; foreach (var o in team) if (Calling(o) == c) { same++; if (o.Index < m.Index) before++; }
        return same < 2 ? c : c + " " + (before + 1);
    }

    internal static List<ReportLine> Lines(HuntReport r) { return Lines(r, true); }

    static List<ReportLine> Lines(HuntReport r, bool team)
    {
        Mend(r); var to = new List<ReportLine>();
        string place = r.Place == "" ? "Unknown place" : r.Place;
        Put(to, ReportInk.Title, place, "## " + place);
        string when = (team ? TeamOf(r) + " | " : "") + (r.Minutes == null ? "" : Say.Length(TimeSpan.FromMinutes(r.Minutes.Value)) + " | ") + r.At.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        Put(to, ReportInk.Dim, when, when); Put(to, ReportInk.Plain, "", null);

        List<double> xp = Read(r, delegate(ReportMember m) { return m.XpHour; }), profit = Read(r, delegate(ReportMember m) { return m.ProfitHour; });
        int of = r.Members.Count;
        if (xp.Count > 0) Number(to, "XP/h:", of < 2 ? Near(xp[0]) : Each(xp) + ", " + Say.Short(Sum(xp), false) + " together" + Part(xp.Count, of));
        if (profit.Count > 0) Number(to, "Profit/h:", Say.Short(Sum(profit), true) + (of < 2 ? "" : " together" + Part(profit.Count, of)));
        if (xp.Count + profit.Count > 0) Put(to, ReportInk.Plain, "", null);

        var members = new List<ReportMember>(r.Members);
        members.Sort(delegate(ReportMember a, ReportMember b) { int by = Rank(a).CompareTo(Rank(b)); return by != 0 ? by : a.Index.CompareTo(b.Index); });
        foreach (var m in members)
        {
            string name = NameOf(m, r.Members), level = m.Level == null ? "" : " (" + m.Level + ")", gain = m.ProfitHour == null ? "" : Say.Short(m.ProfitHour, true) + "/h";
            string way = m.Code != "" && m.CodeNote != "" && char.IsDigit(m.CodeNote[0]) ? " | " + m.CodeNote : ""; // only who leads the way has one
            string text = gain + (m.Code == "" ? "" : (gain == "" ? "" : " | ") + m.Code) + way, chat = gain + (m.Code == "" ? "" : (gain == "" ? "" : " | ") + "`" + m.Code + "`") + way;
            if (text == "") text = chat = "not read";
            Put(to, ReportInk.Plain, name + level + ": " + text, "- **" + name + "**" + level + ": " + chat);
        }

        // What is missing, in the window only: in the words of the reader, or else here.
        bool first = true;
        foreach (var m in members)
        {
            string lacks = (m.XpHour == null && !Told(m, "XP") ? "XP/h, " : "") + (m.ProfitHour == null && !Told(m, "profit") ? "profit/h, " : "") + (m.Code == "" && m.Trouble == "" ? "routine, " : "");
            string note = m.Trouble + (lacks == "" ? "" : (m.Trouble == "" ? "" : " ") + "Not read: " + lacks.Substring(0, lacks.Length - 2) + "."); if (note == "") continue;
            if (first) { Put(to, ReportInk.Plain, "", null); first = false; }
            Put(to, ReportInk.Note, NameOf(m, r.Members) + ": " + note, null);
        }
        return to;
    }

    static void Put(List<ReportLine> to, ReportInk kind, string text, string chat) { to.Add(new ReportLine { Kind = kind, Text = text, Chat = chat }); }
    static void Number(List<ReportLine> to, string label, string value) { Put(to, ReportInk.Head, label + " " + value, "**" + label + "** " + value); }

    static int Rank(ReportMember m) { int i = Array.IndexOf(new[] { "Knight", "Paladin", "Sorcerer", "Druid" }, Calling(m)); return i < 0 ? 9 : i; }
    static bool Told(ReportMember m, string word) { return m.Trouble.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0; }

    static List<double> Read(HuntReport r, Func<ReportMember, double?> pick) { var v = new List<double>(); foreach (var m in r.Members) { double? x = pick(m); if (x != null) v.Add(x.Value); } return v; }
    static double Sum(List<double> v) { double s = 0; foreach (double x in v) s += x; return s; }
    static double Middle(List<double> v) { var s = new List<double>(v); s.Sort(); return (s[(s.Count - 1) / 2] + s[s.Count / 2]) / 2; }
    // A sum without everybody says so, because it would look too low.
    static string Part(int read, int of) { return read == of ? "" : " (" + read + " of " + of + " read)"; }

    // A team shares its XP, so one number does for all. When they differ after all, both ends are told.
    static string Each(List<double> v)
    {
        var s = new List<double>(v); s.Sort(); double low = s[0], high = s[s.Count - 1];
        return (high - low > Math.Abs(Middle(s)) * 0.05 ? Near(low) + " to " + Near(high) : Near(Middle(s))) + " each";
    }
    static string Near(double v) { return v >= 999.5 && v < 999500 ? Say.Format(v / 1000, "0") + "k" : Say.Short(v, false); }

    // ---- File ----

    void Save()
    {
        try
        {
            string tmp = path + ".tmp";
            using (var w = XmlWriter.Create(tmp, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) })) Xml.Serialize(w, all);
            SafeFile.Swap(tmp, path);
        }
        catch (Exception ex) { Diary.Note("the hunt reports could not be saved: " + ex.Message); }
    }

    public static ReportBook Load(string folder)
    {
        var book = new ReportBook(folder);
        if (!File.Exists(book.path)) return book;
        try
        {
            List<HuntReport> read;
            using (var s = new MemoryStream(Bytes(book.path))) read = (List<HuntReport>)Xml.Deserialize(s);
            foreach (var r in read) if (r != null) { Mend(r); book.all.Add(r); }
            // Sorting keeps no order between two of the same moment, so the place in the file decides then.
            var at = new Dictionary<HuntReport, int>(); foreach (var r in book.all) at[r] = at.Count;
            book.all.Sort(delegate(HuntReport a, HuntReport b) { int by = b.At.CompareTo(a.At); return by != 0 ? by : at[a].CompareTo(at[b]); });
            book.Recall();
        }
        catch (Exception ex)
        {
            // Kept for inspection; the next report starts a new file.
            Diary.Note("the saved hunt reports could not be read: " + ex.Message);
            try { File.Copy(book.path, book.path + ".bad", true); } catch (Exception) { }
            book = new ReportBook(folder);
        }
        return book;
    }

    // A virus scanner can hold the file for a moment. That does not make it a damaged one.
    static byte[] Bytes(string file)
    {
        for (int again = 0; ; again++)
            try { return File.ReadAllBytes(file); } catch (IOException) { if (again >= 5) throw; Thread.Sleep(40); }
    }
}
