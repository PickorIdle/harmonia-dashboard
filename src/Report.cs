// The report of a hunt: what each one earned, its level, and the code of its routine.
// The words come from the window itself, in the way screen readers get them, so nothing has to be guessed from a picture.
// The code only shows after a click. The hunt stash is never opened, only closed when somebody left it open. Only the buttons in "Allowed" are ever pressed, each by its whole name. Never the
// switches "Keep" beside the loot, "Import a routine" or anything that plays.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static class GamePage
{
    const string Stash = "View hunt stash", CloseStash = "Close hunt loot", Routine = "Combat routine", Share = "Share", ShareThis = "Share this routine", CloseRoutine = "Close routine";
    internal const string Unfold = "Hunt statistics +", Fold = "Hunt statistics \u2212"; // see Damage.cs; "Reset" below it is never pressed
    static readonly string[] Allowed = { CloseStash, Routine, Share, ShareThis, CloseRoutine, Unfold, Fold };

    public class Word { public string Text; public ControlType Kind; public AutomationElement Element; }

    // Everything that has a name, in the order of the page. Pieces can vanish while they are read: those are left out.
    public static List<Word> Words(IntPtr window, bool full)
    {
        var all = new List<Word>(); var want = new CacheRequest();
        want.Add(AutomationElement.NameProperty); want.Add(AutomationElement.ControlTypeProperty);
        want.TreeScope = TreeScope.Element; want.AutomationElementMode = full ? AutomationElementMode.Full : AutomationElementMode.None;
        AutomationElementCollection found; AutomationElement root = AutomationElement.FromHandle(window);
        using (want.Activate()) found = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
        foreach (AutomationElement e in found)
        {
            try { string s = e.Cached.Name; if (!string.IsNullOrWhiteSpace(s)) all.Add(new Word { Text = Regex.Replace(s, @"\s+", " ").Trim(), Kind = e.Cached.ControlType, Element = e }); }
            catch (Exception) { }
        }
        return all;
    }

    internal static List<Word> Try(IntPtr window, bool full) { try { return Words(window, full); } catch (Exception) { return new List<Word>(); } }

    internal static bool Is(Word w, string name) { return w.Kind == ControlType.Button && (w.Text == name || w.Text == name + " \u203A"); }
    internal static bool There(List<Word> all, string name) { return all.Exists(delegate(Word w) { return Is(w, name); }); }

    // Waits until the page shows something. Null when it does not.
    internal static List<Word> Until(IntPtr window, int ms, Predicate<List<Word>> good)
    {
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        do { List<Word> all = Try(window, false); if (good(all)) return all; Thread.Sleep(200); } while (DateTime.Now < end);
        return null;
    }

    internal static bool Press(IntPtr window, string name)
    {
        if (Array.IndexOf(Allowed, name) < 0) return false;
        // The page changes all the time in a hunt, so a button can be missing in one look and be there in the next.
        List<Word> same = null;
        for (int i = 0; i < 6; i++) { if (i > 0) Thread.Sleep(250); same = Try(window, true).FindAll(delegate(Word w) { return Is(w, name); }); if (same.Count == 1) break; }
        if (same.Count != 1) return false;   // never one of several
        try
        {
            object p; AutomationElement e = same[0].Element;
            if (name == Fold && e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) ((ExpandCollapsePattern)p).Collapse();
            else if (e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) ((InvokePattern)p).Invoke();
            else if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) ((ExpandCollapsePattern)p).Expand();
            else if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) ((TogglePattern)p).Toggle();
            else return false;
            return true;
        }
        catch (Exception) { return false; }
    }

    // ---- What the words mean ----

    static readonly CultureInfo En = CultureInfo.InvariantCulture;

    // 436.7k, +53.7k, -1.2M, 1,234
    public static double? Number(string s)
    {
        Match m = Regex.Match(s, @"^([+\-\u2212]?)([\d,]+(?:\.\d+)?)\s*([kKmM]?)$"); if (!m.Success) return null;
        double v; if (!double.TryParse(m.Groups[2].Value.Replace(",", ""), NumberStyles.Float, En, out v)) return null;
        string unit = m.Groups[3].Value.ToLowerInvariant(); if (unit == "k") v *= 1e3; else if (unit == "m") v *= 1e6;
        return m.Groups[1].Value == "-" || m.Groups[1].Value == "\u2212" ? -v : v;
    }

    static int At(List<Word> all, Predicate<string> good) { return all.FindIndex(delegate(Word w) { return good(w.Text); }); }
    static double? After(List<Word> all, string label) { int i = At(all, delegate(string s) { return s == label; }); return i < 0 || i + 1 >= all.Count ? null : Number(all[i + 1].Text); }

    // The hunt as the page shows it beside the map. Returns the name of the place.
    public static string ReadHunt(List<Word> all, ReportMember m, out int? minutes)
    {
        minutes = null; string place = "";
        int i = At(all, delegate(string s) { return s.EndsWith(" elapsed"); });
        if (i > 0)
        {
            place = all[i - 1].Text; Match t = Regex.Match(all[i].Text, @"^(?:(\d+)h\s*)?(?:(\d+)m\s*)?(?:\d+s\s*)?elapsed$");
            if (t.Success) minutes = (t.Groups[1].Success ? int.Parse(t.Groups[1].Value) * 60 : 0) + (t.Groups[2].Success ? int.Parse(t.Groups[2].Value) : 0);
        }
        m.XpHour = After(all, "Experience / hour") ?? m.XpHour; m.ProfitHour = After(all, "Net profit / hour") ?? m.ProfitHour; m.Loot = After(all, "Total loot value") ?? m.Loot;
        foreach (Word w in all)
        {
            if (m.TotalXp == null && w.Text.StartsWith("XP earned: ")) m.TotalXp = Number(w.Text.Substring(11));
            Match l = Regex.Match(w.Text, @"^Character, level (\d+):"); if (l.Success) m.Level = int.Parse(l.Groups[1].Value);
        }
        return place;
    }

    // The card with the code: "Level 174 knight · made on Goroma Demons · with its hunting route (14 waypoints)", and the code below it.
    public static void ReadCode(List<Word> all, ReportMember m)
    {
        foreach (Word w in all)
        {
            if (Regex.IsMatch(w.Text, @"^HR-[A-Z0-9]{4,}$")) m.Code = w.Text;
            Match t = Regex.Match(w.Text, @"^Level \d+ ([a-z ]+) \u00B7 made on "); if (!t.Success) continue;
            string v = t.Groups[1].Value; m.Vocation = char.ToUpperInvariant(v[0]) + v.Substring(1);
            Match r = Regex.Match(w.Text, @"\((\d+ waypoints?)\)"); m.CodeNote = r.Success ? r.Groups[1].Value : "no route of its own";
        }
    }

    // ---- The round through one game ----

    // Runs beside the dashboard, never on its own thread: it waits for the page. What could not be read is told in Trouble.
    public static ReportMember Read(IntPtr window, int index, string name, out string place, out int? minutes)
    {
        var m = new ReportMember { Index = index, Name = name }; place = ""; minutes = null; var trouble = new List<string>();
        // Chrome only makes these words once somebody asks, so the first look finds nearly nothing.
        List<Word> all = Until(window, 7000, delegate(List<Word> a) { return There(a, Stash) || There(a, CloseStash) || There(a, CloseRoutine); });
        if (all == null) { m.Trouble = "No hunt was seen in this game."; return m; }
        // Left open by somebody: closed first, because it covers the rest.
        if (There(all, CloseStash)) { Press(window, CloseStash); Thread.Sleep(600); } else if (There(all, CloseRoutine)) { Press(window, CloseRoutine); Thread.Sleep(600); }
        all = Until(window, 4000, delegate(List<Word> a) { return There(a, Stash) && There(a, Routine) && !There(a, CloseStash) && !There(a, CloseRoutine); });
        if (all == null) { m.Trouble = "Another window was open in the game."; return m; }
        for (int i = 0; i < 6; i++)
        {
            int? now; string here = ReadHunt(all, m, out now); if (here != "") place = here; if (now != null) minutes = now;
            if (m.XpHour != null && m.ProfitHour != null && m.TotalXp != null && m.Level != null && place != "" && minutes != null) break;
            Thread.Sleep(300); all = Try(window, false);
        }
        try
        {
            string stuck = TakeCode(window, m);
            if (m.Code == "") trouble.Add("The routine code could not be read: " + stuck + ".");
        }
        finally { Shut(window, CloseRoutine); }
        m.Trouble = string.Join(" ", trouble.ToArray()); return m;
    }

    // To the code in three steps. A click can get lost while the PC is busy, so each round looks where the page is and does the step that is still to do.
    // Returns where it got stuck.
    static string TakeCode(IntPtr window, ReportMember m)
    {
        string stuck = "the game was too slow"; DateTime end = DateTime.Now.AddSeconds(25);
        while (DateTime.Now < end)
        {
            List<Word> all = Try(window, false);
            if (!There(all, CloseRoutine))
            {
                stuck = "the routine did not open"; if (!There(all, Routine)) { Thread.Sleep(250); continue; }
                Press(window, Routine); Until(window, 4000, delegate(List<Word> a) { return There(a, CloseRoutine) && There(a, Share); });
            }
            else if (!There(all, ShareThis))
            {
                stuck = "the page with the code did not open"; Press(window, Share); Until(window, 3000, delegate(List<Word> a) { return There(a, ShareThis); });
            }
            else
            {
                stuck = "the game gave no code"; if (!Press(window, ShareThis)) continue;
                Thread.Sleep(1200); // an older code can stand there for a moment
                all = Until(window, 6000, delegate(List<Word> a) { return a.Exists(delegate(Word w) { return Regex.IsMatch(w.Text, @"^HR-[A-Z0-9]{4,}$"); }); });
                if (all != null) { ReadCode(all, m); return ""; }
            }
        }
        return stuck;
    }

    static void Shut(IntPtr window, string cross)
    {
        for (int i = 0; i < 3 && There(Try(window, false), cross); i++) { Press(window, cross); Thread.Sleep(500); }
    }
}