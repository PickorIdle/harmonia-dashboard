// What the game itself tells under "Hunt statistics": the damage of every spell, rune and weapon, what was taken and from whom, and
// what the team did. Read as words, like the hunt report (see Report.cs). That part of the page has to be unfolded for it. It is
// unfolded with one click when the user asks for the numbers, and folded again when it was folded before. "Reset" stands right
// below it and is never pressed: it is not in the list of buttons that may be.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Xml;
using System.Xml.Serialization;

// One line with a bar: a spell, rune, weapon, monster or kind of damage. Detail: the game's own words, "40 casts · average 1,402 · best 2,437".
public class DamageLine { public string Name = "", Words = "", Detail = ""; public double Amount; }
public class DamageCount { public string Name = ""; public double Count; }

// A line of the table "Your team". Seen in every game of the team, also for those whose own game is not open.
public class DamageMate { public string Name = ""; public bool You; public double Dealt, Taken, Healed; public List<string> Notes = new List<string>(); }

public class DamageMember
{
    public DateTime At; public int Index; public string Name = "", Called = "", Trouble = "", Since = ""; // Called: its name in the game. Since: from when it counts, when that is not the whole hunt
    public int Seconds; public double Taken; public double? Kills;
    public List<DamageLine> Dealt = new List<DamageLine>(), Monsters = new List<DamageLine>(), Kinds = new List<DamageLine>();
    public List<DamageCount> Killed = new List<DamageCount>(), Spent = new List<DamageCount>();
    public List<DamageMate> Mates = new List<DamageMate>();

    [XmlIgnore] public bool Read { get { return Seconds > 0; } }
    [XmlIgnore] public double Total { get { double sum = 0; foreach (var l in Dealt) sum += l.Amount; return sum; } }
    public double PerSecond(double amount) { return Seconds > 0 ? amount / Seconds : 0; }
}

public class DamageReport
{
    public DateTime At; public int Team; public string Place = ""; public List<DamageMember> Members = new List<DamageMember>();

    // The member with this number: from its own game, or as its team saw it (then without spells). Null when nothing is known.
    // Full tells which of the two it is.
    public DamageMate Of(int index, out int seconds, out bool full)
    {
        full = false; seconds = 0; DamageMember own = Members.Find(delegate(DamageMember m) { return m.Index == index; });
        if (own != null && own.Read)
        {
            full = true; seconds = own.Seconds; DamageMate me = own.Mates.Find(delegate(DamageMate x) { return x.You; });
            return new DamageMate { Name = own.Name, You = true, Dealt = own.Total, Taken = own.Taken, Healed = me == null ? 0 : me.Healed, Notes = me == null ? new List<string>() : me.Notes };
        }
        DamageMember from = Witness(); if (from == null || own == null) return null;
        // By its name, or when only one is left over on both sides.
        DamageMate there = from.Mates.Find(delegate(DamageMate x) { return string.Equals(x.Name, own.Called != "" ? own.Called : own.Name, StringComparison.OrdinalIgnoreCase); });
        if (there == null)
        {
            List<DamageMate> left = from.Mates.FindAll(delegate(DamageMate x) { return !Members.Exists(delegate(DamageMember m) { return m.Read && m.Called == x.Name; }); });
            List<DamageMember> missing = Members.FindAll(delegate(DamageMember m) { return !m.Read; });
            if (left.Count == 1 && missing.Count == 1) there = left[0];
        }
        if (there != null) seconds = from.Seconds;
        return there;
    }

    // The game that has watched the longest tells about the others.
    public DamageMember Witness()
    {
        DamageMember best = null; foreach (var m in Members) if (m.Read && m.Mates.Count > 0 && (best == null || m.Seconds > best.Seconds)) best = m;
        return best;
    }
}

static class GameDamage
{
    // "124,014 · 34%"
    static readonly Regex Share = new Regex(@"^([\d,]+(?:\.\d+)?[kKmM]?) \u00B7 (?:<\s*)?\d+(?:\.\d+)?%$");

    // The words of an unfolded "Hunt statistics". False when they are not all there yet.
    public static bool Parse(List<GamePage.Word> all, DamageMember m)
    {
        int at = all.FindIndex(delegate(GamePage.Word w) { return GamePage.Is(w, GamePage.Fold); }); if (at < 0) return false;
        m.Seconds = 0; m.Taken = 0; m.Kills = null; m.Since = ""; m.Dealt.Clear(); m.Monsters.Clear(); m.Kinds.Clear(); m.Killed.Clear(); m.Spent.Clear(); m.Mates.Clear();
        string part = ""; var kept = new List<string>(); DamageLine line = null; DamageMate mate = null; var numbers = new List<double>();
        for (int i = at + 1; i < all.Count; i++)
        {
            string s = all[i].Text; if (all[i].Kind == ControlType.ListItem) continue;     // its words come once more by themselves
            if (all[i].Kind == ControlType.Button) { if (s == "Reset") continue; break; }  // the page goes on with something else
            if (s == "Monsters defeated" || s == "Spent this hunt" || s == "Damage dealt" || s == "Damage received" || s == "BY MONSTER" || s == "BY DAMAGE TYPE" || s == "Your team") { part = s; kept.Clear(); line = null; continue; }
            double? n = GamePage.Number(s);
            if (part == "")
            {
                Match t = Regex.Match(s, @"^(\d+):(\d\d):(\d\d) observed$");
                if (t.Success) m.Seconds = int.Parse(t.Groups[1].Value) * 3600 + int.Parse(t.Groups[2].Value) * 60 + int.Parse(t.Groups[3].Value);
                else if (s.StartsWith("Counting ") && s != "Counting the whole hunt") m.Since = s;
                else if (s == "monsters defeated" && kept.Count > 0) m.Kills = GamePage.Number(kept[kept.Count - 1]);
                kept.Add(s);
            }
            else if (part == "Monsters defeated" || part == "Spent this hunt")
            {
                if (n == null) { kept.Clear(); kept.Add(s); }
                else if (kept.Count > 0) { (part == "Spent this hunt" ? m.Spent : m.Killed).Add(new DamageCount { Name = kept[0], Count = n.Value }); kept.Clear(); }
            }
            else if (part == "Your team")
            {
                if (s == "Healed" && mate == null) { kept.Clear(); continue; }             // the last head of the table
                if (s == "you") { kept.Add(s); continue; }
                if (n == null && s != "\u2014" && s != "\u2013")
                {
                    if (mate != null && Regex.IsMatch(s, @" per gp$|^Healed teammates |supplies ")) { mate.Notes.Add(s); continue; }
                    kept.Clear(); kept.Add(s); numbers.Clear(); continue;
                }
                numbers.Add(n ?? 0); if (numbers.Count < 3 || kept.Count == 0) continue;
                m.Mates.Add(mate = new DamageMate { Name = kept[0], You = kept.Contains("you"), Dealt = numbers[0], Taken = numbers[1], Healed = numbers[2] }); kept.Clear(); numbers.Clear();
                if (mate.You) m.Called = mate.Name;
            }
            else
            {
                if (part == "Damage received") { if (n != null) m.Taken = n.Value; continue; }
                Match a = Share.Match(s);
                if (a.Success)
                {
                    if (kept.Count == 0) continue;
                    line = new DamageLine { Name = kept[0], Words = kept.Count > 1 ? kept[1] : "", Amount = GamePage.Number(a.Groups[1].Value) ?? 0 };
                    (part == "Damage dealt" ? m.Dealt : part == "BY MONSTER" ? m.Monsters : m.Kinds).Add(line); kept.Clear();
                }
                else if (line != null && kept.Count == 0 && s.IndexOf(" \u00B7 ", StringComparison.Ordinal) > 0) line.Detail = s;
                else kept.Add(s);
            }
        }
        return m.Seconds > 0 && m.Dealt.Count > 0;
    }

    // Runs beside the dashboard, never on its own thread: it waits for the page. What could not be read is told in Trouble.
    public static DamageMember Read(IntPtr window, int index, string name, out string place)
    {
        var m = new DamageMember { Index = index, Name = name }; place = "";
        // Chrome only makes these words once somebody asks, so the first look finds nearly nothing.
        List<GamePage.Word> all = GamePage.Until(window, 7000, delegate(List<GamePage.Word> a) { return GamePage.There(a, GamePage.Unfold) || GamePage.There(a, GamePage.Fold); });
        if (all == null) { m.Trouble = "No hunt was seen in this game."; return m; }
        int? minutes; place = GamePage.ReadHunt(all, new ReportMember(), out minutes);
        bool mine = !GamePage.There(all, GamePage.Fold), good = false;
        try
        {
            DateTime end = DateTime.Now.AddSeconds(15);
            while (!good && DateTime.Now < end)
            {
                all = GamePage.Try(window, false);
                if (GamePage.There(all, GamePage.Fold))
                {
                    // Without the table of the team the page may still be busy. A hunt alone has none.
                    good = Parse(all, m); if (good && m.Mates.Count == 0) { Thread.Sleep(400); all = GamePage.Try(window, false); good = Parse(all, m); }
                    if (!good) Thread.Sleep(300);
                }
                // A click can get lost while the PC is busy, so each round looks first where the page is.
                else if (GamePage.There(all, GamePage.Unfold)) { GamePage.Press(window, GamePage.Unfold); GamePage.Until(window, 2500, delegate(List<GamePage.Word> a) { return GamePage.There(a, GamePage.Fold); }); }
                else Thread.Sleep(300);
            }
        }
        finally
        {
            for (int i = 0; mine && i < 3 && GamePage.There(GamePage.Try(window, false), GamePage.Fold); i++)
            {
                GamePage.Press(window, GamePage.Fold); GamePage.Until(window, 1500, delegate(List<GamePage.Word> a) { return GamePage.There(a, GamePage.Unfold); });
            }
        }
        if (!good) { m.Seconds = 0; m.Trouble = "Its hunt statistics could not be read."; }
        return m;
    }
}

// The last numbers of each team, in damage.xml.
public class DamageBook
{
    static readonly XmlSerializer Xml = new XmlSerializer(typeof(List<DamageReport>));
    readonly string path; List<DamageReport> all = new List<DamageReport>();
    public int Version { get; private set; }

    DamageBook(string folder) { path = Path.Combine(folder, "damage.xml"); }

    public DamageReport Of(int team) { return all.Find(delegate(DamageReport r) { return r.Team == team; }); }

    // A game that is closed by now keeps the spells it was read with, as long as it is still the same hunt: the same place, and read
    // after that hunt began.
    static void Keep(DamageReport old, DamageReport now)
    {
        DamageMember from = null; foreach (var m in now.Members) if (m.Read && (from == null || m.Seconds > from.Seconds)) from = m;
        if (old == null || from == null || old.Place == "" || old.Place != now.Place || from.Since != "") return;
        DateTime began = now.At.AddSeconds(-from.Seconds);
        for (int i = 0; i < now.Members.Count; i++)
        {
            if (now.Members[i].Read) continue;
            DamageMember before = old.Members.Find(delegate(DamageMember m) { return m.Index == now.Members[i].Index && m.Read && m.At > began; });
            if (before != null) now.Members[i] = before;
        }
        now.Members.Sort(delegate(DamageMember a, DamageMember b) { return a.Index.CompareTo(b.Index); });
    }

    public void Put(DamageReport r)
    {
        Keep(Of(r.Team), r); all.RemoveAll(delegate(DamageReport x) { return x.Team == r.Team; }); all.Add(r); Version++;
        try
        {
            string tmp = path + ".tmp";
            using (var w = XmlWriter.Create(tmp, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) })) Xml.Serialize(w, all);
            SafeFile.Swap(tmp, path);
        }
        catch (Exception ex) { Diary.Note("the hunt stats could not be saved: " + ex.Message); }
    }

    public static DamageBook Load(string folder)
    {
        var book = new DamageBook(folder); if (!File.Exists(book.path)) return book;
        try
        {
            using (var s = File.OpenRead(book.path)) book.all = (List<DamageReport>)Xml.Deserialize(s);
            book.all.RemoveAll(delegate(DamageReport r) { return r == null || r.Members == null || r.Team < 0 || r.Team >= Limits.Teams; });
        }
        catch (Exception ex)
        {
            Diary.Note("the saved hunt stats could not be read: " + ex.Message); book.all = new List<DamageReport>();
            try { File.Copy(book.path, book.path + ".bad", true); } catch (Exception) { }
        }
        return book;
    }
}
