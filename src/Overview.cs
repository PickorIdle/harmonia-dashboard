// Shows the numbers read from the games: a strip with totals, and a page with a table, graphs and past hunts.
// Nothing here reads or touches a game. It draws what it is given and what the hunt log remembers.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

// How numbers and times are written. Always English with a 24-hour clock, whatever language Windows uses.
static class Say
{
    public const string Nothing = "\u2013";
    static readonly CultureInfo En = CultureInfo.InvariantCulture;

    // "458", "138.5k", "1.2m". Signed numbers get a plus as well as a minus.
    public static string Short(double? v, bool signed)
    {
        if (v == null) return Nothing;
        double a = Math.Abs(v.Value);
        // The limits lie just below the round number, so 999,960 becomes "1.0m" and not "1000.0k".
        string s = a < 999.5 ? a.ToString("0", En) : a < 999950 ? (a / 1e3).ToString("0.0", En) + "k"
            : a < 999950000 ? (a / 1e6).ToString("0.0", En) + "m" : (a / 1e9).ToString("0.0", En) + "b";
        return s == "0" ? s : (v < 0 ? "-" : signed ? "+" : "") + s;
    }

    public static string Length(TimeSpan t)
    {
        if (t.TotalMinutes < 1) return "under 1 min";
        if (t.TotalHours < 1) return (int)t.TotalMinutes + " min";
        if (t.TotalHours < 48) return (int)t.TotalHours + " h " + t.Minutes + " min";
        return (int)t.TotalDays + " days " + t.Hours + " h";
    }

    // A moment close to now: "21:40", "Tue 02:15", "28 Dec 02:15". Within twelve hours the time alone is clear enough.
    public static string Clock(DateTime t, DateTime now)
    {
        string day = t.Date == now.Date || Math.Abs((t - now).TotalHours) < 12 ? "" : Math.Abs((t.Date - now.Date).TotalDays) < 6 ? t.ToString("ddd ", En) : t.ToString("d MMM ", En);
        return day + t.ToString("HH:mm", En);
    }

    public static string Day(DateTime t, DateTime now)
    {
        double ago = (now.Date - t.Date).TotalDays;
        return ago == 0 ? "Today" : ago == 1 ? "Yesterday" : t.ToString("ddd d MMM", En);
    }

    public static string Age(DateTime t, DateTime now)
    {
        TimeSpan a = now - t;
        if (a.TotalMinutes < 1) return "just now";
        if (a.TotalHours < 1) return (int)a.TotalMinutes + " min ago";
        if (a.TotalHours < 48) return (int)a.TotalHours + " h ago";
        return (int)a.TotalDays + " days ago";
    }

    public static string Time(DateTime t) { return t.ToString("HH:mm", En); }
    public static string Format(double v, string pattern) { return v.ToString(pattern, En); }
}

// Colours and drawing shared by the strip and the page.
static class Ink
{
    // For minus numbers. Clearly different from the four account colours, and always together with the minus sign.
    public static readonly Color Warn = ColorTranslator.FromHtml("#FF8A5C");
    public static readonly Color Line = ColorTranslator.FromHtml("#1D3850");   // hairlines, one step above the panels
    public static readonly Color Hover = ColorTranslator.FromHtml("#143049");
    public static readonly Color Grip = ColorTranslator.FromHtml("#2F506E");   // scroll bar

    const TextFormatFlags Plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
        | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform;

    // Sizes are in pixels through the dashboard's own scale, so text and boxes always grow together.
    public static Font Make(Func<int, int> scale, int px, bool strong)
    {
        return new Font(strong ? "Segoe UI Semibold" : "Segoe UI", scale(px), GraphicsUnit.Pixel);
    }

    public static int Wide(string s, Font f) { return TextRenderer.MeasureText(s, f, new Size(int.MaxValue, int.MaxValue), Plain).Width; }

    // side: -1 left, 0 centre, 1 right. Text that does not fit ends in "...".
    public static void Write(Graphics g, string s, Font f, Rectangle r, Color c, int side)
    {
        if (r.Width <= 0 || s.Length == 0) return;
        TextRenderer.DrawText(g, s, f, r, c, Plain | TextFormatFlags.EndEllipsis
            | (side < 0 ? TextFormatFlags.Left : side > 0 ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter));
    }

    public static Color ForNumber(string s) { return s[0] == '-' ? Warn : s == Say.Nothing ? Theme.Dim : Theme.Text; }

    public static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }
}

// What can be worked out about one character from its last reading.
static class HuntNow
{
    // When the hunting time is up, or null. A hunt seen after that moment means the moment was wrong or belongs to the
    // hunt before.
    static DateTime? TimeUp(CharacterView c)
    {
        if (c.EndsAt == null || c.Hunt == null || c.Hunt.At > c.EndsAt.Value.AddMinutes(1)) return null;
        return c.EndsAt;
    }

    // When the character's own hunting time ends, or null. A supply that runs out does not count: with another kind in the
    // bag the hunt simply goes on, and without one the character is soon seen in town.
    public static DateTime? End(CharacterView c) { return TimeUp(c); }

    // Being seen in town or running out of hunting time surely ends a hunt.
    public static bool Finished(CharacterView c, DateTime now) { DateTime? up = TimeUp(c); return c.InTown || up != null && up <= now; }

    // How long the hunt went on at a reading, in minutes: the game counts total XP from the start of a hunt.
    public static double Age(HuntSnapshot h) { return h.TotalXp == null || !(h.XpHour > 0) ? 0 : h.TotalXp.Value / h.XpHour.Value * 60; }

    // What the hunt had earned at a reading, with the supplies taken off. The game only shows it per hour.
    public static double? ProfitTotal(HuntSnapshot h) { return h == null || h.ProfitHour == null || Age(h) <= 0 ? null : h.ProfitHour * Age(h) / 60; }

    // Whether two hunts of one team are the same: they began at about the same time. XP/hour is rounded, so the start of a
    // long hunt is less exact. Moments and lengths are in minutes.
    public static bool SameStart(double a, double ageA, double b, double ageB) { return Math.Abs(a - b) <= Math.Max(10, Math.Max(ageA, ageB) * 0.05); }
}

// The hunt of one team. When one member leaves, the hunt is over for all of them, so it ends with the shortest hunting time.
// Worked out from what was loaded; the open games only add whether somebody is in town.
class Party
{
    // Since when each character is seen in town, for as long as it stays there.
    static readonly DateTime?[] townSince = new DateTime?[Limits.Games];

    public readonly int Team;
    public CharacterView Last { get; private set; }         // the member read last, or null when nothing was loaded
    public CharacterView Shortest { get; private set; }     // whose hunting time ends first
    public DateTime? End { get; private set; }              // when the hunt ends or ended
    public DateTime? TownAt { get; private set; }           // in town since then, as far as known
    public bool InTown { get { return TownAt != null; } }
    public bool Again { get; private set; }                 // was in town when loaded, but an open game shows a hunt by now
    public DateTime? Supplies { get; private set; }         // when the first supply runs out
    public bool SuppliesAbout { get; private set; }         // worked out by the dashboard, not shown by the game
    public DateTime? SuppliesAfter { get; private set; }    // or until when they last at least
    public DateTime? Rested { get; private set; }           // when everybody has all hunting time back, going straight to bed
    readonly List<CharacterView> members = new List<CharacterView>();   // in the same hunt as the one read last
    readonly CharacterView[] live;
    readonly PlannerSettings planner;
    int size;

    public Party(int team, CharacterView[] loaded, CharacterView[] live, PlannerSettings planner, DateTime now)
    {
        Team = team;
        loaded = Array.FindAll(loaded, delegate(CharacterView c) { return c.Index / Limits.TeamSize == team; });
        live = Array.FindAll(live, delegate(CharacterView c) { return c.Index / Limits.TeamSize == team; });
        size = loaded.Length; this.live = live; this.planner = planner;
        foreach (var c in loaded) if (c.Hunt != null && (Last == null || c.Hunt.At > Last.Hunt.At)) Last = c;
        foreach (var c in loaded) if (c.Hunt != null && Together(c.Hunt, Last.Hunt)) members.Add(c);
        FindTown(loaded, live, now);
        foreach (var c in members)
        {
            // A hunt that was still seen after this member's time should have ended goes by another time.
            DateTime? up = HuntNow.End(c);
            if (up != null && up.Value.AddMinutes(1) >= Last.Hunt.At && (End == null || up < End)) { End = up; Shortest = c; }
            DateTime? runsOut = c.SuppliesEndAt ?? c.SuppliesOwnEnd, least = runsOut == null && c.Hunt.SupplyLong ? c.Hunt.At.AddHours(6) : (DateTime?)null;
            if (runsOut != null && (Supplies == null || runsOut < Supplies)) { Supplies = runsOut; SuppliesAbout = c.SuppliesEndAt == null; }
            if (least != null && (SuppliesAfter == null || least < SuppliesAfter)) SuppliesAfter = least;
        }
        if (planner != null) FindRested(loaded, planner.Bed(team * Limits.TeamSize));
    }

    static bool Together(HuntSnapshot a, HuntSnapshot b)
    {
        double ageA = HuntNow.Age(a), ageB = HuntNow.Age(b);
        return HuntNow.SameStart((a.At - b.At).TotalMinutes - ageA, ageA, -ageB, ageB);
    }

    // Seen in town after the last reading of a hunt: it is over, whatever time was left.
    void FindTown(CharacterView[] loaded, CharacterView[] live, DateTime now)
    {
        DateTime read = Last == null ? DateTime.MinValue : Last.Hunt.At, seen = DateTime.MinValue; bool open = false;
        foreach (var c in live)
        {
            if (!c.Open || !c.InTown) { townSince[c.Index] = null; continue; }
            if (townSince[c.Index] == null) townSince[c.Index] = c.StoredAt ?? now;
            if ((c.StoredAt ?? now) >= read) { open = true; if (TownAt == null || townSince[c.Index] < TownAt) TownAt = townSince[c.Index]; }
        }
        foreach (var c in loaded)
        {
            DateTime at = c.StoredAt ?? (c.Hunt == null ? now : c.Hunt.At);
            if (!c.InTown || at < read) continue;
            if (at > seen) seen = at;
            if (TownAt == null || at < TownAt) TownAt = at;
        }
        if (!open && TownAt != null) foreach (var c in live) if (c.Open && !c.InTown && c.Hunt != null && c.Hunt.At > seen) Again = true;
        if (Again) TownAt = null;
        if (TownAt != null && TownAt < read) TownAt = read;
    }

    // When a member's own hunting time would run out, or null.
    public static DateTime? OwnEnd(CharacterView c)
    {
        return c.EndsAt ?? (c.Hunt == null || c.Hunt.MinutesLeft == null ? (DateTime?)null : c.Hunt.At.AddMinutes(c.Hunt.MinutesLeft.Value));
    }

    // From when a member rests and how much hunting time it has then: as seen in town, or else what is left of its own time when
    // the hunt ends for all. False when that is not known. seen: the town itself showed it.
    public bool RestFrom(CharacterView c, out DateTime from, out double left, out bool seen)
    {
        from = DateTime.MinValue; left = 0; seen = false;
        CharacterView home = Array.Find(live, delegate(CharacterView l) { return l.Index == c.Index && l.Open && l.InTown && l.StoredMinutes != null; });
        if (home == null && c.InTown && !Again && c.StoredMinutes != null) home = c;
        if (home != null && home.StoredAt != null) { from = home.StoredAt.Value; left = home.StoredMinutes.Value; seen = true; return true; }
        DateTime? over = TownAt ?? End, up = OwnEnd(c);
        if (over == null || up == null || !members.Contains(c)) return false;
        from = over.Value; left = Math.Max(0, (up.Value - from).TotalMinutes);
        return true;
    }

    // As above, but also with the time that was read in the Character window, when that is newer.
    bool HomeFrom(CharacterView c, out DateTime from, out double left)
    {
        bool seen, known = RestFrom(c, out from, out left, out seen);
        if (planner == null || !InTown || planner.Recorded[c.Index] < 0) return known;
        DateTime at = planner.RecordedAt[c.Index].ToLocalTime(); if (known && at <= from || c.Hunt != null && at <= c.Hunt.At || Last != null && at <= Last.Hunt.At) return known;
        from = at; left = planner.Recorded[c.Index]; return true;
    }

    // The hunting time a member has now, with the rest since then, in minutes; or null.
    public double? HasNow(CharacterView c, double bed, DateTime now)
    {
        DateTime from; double left; if (!Over(now) || !HomeFrom(c, out from, out left)) return null;
        return HuntPlan.AfterRest(left, Math.Max(0, (now - from).TotalMinutes), bed);
    }

    void FindRested(CharacterView[] loaded, double bed)
    {
        if (TownAt == null && End == null) return;
        foreach (var c in loaded)
        {
            if (!members.Contains(c) && !(c.InTown && !Again)) continue;
            DateTime from; double left;
            if (!HomeFrom(c, out from, out left)) continue;
            DateTime ready = from.AddMinutes(HuntPlan.MinutesToFull(left, bed));
            if (Rested == null || ready > Rested) Rested = ready;
        }
    }

    // Its last reading is from a hunt before the one the team is in now.
    public bool Has(CharacterView c) { return members.Contains(c); }
    public bool Old(CharacterView c) { return c.Hunt != null && !members.Contains(c); }
    public bool Over(DateTime now) { return InTown || End != null && End <= now; }
    public bool Over(CharacterView c, DateTime now) { return c.InTown && !Again || c.Hunt != null && (Old(c) || Over(now)); }
    public DateTime? EndOf(CharacterView c) { return Old(c) || c.Hunt == null ? null : End; }

    // A finished hunt earns nothing more, so it has no hourly rates; its totals still count.
    public double? XpHour(CharacterView c, DateTime now) { return c.Hunt == null || Over(c, now) ? null : c.Hunt.XpHour; }
    public double? ProfitHour(CharacterView c, DateTime now) { return c.Hunt == null || Over(c, now) ? null : c.Hunt.ProfitHour; }

    // The average of the members in this hunt, or null.
    public double? Each(Func<HuntSnapshot, double?> pick)
    {
        double sum = 0; int n = 0;
        foreach (var c in members) { double? v = pick(c.Hunt); if (v != null) { sum += v.Value; n++; } }
        return n == 0 ? (double?)null : sum / n;
    }

    public bool SuppliesShort { get { return Supplies != null && End != null && Supplies < End; } }

    // What to do next is known: the moment, and whether that is now.
    public DateTime? Next(DateTime now) { return Again || Last == null && !InTown ? null : InTown ? TownAt : SuppliesShort ? Supplies : End; }

    // ---- As text, for the blocks ----

    // "1 of 4 read" when others may run out earlier, or nothing.
    public string Partly { get { return members.Count < size && members.Count > 0 ? members.Count + " of " + size + " read" : ""; } }

    public Fact Until(DateTime now)
    {
        string part = Partly == "" ? "" : ", " + Partly;
        if (InTown) return new Fact { Label = "Hunt over", Value = "In town", Note = "since " + Say.Clock(TownAt.Value, now), Ink = Ink.Warn };
        if (Again) return new Fact { Label = "Hunting until", Value = "Hunting", Note = "load it again", Ink = Theme.Text };
        if (End == null) return new Fact { Label = "Hunting until" + part, Value = Say.Nothing, Ink = Theme.Dim };
        if (End <= now) return new Fact { Label = "Hunt over" + part, Value = "Finished", Note = "at " + Say.Clock(End.Value, now), Ink = Ink.Warn };
        return new Fact { Label = "Hunting until" + part, Value = Say.Clock(End.Value, now), Note = "in " + Say.Length(End.Value - now), Ink = Theme.Text };
    }

    public Fact UntilSupplies(DateTime now)
    {
        var f = new Fact { Label = "Supplies until", Value = Say.Nothing, Ink = Theme.Dim };
        if (Over(now) || Again) return f;
        f.Value = SupplyText(Supplies, SuppliesAfter, now, SuppliesAbout);
        if (f.Value != Say.Nothing) f.Ink = SuppliesShort ? Ink.Warn : Theme.Text;
        return f;
    }

    // about: worked out by the dashboard. When one member is only known to last until after an earlier moment, that is all there is to say.
    public static string SupplyText(DateTime? until, DateTime? after, DateTime now, bool about = false)
    {
        return until != null && !(after < until) ? (about ? "~" : until <= now ? "out " : "") + Say.Clock(until.Value, now) : after != null ? "after " + Say.Clock(after.Value, now) : Say.Nothing;
    }

    public Fact UntilRested(DateTime now)
    {
        return new Fact { Label = "Fully rested", Value = Rested == null || Again ? Say.Nothing : Rested <= now ? "Yes" : Say.Clock(Rested.Value, now), Ink = Rested == null || Again ? Theme.Dim : Theme.Text };
    }
}

// The hunts of all teams that are in a list of characters.
class Parties
{
    readonly Party[] all = new Party[Limits.Teams];

    public Parties(CharacterView[] loaded, CharacterView[] live, PlannerSettings planner, DateTime now)
    {
        foreach (var c in loaded) { int team = c.Index / Limits.TeamSize; if (all[team] == null) all[team] = new Party(team, loaded, live, planner, now); }
    }

    public Party Of(CharacterView c) { return all[c.Index / Limits.TeamSize]; }
    public List<Party> List { get { var some = new List<Party>(); foreach (var p in all) if (p != null) some.Add(p); return some; } }

    // The team that needs the player first: one that is home already, or else the one whose supplies or time end first.
    public Party First(DateTime now)
    {
        Party first = null;
        foreach (var p in List)
        {
            if (p.Next(now) == null) continue;
            if (first == null || p.Over(now) && !first.Over(now) || p.Over(now) == first.Over(now) && p.Next(now) < first.Next(now)) first = p;
        }
        return first;
    }
}

// One figure in a block: a small line above, the value and a small note beside it when there is room.
class Fact { public string Label = "", Value = "", Note = "", Brief = ""; public Color Ink; public override string ToString() { return Label + "|" + Value + "|" + Note + "|" + Ink.ToArgb(); } }

// A team as a block with some figures, for the top of the overview and for the strip under the games of all teams.
static class TeamBlock
{
    public static readonly Color[] Colors = { ColorTranslator.FromHtml("#338CED"), ColorTranslator.FromHtml("#E76624"), ColorTranslator.FromHtml("#00A888") };

    // Which part of a width belongs to one of several blocks.
    public static Rectangle Place(Rectangle r, int i, int of, int gap) { int a = r.X + i * (r.Width + gap) / of, b = r.X + (i + 1) * (r.Width + gap) / of - gap; return new Rectangle(a, r.Y, b - a, r.Height); }

    public static void Draw(Graphics g, Func<int, int> S, Rectangle r, int team, string name, string tag, Fact[] facts, Font small, Font strong, bool lastGives = false)
    {
        Ink.Fill(g, Colors[team % Colors.Length], new Rectangle(r.X, r.Y, S(5), r.Height));
        int pad = S(r.Width < S(420) ? 8 : 14), x = r.X + S(5) + pad, up = r.Y + (r.Height - S(37)) / 2;
        int head = Math.Min(r.Width / 4, Math.Max(Ink.Wide(name, strong), Ink.Wide("Needs you", small)));
        Ink.Write(g, name, strong, tag == "" ? new Rectangle(x, r.Y, head, r.Height) : new Rectangle(x, up, head, S(20)), Theme.Text, -1);
        Ink.Write(g, tag, small, new Rectangle(x, up + S(20), head, S(16)), Theme.Gold, -1);
        x += head + pad * 2;
        if (facts.Length == 0) { Ink.Write(g, "Not loaded yet.", small, new Rectangle(x, r.Y, r.Right - x, r.Height), Theme.Dim, -1); return; }
        // Left-over room is shared, so the figures spread over the whole block.
        var wide = new int[facts.Length]; int all = 0;
        for (int i = 0; i < facts.Length; i++)
        {
            Fact f = facts[i]; int note = f.Note == "" ? 0 : S(6) + Ink.Wide(f.Note, small);
            wide[i] = Math.Max(Ink.Wide(f.Label, small), Ink.Wide(f.Value, strong) + note) + pad; all += wide[i];
        }
        int room = r.Right - x;
        if (all > room && lastGives)
        {
            // The notes go first, and then the last figure takes what the others leave over.
            all = 0;
            for (int i = 0; i < facts.Length; i++) { wide[i] = Math.Max(Ink.Wide(facts[i].Label, small), Ink.Wide(facts[i].Value, strong)) + pad; all += wide[i]; }
            int end = facts.Length - 1, over = all - room;
            if (over > 0 && wide[end] - over >= S(44)) { wide[end] -= over; all = room; }
        }
        if (all > room)
        {
            // The values come first; labels may end in dots.
            all = 0;
            for (int i = 0; i < facts.Length; i++) { wide[i] = Ink.Wide(facts[i].Value, strong) + S(8); all += wide[i]; }
            if (all > room && lastGives) { all -= wide[facts.Length - 1]; Array.Resize(ref facts, facts.Length - 1); }
        }
        int spare = Math.Max(0, room - all) / facts.Length;
        for (int i = 0; i < facts.Length; i++)
        {
            Fact f = facts[i]; int cell = all > room ? room / facts.Length : wide[i] + spare, value = Ink.Wide(f.Value, strong) + S(6);
            Ink.Write(g, f.Label, small, new Rectangle(x, up, cell - S(4), S(16)), Theme.Dim, -1);
            Ink.Write(g, f.Brief != "" && value - S(6) > cell - S(4) ? f.Brief : f.Value, strong, new Rectangle(x, up + S(16), cell - S(4), S(20)), f.Ink, -1);
            if (value + Ink.Wide(f.Note, small) <= cell) Ink.Write(g, f.Note, small, new Rectangle(x + value, up + S(18), cell - value, S(18)), Theme.Dim, -1);
            x += cell;
        }
    }
}

// A sum that knows how many characters it covers.
class Sum
{
    double value; int count, of;
    public void Add(double? v) { of++; if (v != null) { value += v.Value; count++; } }
    public string Text(bool signed) { return count == 0 ? Say.Nothing : Say.Short(value, signed); }
    public string Note { get { return count == 0 || count == of ? "" : count + " of " + of; } }
}

class Sums
{
    public readonly Sum XpHour = new Sum(), ProfitHour = new Sum(), TotalXp = new Sum(), Loot = new Sum(), Profit = new Sum(), Gold = new Sum();
    public readonly Party First;             // the next team to finish, or null
    public readonly bool AllFinished;

    public Sums(CharacterView[] all, Parties parties, DateTime now)
    {
        bool going = false, finished = false;
        foreach (var c in all)
        {
            Party p = parties.Of(c); HuntSnapshot h = p.Old(c) ? null : c.Hunt;
            XpHour.Add(p.XpHour(c, now)); ProfitHour.Add(p.ProfitHour(c, now)); Profit.Add(HuntNow.ProfitTotal(h));
            TotalXp.Add(h == null ? null : h.TotalXp); Loot.Add(h == null ? null : h.Loot);
            Gold.Add(c.Gold);                // it is theirs whatever became of the hunt
            if (h == null) continue;
            if (p.Over(c, now)) { finished = true; continue; }
            going = true;
            if (p.End != null && (First == null || p.End < First.End)) First = p;
        }
        AllFinished = finished && !going;
    }
}

// The strip along the bottom of the window with the sums over all characters.
public class TotalsBar : Panel
{
    readonly Func<int, int> S;
    readonly Font small, big;
    // The gold only stands there when the sums are over all teams.
    static readonly string[] Long = { "XP/hour", "Profit/hour", "Total XP", "Total loot", "Profit total", "Total gold", "First to finish" };
    static readonly string[] Brief = { "XP/hour", "Profit/hour", "XP", "Loot", "Profit", "Gold", "First done" };
    string[] values, notes; int last;        // last: how many sums there are; the first to finish comes after them
    string firstName = "", firstWhen = "", drawn = "";
    List<Party> blocks;                      // instead of the sums, one block for each team
    readonly List<string> blockNames = new List<string>(); readonly List<Fact[]> blockFacts = new List<Fact[]>();
    double[] xpTrend = new double[0], profitTrend = new double[0];

    // The last hour of XP/hour and profit/hour, all characters together, drawn beside the figures.
    public void ShowTrends(double[] xp, double[] profit) { xpTrend = xp; profitTrend = profit; Invalidate(); }

    void Trend(Graphics g, double[] v, Rectangle r, Color c)
    {
        if (v.Length < 3 || r.Width < S(40)) return;
        double low = double.MaxValue, high = double.MinValue;
        foreach (double d in v) { low = Math.Min(low, d); high = Math.Max(high, d); }
        if (high - low < 1) high = low + 1;
        var at = new PointF[v.Length];
        for (int i = 0; i < at.Length; i++) at[i] = new PointF(r.X + (float)i * r.Width / (at.Length - 1), r.Bottom - (float)((v[i] - low) / (high - low)) * r.Height);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var p = new Pen(c, 1.5f)) g.DrawLines(p, at);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
    }

    public TotalsBar(Func<int, int> scale)
    {
        S = scale; BackColor = Theme.Bar; DoubleBuffered = true; ResizeRedraw = true; Height = S(46);
        small = Ink.Make(S, 11, false); big = Ink.Make(S, 15, true);
        Present(new CharacterView[0]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { small.Dispose(); big.Dispose(); }
        base.Dispose(disposing);
    }

    // The sums over these characters. live: how the open games are now, when v is what was loaded before.
    public void Present(CharacterView[] v, CharacterView[] live = null, string[] teamNames = null)
    {
        DateTime now = DateTime.Now; blocks = null;
        var sums = new Sums(v, new Parties(v, live ?? v, null, now), now);
        values = new[] { sums.XpHour.Text(false), sums.ProfitHour.Text(true), sums.TotalXp.Text(false), sums.Loot.Text(false), sums.Profit.Text(true) };
        notes = new[] { sums.XpHour.Note, sums.ProfitHour.Note, sums.TotalXp.Note, sums.Loot.Note, sums.Profit.Note };
        if (teamNames != null) { Array.Resize(ref values, 6); Array.Resize(ref notes, 6); values[5] = sums.Gold.Text(false); notes[5] = sums.Gold.Note; }
        last = values.Length;
        firstName = ""; firstWhen = sums.AllFinished ? "All finished" : Say.Nothing;
        if (sums.First != null)
        {
            DateTime end = sums.First.End.Value;
            firstName = teamNames != null && teamNames.Length > 1 ? teamNames[sums.First.Team] : sums.First.Shortest.Name;
            firstWhen = "in " + Say.Length(end - now) + ", at " + Say.Clock(end, now);
        }
        string text = string.Join("|", values) + "|" + string.Join("|", notes) + "|" + firstName + "|" + firstWhen;
        if (text == drawn) return;
        drawn = text; Invalidate();
    }

    // For the view with the games of all teams: a block for each team, as wide as its game. The numbers are the last loaded ones.
    public void PresentTeams(CharacterView[] loaded, CharacterView[] live, string[] teamNames)
    {
        DateTime now = DateTime.Now; string text = "teams";
        blocks = new Parties(loaded, live, null, now).List; blockNames.Clear(); blockFacts.Clear();
        foreach (Party p in blocks)
        {
            var facts = new List<Fact>();
            if (p.Last != null || p.InTown)
            {
                string xp = Say.Short(p.Each(delegate(HuntSnapshot h) { return h.XpHour; }), false), profit = Say.Short(p.Each(delegate(HuntSnapshot h) { return h.ProfitHour; }), true);
                facts.Add(new Fact { Label = "XP/hour each", Value = xp, Ink = Ink.ForNumber(xp) });
                facts.Add(new Fact { Label = "Profit/hour each", Value = profit, Ink = Ink.ForNumber(profit) });
                facts.Add(p.Until(now)); facts.Add(p.UntilSupplies(now));
                string age = p.Last == null ? Say.Nothing : Say.Age(p.Last.Hunt.At, now);
                facts.Add(new Fact { Label = "Loaded", Value = age, Brief = age.Replace(" ago", ""), Ink = p.Last != null && !p.Over(now) && (now - p.Last.Hunt.At).TotalMinutes > Reading.FreshMinutes ? Ink.Warn : Theme.Dim });
            }
            blockNames.Add(teamNames[p.Team]); blockFacts.Add(facts.ToArray());
            text += "|" + teamNames[p.Team]; foreach (Fact f in facts) text += "|" + f;
        }
        if (text == drawn) return;
        drawn = text; Invalidate();
    }

    int[] Measure(string[] labels, int name)
    {
        var wide = new int[last + 1];
        for (int i = 0; i < last; i++)
            wide[i] = Math.Max(Ink.Wide(labels[i], small) + (notes[i] == "" ? 0 : S(8) + Ink.Wide(notes[i], small)), Ink.Wide(values[i], big));
        wide[last] = Math.Max(Ink.Wide(labels[6], small), name + Ink.Wide(firstWhen, small));
        return wide;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Ink.Fill(g, Ink.Line, new Rectangle(0, 0, Width, 1));
        if (blocks != null)
        {
            for (int i = 0; i < blocks.Count; i++) TeamBlock.Draw(g, S, TeamBlock.Place(new Rectangle(S(2), S(4), Width - S(4), Height - S(7)), i, blocks.Count, S(4)), blocks[i].Team, blockNames[i], "", blockFacts[i], small, big, true);
            return;
        }
        // Short labels when the window is narrow. The name is the only text that may be shortened with dots.
        int name = firstName == "" ? 0 : Ink.Wide(firstName, big) + S(8), pad = S(12);
        string[] labels = Long; int[] wide = Measure(labels, name);
        if (Total(wide) + 2 * wide.Length * pad > Width) { labels = Brief; wide = Measure(labels, name); }
        int over = Total(wide) + 2 * wide.Length * pad - Width;
        if (over > 0) { name = Math.Max(Math.Min(name, S(40)), name - over); wide = Measure(labels, name); }
        int spare = Math.Max(0, Width - Total(wide) - 2 * wide.Length * pad), x = 0;
        for (int i = 0; i <= last; i++)
        {
            // Left-over room is shared, so the figures spread over the whole width.
            int cell = wide[i] + 2 * pad + spare / wide.Length;
            if (i > 0) Ink.Fill(g, Ink.Line, new Rectangle(x, S(9), 1, Height - S(18)));
            Rectangle top = new Rectangle(x + pad, S(5), cell - 2 * pad, S(15)), low = new Rectangle(x + pad, S(20), cell - 2 * pad, S(22));
            Ink.Write(g, labels[i < last ? i : 6], small, top, Theme.Dim, -1);
            if (i < last)
            {
                int after = Ink.Wide(labels[i], small) + S(8);
                Ink.Write(g, notes[i], small, new Rectangle(top.X + after, top.Y, top.Width - after, top.Height), Theme.Gold, -1);
                Ink.Write(g, values[i], big, low, Ink.ForNumber(values[i]), -1);
                int used = Ink.Wide(values[i], big) + S(14);
                var room = new Rectangle(low.X + used, low.Y + S(2), Math.Min(S(110), low.Width - used), S(15));
                if (i == 0) Trend(g, xpTrend, room, Theme.Gold); else if (i == 1) Trend(g, profitTrend, room, ColorTranslator.FromHtml("#6FCB98"));
            }
            else
            {
                Ink.Write(g, firstName, big, new Rectangle(low.X, low.Y, Math.Max(0, name - S(8)), low.Height), Theme.Text, -1);
                Ink.Write(g, firstWhen, small, new Rectangle(low.X + name, low.Y + S(1), low.Width - name, low.Height), Theme.Dim, -1);
            }
            x += cell;
        }
    }

    static int Total(int[] a) { int t = 0; foreach (int i in a) t += i; return t; }
}

// The page with everything about the hunts of all teams.
public class OverviewPage : Panel
{
    public event Action<int> GameClicked;

    // One point of a graph line: seconds since 1970, and the value.
    struct Dot { public double T, V, Stop; public bool Joined; } // Joined: the line goes on to the next dot; otherwise it stays level until Stop

    // One of the two graphs.
    class Graph
    {
        public string Title; public bool Signed; public Func<HuntSnapshot, double?> Pick;
        public Rectangle Plot;
        public double Low, High, Step;
        public List<Dot>[] Lines;
        public bool Empty { get { foreach (var l in Lines) if (l.Count > 0) return false; return true; } }
    }

    static readonly int[] Ranges = { 1, 6, 24, 168 };
    static readonly string[] RangeNames = { "1 h", "6 h", "24 h", "7 days" };
    static readonly string[] RangeWords = { "the last hour", "the last 6 hours", "the last 24 hours", "the last 7 days" };
    static readonly string[] Heads = { "Character", "XP/hour", "Profit/hour", "Profit total", "Loot", "Gold", "Time left", "Supplies until", "Level now \u2192 at the end", "Last reading" };
    static readonly double[] Shares = { 2.0, 0.95, 1.05, 1.05, 0.95, 0.95, 1.3, 1.15, 1.5, 1.05 };
    static readonly int Columns = Heads.Length, LastRead = Heads.Length - 1, LevelColumn = Heads.Length - 2, Supply = Heads.Length - 3, TimeLeft = Heads.Length - 4;
    readonly HuntLog log;
    readonly Func<int, int> S;
    readonly Font small, normal, number, strong, title;
    readonly Button[] buttons = new Button[4];
    readonly ToolTip tips = new ToolTip();
    CharacterView[] views = new CharacterView[0];   // everybody, one team after the other
    CharacterView[] live = new CharacterView[0];    // how the open games are now; only used for who is in town
    readonly PlannerSettings planner;
    Parties parties; List<Party> strip = new List<Party>(); // the hunts of the teams, worked out from the two lists above
    const int AllTeams = -100;
    const int Every = 1000;                  // the button "All teams" above the graphs
    // What each row of the table is: the place of a character in "views", or a team above its characters: -1, -2 and -3, or AllTeams
    // for the sums of everybody.
    int[] rows = { -1 };
    int teams;                               // how many of them are in the table

    // One colour for each team, the same in the graphs, the table and the list. Twelve colours could not be told apart; these
    // three can, also by colour-blind eyes. With a single team everybody keeps the colour chosen in the settings.
    static readonly Color[] TeamInk = TeamBlock.Colors;
    public static Color TeamColor(int team) { return TeamInk[team % TeamInk.Length]; }
    Color Tint(CharacterView c) { return teams > 1 ? TeamInk[c.Index / 4 % TeamInk.Length] : c.Color; }
    string TeamName(int team) { return team < TeamNames.Length ? TeamNames[team] : "Team " + (team + 1); }

    // What the teams are called.
    public string[] TeamNames = { "Team 1", "Team 2", "Team 3" };

    // Layout, worked out again whenever the size or the number of characters changes.
    Rectangle table, chart, plots, list;
    int headHigh, teamHigh, rowHigh, itemHigh, itemsTop; // teamHigh: the row of a team, with two lines when there is room

    string[][] cells = new string[0][];      // the table as text, name and mark first
    string[][] notes = new string[0][];      // for the row of a team, "3 of 4" beside a sum
    string[][] under = new string[0][];      // and the small second line
    bool[] old = new bool[0];                // the hunt is over, or the reading is older than normal
    bool[] stale = new bool[0];              // only the second: worth loading again
    bool[] low = new bool[0];                // supplies end before the hunt
    int hoverRow = -1;

    int range;
    readonly Graph[] graphs =
    {
        new Graph { Title = "XP/hour", Pick = delegate(HuntSnapshot h) { return h.XpHour; } },
        new Graph { Title = "Profit/hour", Signed = true, Pick = delegate(HuntSnapshot h) { return h.ProfitHour; } }
    };
    // Whose lines are in the graphs. With several teams each has one line, the average of its characters; a click on a team
    // shows its four characters instead.
    int opened = -1;
    bool Averages { get { return teams > 1 && opened < 0; } }
    string[] lineNames = new string[0]; Color[] lineInks = new Color[0];
    readonly List<KeyValuePair<Rectangle, int>> keys = new List<KeyValuePair<Rectangle, int>>(); // the teams in the legend, to click
    // The finished graphs, so moving the mouse only redraws the read-out. Kept in Windows' own drawing memory, because
    // text on an ordinary Bitmap is slow: the whole picture is copied twice for every word.
    readonly BufferedGraphicsContext memory = new BufferedGraphicsContext();
    BufferedGraphics picture;
    double from, span, now, until, hoverAt = -1;      // the graphs go from "from" to "until", which is past now while a hunt goes on
    int graphVersion = -1; long graphMinute = -1; string look = "";

    // A finished hunt of a team, or of one character: its runs, as far as they were read.
    class PastHunt
    {
        public readonly List<HuntRun> Runs = new List<HuntRun>();
        public DateTime Start, End;
        public void Add(HuntRun r) { if (Runs.Count == 0 || r.Start < Start) Start = r.Start; if (Runs.Count == 0 || r.End > End) End = r.End; Runs.Add(r); }

        // Began together with this one, went on at the same time, and its character is not in here yet.
        public bool Takes(HuntRun r)
        {
            if (Runs[0].Index / Limits.TeamSize != r.Index / Limits.TeamSize || r.Start > End || r.End < Start || Runs.Exists(delegate(HuntRun a) { return a.Index == r.Index; })) return false;
            return HuntNow.SameStart((r.Start - Start).TotalMinutes, (r.End - r.Start).TotalMinutes, 0, (End - Start).TotalMinutes);
        }

        // Added up, or per character. Null when nobody has a number.
        public double? Sum(Func<HuntRun, double?> pick, bool each)
        {
            double sum = 0; int n = 0;
            foreach (var r in Runs) { double? v = pick(r); if (v != null) { sum += v.Value; n++; } }
            return n == 0 ? (double?)null : each ? sum / n : sum;
        }
    }

    List<PastHunt> past = new List<PastHunt>();
    string pastDrawn = "";
    int finished, scroll, dragFrom = -1, dragScroll;

    public OverviewPage(HuntLog log, SupplyLog supplies, Func<int, int> scale, PlannerSettings planner)
    {
        this.log = log; this.supplies = supplies; S = scale; this.planner = planner;
        BackColor = Theme.Back; DoubleBuffered = true; ResizeRedraw = true;
        small = Ink.Make(S, 11, false); normal = Ink.Make(S, 12, false); number = Ink.Make(S, 14, false);
        strong = Ink.Make(S, 14, true); title = Ink.Make(S, 13, true);
        for (int i = 0; i < 4; i++)
        {
            int pick = i;
            buttons[i] = Theme.MakeButton(RangeNames[i], "Show " + RangeWords[i], tips, delegate { Hours = Ranges[pick]; });
            Controls.Add(buttons[i]);
        }
        // Start with the shortest time that holds what is known, so a new log does not start as a speck at the edge.
        // One hour is too short for hourly readings: that would be a single dot.
        range = Reading.Hourly ? 1 : 0;
        foreach (var r in log.Runs)
        {
            double age = (DateTime.Now - r.Start).TotalHours;
            if (age > 0 && age < 48) range = Math.Max(range, age <= 1 ? 0 : age <= 6 ? 1 : 2);
            else if (age >= 48) range = 2;
        }
        MarkButtons();
        Present(new CharacterView[0]);
    }

    // How much time the graphs show: 1, 6, 24 or 168 hours.
    public int Hours
    {
        get { return Ranges[range]; }
        set
        {
            int at = Array.IndexOf(Ranges, value);
            if (at < 0 || at == range) return;
            range = at; hoverAt = -1; MarkButtons(); DropPicture();
        }
    }

    void MarkButtons()
    {
        for (int i = 0; i < 4; i++)
        {
            buttons[i].BackColor = i == range ? Theme.Gold : Theme.Btn; buttons[i].ForeColor = i == range ? Color.Black : Theme.Text;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (picture != null) picture.Dispose();
            memory.Dispose();
            foreach (var f in new[] { small, normal, number, strong, title }) f.Dispose();
            foreach (var b in needPictures) b.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }

    // The picture takes a few megabytes, so it is only kept while the page is on screen.
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Present(views, live); else if (!IsDisposed) { hoverAt = -1; HoverNeed(-1); DropPicture(); }
    }

    void DropPicture()
    {
        if (picture != null) picture.Dispose();
        picture = null; Invalidate(chart);
    }

    // Shows new values. Cheap to call often: only parts whose text or lines changed are painted again.
    // v is what was loaded; now is how the open games are at this moment.
    public void Present(CharacterView[] v, CharacterView[] open = null)
    {
        views = v; live = open ?? v;
        if (!Visible) return;                // nobody is looking; OnVisibleChanged catches up
        DateTime now = DateTime.Now;
        parties = new Parties(v, live, planner, now); strip = parties.List;
        PickRows();
        if (opened >= 0 && (teams < 2 || !strip.Exists(delegate(Party p) { return p.Team == opened; }))) opened = -1;
        var seen = new StringBuilder(string.Join("|", TeamNames)).Append(opened);
        foreach (var c in v) seen.Append(c.Index).Append(c.Name).Append('|').Append(c.Color.ToArgb()).Append('|');
        if (seen.ToString() != look)
        {
            look = seen.ToString(); graphVersion = -1; hoverRow = -1; HoverNeed(-1);
            Arrange(); Invalidate();
        }
        if (FillTable(now)) Invalidate(table);
        // New readings move the lines, and every minute the time axis moves on.
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        bool newer = log.Version != graphVersion || minute != graphMinute;
        if (newer) { graphVersion = log.Version; graphMinute = minute; DropPicture(); }
        // The list changes with a new reading, or when the time of a hunt runs out.
        int over = 0;
        foreach (var c in v) over = over * 2 + (parties.Of(c).Over(c, now) ? 1 : 0);
        if (newer || over != finished) { finished = over; DropPicture(); FindPast(now); }
    }

    // The rows of the table: each team stands above its characters.
    void PickRows()
    {
        var order = new List<int>(); int count = 0;
        for (int i = 0; i < views.Length; i++)
        {
            if (i == 0 || views[i - 1].Index / 4 != views[i].Index / 4) { order.Add(-1 - views[i].Index / 4); count++; }
            order.Add(i);
        }
        if (views.Length == 0) order.Add(-1);
        if (count > 1) order.Add(AllTeams);
        rows = order.ToArray(); teams = count;
    }
    // Shows the four characters of a team in the graphs, or the averages of the teams again.
    void Open(int team)
    {
        if (teams < 2) return;
        opened = opened == team || team == Every ? -1 : team; hoverAt = -1;
        DropPicture(); Present(views, live);
    }

    protected override void OnResize(EventArgs e)
    {
        if (parties != null) { PickRows(); FillTable(DateTime.Now); }
        Arrange(); hoverAt = -1; DropPicture(); base.OnResize(e);
    }

    bool TwoLines;

    void Arrange()
    {
        if (buttons[3] == null) return;
        int g = S(4), pad = g / 2, W = Width - 2 * pad, H = Height - 2 * pad;
        bool low = Height < S(760);
        headHigh = S(low ? 26 : 32); rowHigh = S(rows.Length > 6 ? (low ? 20 : 27) : low ? 27 : 34); itemHigh = S(low ? 38 : 42);
        TwoLines = Height >= S(640); int heads = Math.Max(1, teams), lines = rows.Length - heads;
        // Three teams make sixteen rows. They get lower, so that half of the page is left for the graphs.
        if (teams > 2) rowHigh = Math.Max(S(18), Math.Min(S(low ? 20 : 24), (Height * 49 / 100 - headHigh - S(4) - (TwoLines ? heads * S(42) : 0)) / (TwoLines ? lines : rows.Length)));
        teamHigh = TwoLines ? S(42) : rowHigh;
        table = new Rectangle(pad, pad, W, headHigh + teamHigh * heads + rowHigh * lines + S(4));        int y = table.Bottom + g, right = Math.Max(S(360), Math.Min(S(560), W * 30 / 100));
        list = new Rectangle(pad + W - right, y, right, Math.Max(0, pad + H - y));
        chart = new Rectangle(pad, y, W - right - g, list.Height);
        int x = chart.X + S(8), bar = S(38);
        foreach (var b in buttons) { b.Location = new Point(x, chart.Y + (bar - b.Height) / 2); x += b.Width + S(4); }
        plots = new Rectangle(chart.X, chart.Y + bar, chart.Width, Math.Max(0, chart.Height - bar));
        itemsTop = list.Y + S(38) + S(34);
        scroll = Math.Max(0, Math.Min(scroll, past.Count - Shown));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < S(500) || Height < S(300)) return; // while the window is being minimized
        Graphics g = e.Graphics;
        if (e.ClipRectangle.IntersectsWith(table)) DrawTable(g);
        if (e.ClipRectangle.IntersectsWith(chart)) DrawChart(g);
        if (e.ClipRectangle.IntersectsWith(list)) DrawList(g);
        if (needRow >= 0) DrawNeed(g);
    }

    // ---- What an 8 hour hunt needs, while the mouse is on "Supplies until" ----

    readonly SupplyLog supplies;
    int needRow = -1, needVersion = -1;      // the row the mouse is on, or -1
    SupplyNeed need; readonly List<Bitmap> needPictures = new List<Bitmap>();
    Rectangle supplyColumn;                  // where that column is, from top to bottom

    void HoverNeed(int row)
    {
        if (row >= 0 && (row >= cells.Length || cells[row].Length == 3)) row = -1;
        if (row == needRow && (row < 0 || needVersion == supplies.Version)) return;
        foreach (var b in needPictures) b.Dispose();
        needPictures.Clear(); needRow = row; needVersion = supplies.Version;
        if (row >= 0) { need = supplies.Need(views[rows[row]].Index); foreach (var l in need.Lines) needPictures.Add(SupplyLog.Picture(l.Look)); }
        Invalidate();
    }

    void DrawNeed(Graphics g)
    {
        if (needRow >= rows.Length || rows[needRow] < 0) return;
        DateTime now = DateTime.Now; int pad = S(12), line = S(26), wide = S(400), fits = Math.Max(3, (Height - S(110)) / line), shown = Math.Min(need.Lines.Count, fits);
        string name = views[rows[needRow]].Name, first, second = "";
        if (need.Lines.Count > 0)
        {
            first = "Used in " + Say.Length(need.To - need.From) + " of hunting, " + Say.Clock(need.From, now) + " \u2013 " + Say.Time(need.To) + (need.Earlier ? ", an earlier hunt" : "");
            second = (need.Lines.Count > shown ? need.Lines.Count - shown + " more. " : "") + (need.Unused == 0 ? "" : need.Unused == 1 ? "1 other kind was not used." : need.Unused + " other kinds were not used.") + (need.Unsure == 0 ? "" : " " + need.Unsure + " could not be compared.");
        }
        else if (need.Unused + need.Unsure > 0) first = "Nothing was used between " + Say.Clock(need.From, now) + " and " + Say.Time(need.To) + ".";
        else first = need.First == null ? "No supplies saved yet. Load this character twice in one hunt." : "First load of this hunt: " + Say.Clock(need.First.Value, now) + ". Load again after 10 minutes or more.";
        wide = Math.Max(wide, Ink.Wide(first, small) + 2 * pad);
        int high = S(56) + (shown > 0 ? S(20) + shown * line : 0) + (second == "" ? 0 : S(20));

        // Below the row, or above it when there is no room; never outside the page.
        Rectangle row = Row(needRow);
        int x = Math.Max(S(4), Math.Min(supplyColumn.Right - wide, Width - wide - S(6))), y = row.Bottom + S(4);
        if (y + high > Height - S(4)) y = Math.Max(S(4), row.Y - high - S(4));
        var box = new Rectangle(x, y, wide, high);
        Ink.Fill(g, Ink.Grip, Rectangle.Inflate(box, 1, 1)); Ink.Fill(g, Theme.Back, box); Ink.Fill(g, Tint(views[rows[needRow]]), new Rectangle(box.X, box.Y, S(4), box.Height));
        Ink.Write(g, name + ": supplies for " + SupplyLog.Hours + " hours", title, new Rectangle(x + pad, y + S(8), wide - 2 * pad, S(20)), Theme.Text, -1);
        Ink.Write(g, first, small, new Rectangle(x + pad, y + S(28), wide - 2 * pad, S(18)), Theme.Dim, -1);
        if (shown == 0) return;

        string[] heads = { "Used per hour", "Needed for " + SupplyLog.Hours + " h", "Has now", "Missing" };
        int left = x + pad + S(30), each = (wide - pad - S(42)) / 4; y += S(50);
        for (int i = 0; i < 4; i++) Ink.Write(g, heads[i], small, new Rectangle(left + i * each, y, each, S(18)), Theme.Dim, 1);
        y += S(20);
        for (int k = 0; k < shown; k++, y += line)
        {
            SupplyNeed.Line l = need.Lines[k];
            Ink.Fill(g, Ink.Line, new Rectangle(x + S(4), y, wide - S(4), 1));
            g.DrawImage(needPictures[k], new Rectangle(x + pad, y + (line - S(20)) / 2 + 1, S(20), S(20)));
            string[] text = { Amount(l.PerHour) + (l.RanOut ? "+" : ""), Amount(l.Need) + (l.RanOut ? "+" : ""), l.Now == null ? Say.Nothing : Amount(l.Now.Value), l.Now == null ? Say.Nothing : l.Missing == 0 ? "enough" : Amount(l.Missing) + (l.RanOut ? "+" : "") };
            for (int i = 0; i < 4; i++)
                Ink.Write(g, text[i], i == 1 ? title : normal, new Rectangle(left + i * each, y, each, line), i == 3 && l.Missing > 0 ? Ink.Warn : i == 0 || i == 3 ? Theme.Dim : Theme.Text, 1);
        }
        if (second != "") Ink.Write(g, second, small, new Rectangle(x + pad, y, wide - 2 * pad, S(20)), Theme.Dim, -1);
    }

    // Whole numbers with commas: here every potion counts. Below ten, one decimal tells more.
    static string Amount(double v) { return v < 9.95 && Math.Abs(v - Math.Round(v)) > 0.04 ? Say.Format(v, "0.0") : Say.Format(Math.Round(v), "#,0"); }

    // ---- Teams ----

    // The team that needs the player first says so.
    string Mark(Party p, DateTime now) { return strip.Count < 2 && !p.Over(now) || p != parties.First(now) ? "" : p.Over(now) ? "Needs you" : "Next up"; }

    // The team whose row in the table or name in the legend is at a point, or -1.
    int TeamAt(Point at, out bool row)
    {
        row = false;
        for (int i = 0; i < rows.Length; i++) if (rows[i] < 0 && rows[i] != AllTeams && Row(i).Contains(at)) { row = true; return -1 - rows[i]; }
        foreach (var k in keys) if (k.Key.Contains(at)) return k.Value;
        return -1;
    }

    // The place where the hunt of a team goes on, when it is known.
    string PlaceOf(Party p)
    {
        foreach (var c in views)
        {
            if (!p.Has(c)) continue;
            HuntRun run = RunOf(c); string place = run != null && run.Place != null ? run.Place : c.Hunt.Place; // the log knows what the user said
            if (place != null) return place;
        }
        return null;
    }

    // When it began. All four go out together, so the earliest is the right one.
    DateTime? StartOf(Party p)
    {
        DateTime? first = null;
        foreach (var c in views)
        {
            if (!p.Has(c)) continue;
            DateTime? at = StartOf(c); if (at != null && (first == null || at < first)) first = at;
        }
        return first;
    }

    // The log knows when a hunt began from its first load; later on the rounded XP/hour would make it minutes wrong.
    DateTime? StartOf(CharacterView c)
    {
        double age = HuntNow.Age(c.Hunt); HuntRun run = RunOf(c);
        return run != null ? run.Start : age <= 0 ? (DateTime?)null : c.Hunt.At.AddMinutes(-age);
    }

    // The hunt of its last reading in the log, or null.
    HuntRun RunOf(CharacterView c)
    {
        double age = HuntNow.Age(c.Hunt); HuntRun run = log.Latest(c.Index);
        return run != null && age > 0 && HuntNow.SameStart(0, (run.End - run.Start).TotalMinutes, (c.Hunt.At.AddMinutes(-age) - run.Start).TotalMinutes, age) ? run : null;
    }
    // ---- Table ----

    // Writes the table as text first. Returns whether anything a person can see is different.
    bool FillTable(DateTime now)
    {
        var fresh = new string[rows.Length][]; var beside = new string[rows.Length][];
        var late = new bool[rows.Length]; var again = new bool[rows.Length]; var few = new bool[rows.Length]; var second = new string[rows.Length][];
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] < 0) { fresh[i] = TeamRow(rows[i], now, out beside[i], out second[i], out few[i]); continue; }
            CharacterView c = views[rows[i]];
            string state = c.Open ? "open" : "";
            if (c.Hunt == null && c.Gold != null)
            {
                fresh[i] = new[] { c.Name, state, Say.Nothing, Say.Nothing, Say.Nothing, Say.Nothing, Say.Short(c.Gold, false), c.InTown ? TimeHome(c, now) ?? "In town" : Say.Nothing, Say.Nothing, c.Level == null ? Say.Nothing : c.Level.ToString(), c.StoredAt == null ? Say.Nothing : Say.Age(c.StoredAt.Value, now) };
                continue;
            }
            if (c.Hunt == null)
            {
                fresh[i] = new[] { c.Name, state, c.InTown ? "In town." : c.Open ? "Not loaded yet. Press Load info to overview." : parties.Of(c).Last == null ? "" : "Not loaded yet. Press Update." };
                continue;
            }
            // The time left is the character's own; the hunt ends with the first one of the team that has none left.
            Party p = parties.Of(c);
            DateTime? own = HuntNow.End(c), end = p.EndOf(c);
            bool before = p.Old(c), done = p.Over(c, now), gone = c.InTown && !p.Again || p.InTown && Array.Exists(live, delegate(CharacterView l) { return l.Index == c.Index && l.Open && l.InTown; });
            again[i] = !done && (now - c.Hunt.At).TotalMinutes > Reading.FreshMinutes; late[i] = done || again[i];
            DateTime? runsOut = c.SuppliesEndAt ?? c.SuppliesOwnEnd, after = runsOut == null && c.Hunt.SupplyLong ? c.Hunt.At.AddHours(6) : (DateTime?)null;
            few[i] = !done && runsOut != null && end != null && runsOut < end;
            fresh[i] = new[]
            {
                c.Name, state,
                Say.Short(before ? c.Hunt.XpHour : p.XpHour(c, now), false), Say.Short(before ? c.Hunt.ProfitHour : p.ProfitHour(c, now), true), About(c, Say.Short(HuntNow.ProfitTotal(c.Hunt), true)), About(c, Say.Short(c.Hunt.Loot, false)), Say.Short(c.Gold, false),
                gone && TimeHome(c, now) != null ? TimeHome(c, now) : before ? "Earlier hunt" : gone ? "In town" : p.InTown ? "Hunt over" : done ? "Finished" : own == null ? Say.Nothing : Say.Length(own.Value - now),
                done ? Say.Nothing : Party.SupplyText(runsOut, after, now, c.SuppliesEndAt == null), LevelText(c, end, done), Say.Age(c.InTown && c.StoredAt > c.Hunt.At ? c.StoredAt.Value : c.Hunt.At, now)
            };
        }
        bool same = fresh.Length == cells.Length;
        for (int i = 0; same && i < fresh.Length; i++)
            same = string.Join("|", fresh[i]) == string.Join("|", cells[i]) && late[i] == old[i] && again[i] == stale[i] && few[i] == low[i] && string.Join("|", beside[i] ?? new string[0]) == string.Join("|", notes[i] ?? new string[0]) && string.Join("|", second[i] ?? new string[0]) == string.Join("|", under[i] ?? new string[0]);
        cells = fresh; notes = beside; under = second; old = late; stale = again; low = few;
        return !same;
    }

    // "~": what it earned between the last load and a reset of its statistics is worked out from its team.
    static string About(CharacterView c, string s) { return c.Hunt.About && s != Say.Nothing ? "~" + s.TrimStart('+') : s; }

    // A team, or everybody: the sums, and for a team what is the same for all four. The hunt ends for all when the first one has no
    // hunting time left, so the team has a time left of its own. below: the small second line.
    string[] TeamRow(int which, DateTime now, out string[] beside, out string[] below, out bool few)
    {
        var sums = new Sums(Array.FindAll(views, delegate(CharacterView c) { return which == AllTeams ? c.Open || c.Hunt != null || c.Gold != null : c.Index / 4 == -1 - which; }), parties, now);
        beside = new[] { "", sums.XpHour.Note, sums.ProfitHour.Note, sums.Profit.Note, sums.Loot.Note, sums.Gold.Note, "", "", "", "" }; below = null; few = false;
        string name = which == AllTeams ? (teams > 2 ? "All teams" : "Both teams") : TeamName(-1 - which), left = "", supplies = "", rested = "";
        Party p = which == AllTeams ? null : strip.Find(delegate(Party a) { return a.Team == -1 - which; });
        if (which != AllTeams && (p == null || p.Last == null && !p.InTown)) return new[] { name, "", "Not loaded yet. Press Update." };
        if (p != null)
        {
            DateTime? start = StartOf(p); string place = PlaceOf(p), since = start == null ? "" : Say.Clock(start.Value, now), ends;
            Fact rest = p.UntilRested(now); few = p.SuppliesShort && !p.Over(now); supplies = p.UntilSupplies(now).Value;
            if (p.InTown) { left = "In town"; ends = "since " + Say.Clock(p.TownAt.Value, now); }
            else if (p.Again) { left = "Hunting"; ends = "load it again"; }
            else if (p.End == null) { left = Say.Nothing; ends = ""; }
            else { bool up = p.End <= now; left = up ? "Finished" : Say.Length(p.End.Value - now); ends = (up ? "at " : "ends ") + Say.Clock(p.End.Value, now) + (p.Partly == "" ? "" : ", " + p.Partly); }
            if (rest.Value != Say.Nothing) rested = rest.Value == "Yes" ? "Now" : rest.Value;
            below = new[] { place ?? "", since == "" ? "" : (place == null ? "Started " : "started ") + since, ends, rested == "" ? "" : "fully rested", Mark(p, now),
                since == "" || p.End == null || p.Over(now) ? since : since + " \u2013 " + Say.Clock(p.End.Value, now), supplies == Say.Nothing ? "" : "first runs out" };
        }
        return new[] { name, "", sums.XpHour.Text(false), sums.ProfitHour.Text(true), sums.Profit.Text(true), sums.Loot.Text(false), sums.Gold.Text(false), left, supplies, rested, "" };
    }
    // At home: the hunting time it has now, as in the planner. Null when that is not known.
    string TimeHome(CharacterView c, DateTime now)
    {
        double? has = parties.Of(c).HasNow(c, planner.Bed(c.Index), now);
        return has == null ? null : Say.Length(TimeSpan.FromMinutes(has.Value));
    }

    // "100 → 114": the level now, and an estimate for the end of the hunt. Afterwards only the level it has.
    string LevelText(CharacterView c, DateTime? end, bool done)
    {
        if (c.Level == null) return Say.Nothing;
        int? then = done || c.HuntLost ? null : Levels.AtEnd(c, Levels.Rate(log, c), end);
        return then == null ? c.Level.ToString() : c.Level + " \u2192 " + then;
    }

    Rectangle Row(int i)
    {
        int y = table.Y + headHigh;
        for (int k = 0; k < i; k++) y += IsTeam(k) ? teamHigh : rowHigh;
        return new Rectangle(table.X, y, table.Width, IsTeam(i) ? teamHigh : rowHigh);
    }
    bool IsTeam(int row) { return rows[row] < 0 && rows[row] != AllTeams; }

    void DrawTable(Graphics g)
    {
        Ink.Fill(g, Theme.Bar, table);
        // Column edges. The first column starts after the colour mark; numbers line up on the right.
        var edge = new int[Columns + 1];
        double all = 0, x = table.X + S(14); foreach (double s in Shares) all += s;
        for (int i = 0; i < Columns; i++) { edge[i] = (int)x; x += Shares[i] / all * (table.Width - S(14)); }
        edge[Columns] = table.Right;
        int gap = S(table.Width < S(1000) ? 8 : 14);
        supplyColumn = new Rectangle(edge[Supply], table.Y, edge[Supply + 1] - edge[Supply], table.Height);

        var head = new Rectangle(0, table.Y, 0, headHigh);
        for (int i = 0; i < Columns; i++)
        {
            head.X = edge[i]; head.Width = edge[i + 1] - edge[i] - gap;
            string text = Ink.Wide(Heads[i], small) <= head.Width ? Heads[i] : i == LevelColumn ? "Level at end" : Heads[i];
            Ink.Write(g, text, small, head, Theme.Dim, i == 0 ? -1 : 1);
        }
        for (int r = 0; r < cells.Length; r++)
        {
            Rectangle row = Row(r); string[] c = cells[r]; bool total = rows[r] < 0, team = IsTeam(r), two = team && TwoLines && c.Length > 3;
            string[] more = under[r]; Rectangle line = two ? new Rectangle(row.X, row.Y + S(3), row.Width, S(21)) : row, second = new Rectangle(row.X, row.Y + S(23), row.Width, S(15));
            if (total) Ink.Fill(g, !team || teams > 1 && opened == -1 - rows[r] ? Theme.Btn : Ink.Hover, row);
            if (r == hoverRow) Ink.Fill(g, Ink.Hover, row);
            Ink.Fill(g, Ink.Line, new Rectangle(row.X, row.Y, row.Width, 1));
            if (team && teams > 1) Ink.Fill(g, TeamInk[(-1 - rows[r]) % TeamInk.Length], new Rectangle(row.X, row.Y + 1, S(5), row.Height - 1));
            if (!total) Ink.Fill(g, Tint(views[rows[r]]), new Rectangle(row.X, row.Y + 1, S(5), row.Height - 1));

            // The name, and small beside it: a dot when the game is open, or what a team has to say.
            int from = edge[0], room = edge[1] - from, wide = Math.Min(Ink.Wide(c[0], strong), room - S(12));
            Ink.Write(g, c[0], strong, new Rectangle(from, line.Y, wide, line.Height), old[r] ? Theme.Dim : Theme.Text, -1);
            if (c[1] != "")
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(Theme.Dim)) g.FillEllipse(b, from + wide + S(7), row.Y + (row.Height - S(6)) / 2 + 1, S(6), S(6));
                g.SmoothingMode = SmoothingMode.None;
            }
            if (more != null)
            {
                int x1 = from + wide + S(10); string mark = more[4], span = two ? "" : more[5];
                if (mark != "" && (two || Ink.Wide(mark, small) + Ink.Wide(span, small) + S(8) <= edge[1] - x1)) { Ink.Write(g, mark, small, new Rectangle(x1, line.Y + S(1), edge[1] - x1, line.Height), Theme.Gold, -1); x1 += Ink.Wide(mark, small) + S(8); }
                Ink.Write(g, span, small, new Rectangle(x1, line.Y + S(1), edge[1] - x1, line.Height), Theme.Dim, -1);
                if (two)
                {
                    int place = Ink.Wide(more[0], small), start = Ink.Wide(more[1], small);
                    if (place > 0) { place = Math.Min(place, Math.Max(S(40), room - start - S(10))); Ink.Write(g, more[0], small, new Rectangle(from, second.Y, place, second.Height), Theme.Text, -1); place += S(8); }
                    Ink.Write(g, more[1], small, new Rectangle(from + place, second.Y, edge[1] - from - place, second.Height), Theme.Dim, -1);
                    Ink.Write(g, more[2], small, new Rectangle(edge[TimeLeft] - S(40), second.Y, edge[TimeLeft + 1] - edge[TimeLeft] - gap + S(40), second.Height), Theme.Dim, 1);
                    Ink.Write(g, more[6], small, new Rectangle(edge[Supply], second.Y, edge[Supply + 1] - edge[Supply] - gap, second.Height), Theme.Dim, 1);
                    Ink.Write(g, more[3], small, new Rectangle(edge[LevelColumn], second.Y, edge[LevelColumn + 1] - edge[LevelColumn] - gap, second.Height), Theme.Dim, 1);
                }
            }
            if (c.Length == 3)
            {
                Ink.Write(g, c[2], normal, new Rectangle(edge[1] + gap, row.Y, table.Right - edge[1] - 2 * gap, row.Height), Theme.Dim, -1);
                continue;
            }            for (int i = 1; i < Columns; i++)
            {
                string s = c[i + 1];
                if (s == "" || team && !two && i == LevelColumn) continue;  // the level column has the rest of a team only with its label below
                var box = new Rectangle(edge[i], line.Y, edge[i + 1] - edge[i] - gap, line.Height);
                Color ink = team && i == TimeLeft && (s == "In town" || s == "Finished") ? Ink.Warn : i == LastRead ? (stale[r] ? Ink.Warn : Theme.Dim) : old[r] ? Theme.Dim : i == Supply && low[r] ? Ink.Warn : Ink.ForNumber(s);
                Ink.Write(g, s, i == LastRead ? normal : total ? strong : number, box, ink, 1);
                string note = total ? notes[r][i] : "";
                if (note == "") continue;
                var beside = new Rectangle(box.X, box.Y + S(1), box.Width - Ink.Wide(s, total ? strong : number) - S(7), box.Height);
                if (Ink.Wide(note, small) > beside.Width) note = note.Replace(" of ", "/");   // only in a very narrow window
                if (Ink.Wide(note, small) > beside.Width) continue;
                Ink.Write(g, note, small, beside, Theme.Gold, 1);
            }
        }
    }

    // ---- Graphs ----

    // One hunt of one character as far as it was read: a line in the graphs. Moments are in seconds since 1970.
    class Stretch { public int Who; public readonly List<HuntSnapshot> Read = new List<HuntSnapshot>(); public double First, Last, Start, Age, Stop; }

    // The hunts of one team, each until its hunting time ran out, the next one began or the team was seen in town. When one
    // member leaves, the hunt is over for all, so hunts that belong together end with the first of them.
    List<Stretch> Hunts(Party p)
    {
        var all = new List<Stretch>();
        foreach (var c in views)
        {
            if (c.Index / 4 != p.Team) continue;
            IList<HuntSnapshot> read = log.Recent(c.Index, TimeSpan.FromSeconds(span + 172800)); Stretch s = null;
            for (int k = 0; k < read.Count; k++)
            {
                double at = HuntLog.Seconds(read[k].At), stop;
                if (s == null)
                {
                    double age = HuntNow.Age(read[k]) * 60;
                    all.Add(s = new Stretch { Who = c.Index, First = at, Age = age, Start = at - age });
                }
                s.Read.Add(read[k]); s.Last = at;
                if (SameHunt(read[k], k + 1 < read.Count ? read[k + 1] : null, out stop)) continue;
                s.Stop = Math.Max(at, stop);
                if (k + 1 == read.Count && p.InTown) s.Stop = Math.Max(at, Math.Min(stop, HuntLog.Seconds(p.TownAt.Value)));
                s = null;
            }
        }
        var ends = new double[all.Count];
        for (int i = 0; i < ends.Length; i++)
        {
            Stretch a = all[i]; ends[i] = a.Stop;
            foreach (Stretch b in all)
            {
                if (b.Who == a.Who) continue;
                bool same = HuntNow.SameStart(a.Start / 60, a.Age / 60, b.Start / 60, b.Age / 60);
                if (same) ends[i] = Math.Min(ends[i], Math.Max(b.Stop, a.Last)); else if (b.Start > a.Start && b.Last > a.Last) ends[i] = Math.Min(ends[i], Math.Max(b.Start, a.Last));
            }
        }
        for (int i = 0; i < ends.Length; i++) all[i].Stop = ends[i];
        return all;
    }

    // The two graphs lie above each other with the same time axis, so one look compares XP and profit at the same moment.
    void BuildGraphs()
    {
        span = Ranges[range] * 3600.0;
        now = until = HuntLog.Seconds(DateTime.Now); from = now - span;
        var shown = new List<CharacterView>();
        foreach (var c in views) if (teams < 2 || c.Index / 4 == opened) shown.Add(c);
        var called = new List<string>(); var inks = new List<Color>();
        if (Averages) foreach (Party p in strip) { called.Add(TeamName(p.Team)); inks.Add(TeamInk[p.Team % TeamInk.Length]); }
        else foreach (var c in shown) { called.Add(c.Name); inks.Add(c.Color); }
        lineNames = called.ToArray(); lineInks = inks.ToArray();
        int names = 0;
        foreach (string s in lineNames) names = Math.Max(names, Ink.Wide(s, small));
        names = Math.Min(names, S(plots.Width < S(900) ? 90 : 130)) + S(30);
        for (int i = 0; i < 2; i++)
        {
            int top = plots.Y + i * plots.Height / 2, high = plots.Height / 2;
            graphs[i].Plot = Rectangle.FromLTRB(plots.X + S(56), top + S(30), plots.Right - names, top + high - S(24));
            graphs[i].Lines = new List<Dot>[lineNames.Length];
        }
        // More readings than the graph has pixels would only make a thick smear, so neighbours are averaged.
        double slot = span / Math.Max(1, graphs[0].Plot.Width) * 1.5;
        for (int i = 0; i < 2; i++)
        {
            int at = 0;
            foreach (Party p in strip)
            {
                if (!Averages && teams > 1 && p.Team != opened) continue;
                List<Stretch> hunts = Hunts(p);
                var four = new List<List<Dot>>();
                foreach (var c in views) if (c.Index / 4 == p.Team) four.Add(Line(hunts, c.Index, graphs[i].Pick, slot));
                if (Averages) graphs[i].Lines[at++] = Average(four); else foreach (var one in four) graphs[i].Lines[at++] = one;
            }
        }
        foreach (var a in graphs)
        {
            foreach (var l in a.Lines) foreach (var d in l) if (!d.Joined) until = Math.Max(until, Math.Min(d.Stop, now + span));   // make room for what is still to come
            FitHeight(a);
        }
    }

    // Numbers only come when the user loads them. Within a hunt the line goes from one reading straight to the next. After the
    // last one it stays level until the hunt ends. Nothing is drawn until the next hunt.
    List<Dot> Line(List<Stretch> hunts, int who, Func<HuntSnapshot, double?> pick, double slot)
    {
        var line = new List<Dot>();
        foreach (Stretch s in hunts)
        {
            if (s.Who != who) continue;
            var seen = s.Read.FindAll(delegate(HuntSnapshot h) { return pick(h) != null; });
            double t = 0, v = 0, start = 0; int n = 0;
            for (int k = 0; k < seen.Count; k++)
            {
                double at = HuntLog.Seconds(seen[k].At); bool joined = k + 1 < seen.Count;
                // Of what lies before the left edge, only what reaches into the graph.
                if (at < from && (joined ? HuntLog.Seconds(seen[k + 1].At) : s.Stop) < from) continue;
                if (n > 0 && at - start >= slot) { line.Add(new Dot { T = t / n, V = v / n, Joined = true }); n = 0; }
                if (n == 0) { start = at; t = v = 0; }
                t += at; v += pick(seen[k]).Value; n++;
                if (joined) continue;
                line.Add(new Dot { T = t / n, V = v / n, Stop = Math.Max(s.Stop, t / n) }); n = 0;
            }
        }
        return line;
    }

    // The average of the characters that have a line at that moment. They are read within seconds, which makes one dot.
    static List<Dot> Average(List<List<Dot>> four)
    {
        var at = new List<double>(); var line = new List<Dot>();
        foreach (var l in four) foreach (Dot d in l) at.Add(d.T);
        at.Sort();
        for (int i = at.Count - 2; i >= 0; i--) if (at[i + 1] - at[i] < 60) at.RemoveAt(i);   // the last one, when all have been read
        for (int k = 0; k < at.Count; k++)
        {
            double sum = 0, stop = at[k]; int n = 0; bool joined = false;
            foreach (var l in four)
            {
                double end; double? v = ValueAt(l, at[k], 0, out end);
                if (v == null) continue;
                sum += v.Value; n++; stop = Math.Max(stop, end); joined |= k + 1 < at.Count && end >= at[k + 1];
            }
            if (n > 0) line.Add(new Dot { T = at[k], V = sum / n, Joined = joined, Stop = stop });
        }
        return line;
    }

    // Whether the next reading still belongs to the same hunt. If not, stop is the moment that hunt was over: when its hunting
    // time ran out, or when the next hunt began if that was earlier.
    static bool SameHunt(HuntSnapshot a, HuntSnapshot b, out double stop)
    {
        double at = HuntLog.Seconds(a.At); stop = a.MinutesLeft == null ? at : at + a.MinutesLeft.Value * 60 + 30;
        if (b == null) return false;
        double then = HuntLog.Seconds(b.At), gap = then - at;
        // The game counts total XP from the start of a hunt, so together with XP/hour it tells how long the hunt goes on.
        double? age = b.TotalXp == null || b.XpHour == null || b.XpHour <= 0 ? (double?)null : b.TotalXp / b.XpHour * 3600;
        bool fresh = age != null && gap > age * 1.15 + 60 || a.TotalXp != null && b.TotalXp < a.TotalXp * 0.98;
        if (!fresh && (a.MinutesLeft == null ? gap <= 35 * 60 : then <= stop + 120)) return true;
        stop = Math.Min(stop, fresh && age != null ? Math.Max(at, then - age.Value) : then);
        return false;
    }

    // Picks a value axis with round steps around the lines.
    void FitHeight(Graph a)
    {
        if (a.Empty) return;
        double low = double.MaxValue, high = double.MinValue;
        foreach (var l in a.Lines) foreach (var d in l) { low = Math.Min(low, d.V); high = Math.Max(high, d.V); }
        // Profit always shows zero, the line between winning and losing. XP starts at zero unless all lines are far above it.
        if (a.Signed) { low = Math.Min(low, 0); high = Math.Max(high, 0); } else if (low < high * 0.5) low = 0;
        if (high - low < Math.Abs(high) * 0.05 || high == low) { double room = Math.Max(1, Math.Abs(high) * 0.1); high += room; low = low == 0 ? 0 : low - room; }
        double raw = (high - low) / Math.Max(2, a.Plot.Height / S(42)), ten = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        a.Step = ten * (raw / ten <= 1 ? 1 : raw / ten <= 2 ? 2 : raw / ten <= 2.5 ? 2.5 : raw / ten <= 5 ? 5 : 10);
        a.Low = Math.Floor(low / a.Step + 1e-9) * a.Step; a.High = Math.Ceiling(high / a.Step - 1e-9) * a.Step;
    }

    float X(Graph a, double t) { return (float)(a.Plot.X + (t - from) / (until - from) * a.Plot.Width); }
    static float Y(Graph a, double v) { return (float)(a.Plot.Bottom - (v - a.Low) / (a.High - a.Low) * a.Plot.Height); }

    // One unit for the whole axis: "0", "0.5m", "1.0m", "1.5m".
    static string AxisText(Graph a, double v)
    {
        if (Math.Abs(v) < a.Step / 1000) return "0";
        double top = Math.Max(Math.Abs(a.Low), Math.Abs(a.High));
        double unit = top >= 1e9 ? 1e9 : top >= 1e6 ? 1e6 : top >= 1e3 ? 1e3 : 1;
        string letter = unit == 1e9 ? "b" : unit == 1e6 ? "m" : unit == 1e3 ? "k" : "";
        double part = a.Step / unit;
        string pattern = Math.Abs(part - Math.Round(part)) < 1e-6 ? "0" : Math.Abs(part * 10 - Math.Round(part * 10)) < 1e-6 ? "0.0" : "0.00";
        return (v < 0 ? "-" : a.Signed ? "+" : "") + Say.Format(Math.Abs(v) / unit, pattern) + letter;
    }

    void DrawChart(Graphics g)
    {
        Ink.Fill(g, Theme.Bar, new Rectangle(chart.X, chart.Y, chart.Width, plots.Y - chart.Y));
        DrawLegend(g);
        if (plots.Width < S(200) || plots.Height < S(120)) return;
        if (picture == null)
        {
            BuildGraphs();
            memory.MaximumBuffer = new Size(plots.Width + 1, plots.Height + 1);
            picture = memory.Allocate(g, plots);     // uses the same coordinates as the page
            Ink.Fill(picture.Graphics, Theme.Bar, plots);
            foreach (var a in graphs) DrawGraph(picture.Graphics, a);
        }
        picture.Render(g);
        if (hoverAt >= 0) DrawReadout(g);
    }

    void DrawLegend(Graphics g)
    {
        int x = buttons[3].Right + S(20), middle = (chart.Y + plots.Y) / 2;
        keys.Clear();
        if (teams > 1)
        {
            // Everybody, and the teams, to click; behind them the characters when one is open.
            string all = teams > 2 ? "All teams" : "Both teams"; int first = Ink.Wide(all, normal);
            var every = new Rectangle(x - S(5), middle - S(12), first + S(20), S(24)); keys.Add(new KeyValuePair<Rectangle, int>(every, Every));
            if (opened < 0) Ink.Fill(g, Theme.Btn, every);
            Ink.Write(g, all, normal, every, Theme.Text, 0); x = every.Right + S(9);
            foreach (Party p in strip)
            {
                string name = TeamName(p.Team); int wide = Math.Min(Ink.Wide(name, normal), Math.Max(0, chart.Right - x - S(24)));
                var box = new Rectangle(x - S(5), middle - S(12), S(16) + wide + S(12), S(24));
                keys.Add(new KeyValuePair<Rectangle, int>(box, p.Team));
                if (p.Team == opened) Ink.Fill(g, Theme.Btn, box);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                DrawDot(g, new PointF(x + S(5), middle), TeamInk[p.Team % TeamInk.Length], S(5), 0);
                g.SmoothingMode = SmoothingMode.None;
                Ink.Write(g, name, normal, new Rectangle(x + S(16), chart.Y, wide, plots.Y - chart.Y), Theme.Text, -1);
                x = box.Right + S(9);
            }
            x += S(12);
            if (opened < 0)
            {
                string how = "Click a team to see its characters";
                if (chart.Right - S(12) - x > Ink.Wide(how, small)) Ink.Write(g, how, small, new Rectangle(x, chart.Y, chart.Right - S(12) - x, plots.Y - chart.Y), Theme.Dim, 1);
                return;
            }
        }
        // When space is short, the gaps shrink first and then only the longest names, so short names stay whole.
        var shown = Array.FindAll(views, delegate(CharacterView c) { return teams < 2 || c.Index / 4 == opened; });
        int room = chart.Right - S(12) - x, key = S(24), gap = S(18), most = int.MaxValue;
        if (shown.Length == 0 || room < shown.Length * S(50)) return;          // the names are at the lines as well
        for (int need = int.MaxValue; need > room && most > 0; )
        {
            need = -gap;
            foreach (var c in shown) need += key + Math.Min(most, Ink.Wide(c.Name, normal)) + gap;
            if (need <= room) break;
            if (gap > S(9)) gap = S(9); else most = most == int.MaxValue ? room : most - S(4);
        }
        foreach (var c in shown)
        {
            int wide = Math.Min(most, Ink.Wide(c.Name, normal));
            Ink.Fill(g, c.Color, new Rectangle(x, middle - S(1), S(18), S(3)));
            Ink.Write(g, c.Name, normal, new Rectangle(x + key, chart.Y, wide, plots.Y - chart.Y), Theme.Text, -1);
            x += key + wide + gap;
        }
    }

    void DrawGraph(Graphics g, Graph a)
    {
        Rectangle p = a.Plot;
        Ink.Write(g, a.Title, title, new Rectangle(plots.X + S(12), p.Y - S(30), S(200), S(20)), Theme.Text, -1);
        string what = Averages ? "average per character" : opened >= 0 ? TeamName(opened) : "";
        Ink.Write(g, what, small, new Rectangle(plots.X + S(12) + Ink.Wide(a.Title, title) + S(8), p.Y - S(29), S(200), S(20)), Theme.Dim, -1);
        if (a.Empty)
        {
            bool any = false;
            foreach (var c in views) if (log.Latest(c.Index) != null) any = true;
            string text = !any ? "The lines start here as soon as numbers are read from a game."
                : "No " + a.Title + " numbers in " + RangeWords[range] + "." + (range < 3 ? " Try a longer time." : "");
            Ink.Write(g, text, normal, Rectangle.FromLTRB(plots.X + S(12), p.Y, plots.Right - S(12), p.Bottom), Theme.Dim, 0);
            return;
        }
        for (int i = 0; i <= (int)Math.Round((a.High - a.Low) / a.Step); i++)
        {
            double v = a.Low + i * a.Step; int y = (int)Math.Round(Y(a, v));
            bool zero = Math.Abs(v) < a.Step / 1000;
            Ink.Fill(g, zero ? Color.FromArgb(70, Theme.Dim) : Ink.Line, new Rectangle(p.X, y, p.Width, 1));
            Ink.Write(g, AxisText(a, v), small, new Rectangle(plots.X + S(2), y - S(8), p.X - plots.X - S(10), S(16)), Theme.Dim, 1);
        }
        DrawTimes(g, a);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.SetClip(Rectangle.Inflate(p, S(6), S(6)));
        for (int c = 0; c < lineNames.Length; c++)
            using (var pen = new Pen(lineInks[c], S(2)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                var piece = new List<PointF>();
                foreach (Dot d in a.Lines[c])
                {
                    piece.Add(new PointF(X(a, d.T), Y(a, d.V)));
                    if (d.Joined) continue;
                    // Level until the hunting time ends. What has not happened yet is dashed.
                    double past = Math.Min(d.Stop, now), end = Math.Min(d.Stop, until), turn = Math.Max(d.T, past);
                    if (X(a, past) - X(a, d.T) >= 1) piece.Add(new PointF(X(a, past), Y(a, d.V)));
                    if (X(a, end) - X(a, turn) >= 1) using (var ahead = new Pen(Color.FromArgb(170, lineInks[c]), S(2)) { DashStyle = DashStyle.Dash }) g.DrawLine(ahead, X(a, turn), Y(a, d.V), X(a, end), Y(a, d.V));
                    if (piece.Count > 1) g.DrawLines(pen, piece.ToArray()); else DrawDot(g, piece[0], lineInks[c], S(3), 0);
                    piece.Clear();
                }
            }
        // Every recording is a point of its own, as long as there are few enough to tell apart. All dots lie above all lines.
        for (int c = 0; c < lineNames.Length; c++)
            if (a.Lines[c].Count <= 40) foreach (Dot d in a.Lines[c]) if (d.T >= from) DrawDot(g, new PointF(X(a, d.T), Y(a, d.V)), lineInks[c], S(4), S(1));
        for (int c = 0; c < lineNames.Length; c++)
            if (Current(a.Lines[c])) { Dot d = a.Lines[c][a.Lines[c].Count - 1]; if (d.T >= from) DrawDot(g, new PointF(X(a, d.T), Y(a, d.V)), lineInks[c], S(4), S(2)); }
        g.ResetClip();
        DrawNames(g, a);
        g.SmoothingMode = SmoothingMode.None;
    }

    // Whether a hunt still goes on, so its name belongs at the right end.
    bool Current(List<Dot> line) { return line.Count > 0 && now - line[line.Count - 1].Stop < 60; }

    static void DrawDot(Graphics g, PointF at, Color c, int r, int ring)
    {
        if (ring > 0) using (var b = new SolidBrush(Theme.Bar)) g.FillEllipse(b, at.X - r - ring, at.Y - r - ring, 2 * (r + ring), 2 * (r + ring));
        using (var b = new SolidBrush(c)) g.FillEllipse(b, at.X - r, at.Y - r, 2 * r, 2 * r);
    }

    void DrawTimes(Graphics g, Graph a)
    {
        int step = range == 0 ? 10 : range == 1 ? 60 : range == 2 ? 180 : 1440;   // minutes between marks
        string pattern = range == 3 ? "ddd d MMM" : "HH:mm";
        int need = Ink.Wide(range == 3 ? "Wed 28 Dec" : "00:00", small) + S(14);
        while (a.Plot.Width * step * 60.0 / (until - from) < need) step *= 2;
        DateTime end = DateTime.Now.AddSeconds(until - now), t = DateTime.Now.AddSeconds(-span).Date;
        if (X(a, until) - X(a, now) > S(4))
        {
            int x = (int)X(a, now);
            Ink.Fill(g, Color.FromArgb(110, Theme.Gold), new Rectangle(x, a.Plot.Y - S(4), 1, a.Plot.Height + S(4)));
            Ink.Write(g, "Now", small, new Rectangle(x - S(30), a.Plot.Y - S(20), S(60), S(15)), Theme.Gold, 0);
        }
        for (; t <= end; t = t.AddMinutes(step))
        {
            double at = HuntLog.Seconds(t);
            if (at < from) continue;
            int mark = (int)X(a, at);
            Ink.Fill(g, Ink.Line, new Rectangle(mark, a.Plot.Bottom, 1, S(4)));
            Ink.Write(g, t.ToString(pattern, CultureInfo.InvariantCulture), small, new Rectangle(mark - need / 2, a.Plot.Bottom + S(5), need, S(15)), Theme.Dim, 0);
        }
    }

    // Names at the right end of the lines, moved apart where lines end close together.
    void DrawNames(Graphics g, Graph a)
    {
        Func<int, float> end = delegate(int c) { return Y(a, a.Lines[c][a.Lines[c].Count - 1].V); };
        var who = new List<int>();
        for (int c = 0; c < lineNames.Length; c++) if (Current(a.Lines[c])) who.Add(c);
        if (who.Count == 0) return;
        who.Sort(delegate(int p, int q) { int by = end(p).CompareTo(end(q)); return by != 0 ? by : p.CompareTo(q); });
        int high = S(15);
        var y = new float[who.Count];
        for (int i = 0; i < y.Length; i++) y[i] = i == 0 ? Math.Max(a.Plot.Y, end(who[0])) : Math.Max(end(who[i]), y[i - 1] + high);
        for (int i = y.Length - 1; i >= 0; i--) y[i] = Math.Min(y[i], i == y.Length - 1 ? a.Plot.Bottom : y[i + 1] - high);
        int x = a.Plot.Right + S(8);
        for (int i = 0; i < y.Length; i++)
        {
            using (var pen = new Pen(lineInks[who[i]], 1f)) g.DrawLine(pen, x, end(who[i]), x + S(12), y[i]);
            DrawDot(g, new PointF(x + S(10), y[i]), lineInks[who[i]], S(3), 0);
            Ink.Write(g, lineNames[who[i]], small, new Rectangle(x + S(16), (int)y[i] - S(8), plots.Right - x - S(18), S(16)), Theme.Text, -1);
        }
    }

    // The value of a line at a moment, on the line as it is drawn. Null where there is no line. A line that starts within the
    // slack after it still counts, because a team is read within a few seconds. stop: until when this piece of it goes on.
    static double? ValueAt(List<Dot> line, double t, double slack, out double stop)
    {
        double? v = null; stop = 0;
        for (int i = 0; i < line.Count; i++)
        {
            Dot p = line[i];
            if (v == null && p.T > t) { if (p.T - t > slack) return null; v = p.V; }
            if (v == null && p.Joined && i + 1 < line.Count && t <= line[i + 1].T) v = p.V + (line[i + 1].V - p.V) * (t - p.T) / Math.Max(1, line[i + 1].T - p.T);
            if (p.Joined) continue;
            if (v == null && t <= p.Stop) v = p.V;
            if (v != null) { stop = p.Stop; return v; }
        }
        return v;
    }
    double? ValueAt(List<Dot> line, double t) { double stop; return ValueAt(line, t, (until - from) * 0.003, out stop); }

    void DrawReadout(Graphics g)
    {
        DateTime when = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(hoverAt).ToLocalTime();
        string head = Say.Clock(when, DateTime.Now) + (hoverAt > now + 60 ? ", expected" : "");
        foreach (var a in graphs)
        {
            if (a.Empty) continue;
            var shown = new List<int>(); var text = new List<string>(); int numbers = 0, names = 0;
            for (int c = 0; c < lineNames.Length; c++)
            {
                double? v = ValueAt(a.Lines[c], hoverAt);
                if (v == null) continue;
                shown.Add(c); text.Add(Say.Short(v, a.Signed));
                numbers = Math.Max(numbers, Ink.Wide(text[text.Count - 1], title)); names = Math.Max(names, Ink.Wide(lineNames[c], small));
            }
            if (shown.Count == 0) continue;
            float x = X(a, hoverAt);
            Ink.Fill(g, Theme.Dim, new Rectangle((int)x, a.Plot.Y, 1, a.Plot.Height));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (int c in shown) DrawDot(g, new PointF(x, Y(a, ValueAt(a.Lines[c], hoverAt).Value)), lineInks[c], S(4), S(2));
            g.SmoothingMode = SmoothingMode.None;

            names = Math.Min(names, S(150));
            int row = S(17), wide = Math.Max(S(10) + S(20) + numbers + S(8) + names + S(10), Ink.Wide(head, small) + S(20)), high = S(24) + row * shown.Count + S(5);
            int left = (int)x + S(12) + wide <= a.Plot.Right ? (int)x + S(12) : (int)x - S(12) - wide;
            var box = new Rectangle(left, Math.Max(plots.Y, Math.Min(a.Plot.Y + S(4), a.Plot.Bottom - high)), wide, high);
            Ink.Fill(g, Theme.Btn, Rectangle.Inflate(box, 1, 1)); Ink.Fill(g, Theme.Back, box);
            Ink.Write(g, head, small, new Rectangle(box.X + S(10), box.Y + S(5), wide - S(20), S(16)), Theme.Dim, -1);
            for (int i = 0; i < shown.Count; i++)
            {
                int y = box.Y + S(24) + i * row, at = box.X + S(10);
                Ink.Fill(g, lineInks[shown[i]], new Rectangle(at, y + row / 2 - S(1), S(14), S(3)));
                Ink.Write(g, text[i], title, new Rectangle(at + S(20), y, numbers, row), Ink.ForNumber(text[i]), 1);
                Ink.Write(g, lineNames[shown[i]], small, new Rectangle(at + S(20) + numbers + S(8), y, names, row), Theme.Dim, -1);
            }
        }
    }

    // Moves the read-out to the nearest reading, so the pointer never has to be exactly on a line.
    void HoverGraphs(Point at)
    {
        double found = -1;
        if (picture != null && plots.Contains(at) && at.X >= graphs[0].Plot.X - S(8) && at.X <= graphs[0].Plot.Right + S(8))
        {
            double t = from + (at.X - graphs[0].Plot.X) * (until - from) / graphs[0].Plot.Width, best = double.MaxValue;
            foreach (var a in graphs) foreach (var l in a.Lines) foreach (var d in l)
                if (Math.Abs(d.T - t) < best && d.T >= from) { best = Math.Abs(d.T - t); found = d.T; }
            if (best > (until - from) * 0.01) found = Math.Max(from, Math.Min(until, t));                    // between two readings: the line itself
        }
        if (found == hoverAt) return;
        hoverAt = found; Invalidate(plots);
    }

    // ---- Past hunts ----

    // A hunt is past when its time is up, when a newer one began, or when nothing was read for an hour. With hourly
    // readings that takes a little longer.
    bool StillGoing(HuntRun r, DateTime now)
    {
        if (log.Latest(r.Index) != r) return false;
        bool fresh = (now - r.End).TotalMinutes <= (Reading.Hourly ? Reading.FreshMinutes : 60);
        // A member that was not read again is still hunting as long as its team is.
        foreach (var c in views) if (c.Index == r.Index) { Party p = parties.Of(c); return !p.Over(c, now) && (fresh || p.EndOf(c) > now); }
        return fresh;
    }

    void FindPast(DateTime now)
    {
        past = new List<PastHunt>();
        foreach (var r in log.Runs)
        {
            bool here = false; foreach (var c in views) here |= c.Index == r.Index; // not a team that was turned off
            if (!here || StillGoing(r, now)) continue;
            // All four of a team bring the same news, so they share a row. With one team the characters are what counts.
            PastHunt hunt = teams < 2 ? null : past.Find(delegate(PastHunt h) { return h.Takes(r); });
            if (hunt == null) past.Add(hunt = new PastHunt());
            hunt.Add(r);
        }
        scroll = Math.Max(0, Math.Min(scroll, past.Count - Shown));
        string text = PastText(now);
        if (text == pastDrawn) return;
        pastDrawn = text; Invalidate(list);
    }

    int Shown { get { return Math.Max(1, (list.Bottom - S(4) - itemsTop) / Math.Max(1, itemHigh)); } }

    // Everything visible in the list, to see whether it has to be painted again.
    string PastText(DateTime now)
    {
        var s = new StringBuilder().Append(past.Count).Append('|').Append(now.Date.Ticks);
        for (int i = scroll; i < Math.Min(past.Count, scroll + Shown); i++) s.Append('|').Append(string.Join("|", PastRow(past[i], now)));
        return s.ToString();
    }

    // The ninth text is the small note beside the name, the tenth marks a hunt during a double XP event.
    string[] PastRow(PastHunt h, DateTime now)
    {
        int team = h.Runs[0].Index / Limits.TeamSize, many = h.Runs.Count; string place = null; bool twice = false;
        foreach (var r in h.Runs) { place = place ?? r.Place; twice |= r.Event; }
        string who = many == Limits.TeamSize && place != null ? "" : many > 1 ? many + " characters" : teams < 2 ? "" : TeamName(team) + ", one read";
        return new[]
        {
            many > 1 ? TeamName(team) : h.Runs[0].Name, Say.Length(h.End - h.Start),
            Say.Short(h.Sum(delegate(HuntRun r) { return r.TotalXp; }, true), false), Say.Short(h.Sum(delegate(HuntRun r) { return r.Loot; }, false), false),
            Say.Day(h.Start, now) + " " + Say.Time(h.Start) + " \u2013 " + Say.Time(h.End), "",
            Say.Short(h.Sum(delegate(HuntRun r) { return r.XpHour; }, true), false), Say.Short(h.Sum(delegate(HuntRun r) { return r.ProfitHour; }, false), true),
            place == null ? who : who == "" ? place : place + ", " + who, twice ? "2x XP" : ""
        };
    }

    Rectangle Thumb()
    {
        var track = Rectangle.FromLTRB(list.Right - S(8), itemsTop, list.Right - S(3), itemsTop + Shown * itemHigh);
        if (past.Count <= Shown) return Rectangle.Empty;
        int high = Math.Max(S(28), track.Height * Shown / past.Count);
        return new Rectangle(track.X, track.Y + (track.Height - high) * scroll / (past.Count - Shown), track.Width, high);
    }

    void DrawList(Graphics g)
    {
        Ink.Fill(g, Theme.Bar, list);
        DateTime now = DateTime.Now;
        int left = list.X + S(12), right = list.Right - S(16);
        Ink.Write(g, "Past hunts", title, new Rectangle(left, list.Y, S(150), S(38)), Theme.Text, -1);
        if (past.Count == 0)
        {
            var middle = Rectangle.FromLTRB(left, list.Y + S(38), list.Right - S(12), list.Bottom);
            Ink.Write(g, "No finished hunts yet.", normal, new Rectangle(middle.X, middle.Y + middle.Height / 2 - S(20), middle.Width, S(18)), Theme.Text, 0);
            Ink.Write(g, "Each hunt is added here when it ends.", normal, new Rectangle(middle.X, middle.Y + middle.Height / 2, middle.Width, S(18)), Theme.Dim, 0);
            return;
        }
        Ink.Write(g, past.Count == 1 ? "1 hunt" : past.Count + " hunts", small, new Rectangle(right - S(120), list.Y, S(120), S(38)), Theme.Dim, 1);

        // Two lines per hunt: what it was and what it brought, with when it was and the hourly rates below.
        double wide = right - left;
        int[] edge = { left, left + (int)(wide * 0.40), left + (int)(wide * 0.62), left + (int)(wide * 0.80), right };
        string[] heads = teams < 2 ? new[] { "Character", "Length", "Total XP", "Loot", "Started \u2013 ended", "", "XP/hour", "Profit/hour" }
            : new[] { "Team", "Length", "XP each", "Team loot", "Started \u2013 ended", "", "XP/hour each", "Team profit/hour" };
        int top = list.Y + S(38), high = S(15);
        for (int i = 0; i < 8; i++)
        {
            Rectangle at = Cell(edge, i, top, high, high);
            Ink.Write(g, Ink.Wide(heads[i], small) <= at.Width ? heads[i] : heads[i].Replace("/hour", "/h").Replace("Team ", ""), small, at, Theme.Dim, i % 4 == 0 ? -1 : 1);
        }

        for (int n = 0; n < Shown && scroll + n < past.Count; n++)
        {
            PastHunt r = past[scroll + n]; int y = itemsTop + n * itemHigh, line = itemHigh / 2 - S(2);
            Ink.Fill(g, Ink.Line, new Rectangle(list.X, y, list.Width, 1));
            Color mark = Theme.Dim; foreach (var c in views) if (c.Index == r.Runs[0].Index) mark = Tint(c);
            Ink.Fill(g, mark, new Rectangle(list.X, y + 1, S(5), itemHigh - 1));
            string[] text = PastRow(r, now);
            for (int i = 0; i < 8; i++)
            {
                Rectangle at = Cell(edge, i, y + S(3), line, line - S(1));
                Color ink = i == 4 || i == 1 ? Theme.Dim : text[i] == "" ? Theme.Dim : i == 0 ? Theme.Text : Ink.ForNumber(text[i]);
                if (i > 5 && ink == Theme.Text) ink = Theme.Dim;
                Ink.Write(g, text[i], i == 0 ? title : i < 4 ? normal : small, at, ink, i % 4 == 0 ? -1 : 1);
                if (i > 0) continue;
                int used = Ink.Wide(text[0], title) + S(8), tag = text[9] == "" ? 0 : Ink.Wide(text[9], small) + S(8), note = Math.Min(Ink.Wide(text[8], small), at.Width - used - tag); if (note < Math.Min(Ink.Wide(text[8], small), S(50))) note = 0;
                Ink.Write(g, text[8], small, new Rectangle(at.X + used, at.Y + S(1), note, at.Height), Theme.Dim, -1);
                Ink.Write(g, text[9], small, new Rectangle(at.X + used + note + (note > 0 ? S(8) : 0), at.Y + S(1), tag, at.Height), Theme.Gold, -1);
            }
        }
        Rectangle thumb = Thumb();
        if (!thumb.IsEmpty) Ink.Fill(g, dragFrom >= 0 ? Theme.Dim : Ink.Grip, thumb);
    }

    // Place of one text in a row of two lines and four columns. The dates may use the empty place next to them.
    static Rectangle Cell(int[] edge, int i, int y, int high, int second)
    {
        int c = i % 4, right = i == 4 ? edge[2] : c == 0 ? edge[1] - 6 : edge[c + 1];
        return Rectangle.FromLTRB(edge[c], i < 4 ? y : y + high, right, i < 4 ? y + high : y + high + second);
    }

    void ScrollTo(int to)
    {
        to = Math.Max(0, Math.Min(to, past.Count - Shown));
        if (to == scroll) return;
        scroll = to; pastDrawn = PastText(DateTime.Now); Invalidate(list);
    }

    // ---- Mouse ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFrom >= 0)
        {
            int room = Shown * itemHigh - Thumb().Height;
            if (room > 0) ScrollTo(dragScroll + (int)Math.Round((e.Y - dragFrom) * (double)(past.Count - Shown) / room));
            return;
        }
        int row = -1;
        for (int i = 0; i < rows.Length; i++) if (rows[i] >= 0 && Row(i).Contains(e.Location)) row = i;
        bool block; int team = TeamAt(e.Location, out block); if (teams < 2) team = -1;
        bool onSupply = row >= 0 && supplyColumn.Contains(e.Location); HoverNeed(onSupply ? row : -1);
        string tip = onSupply ? null : row >= 0 ? (views[rows[row]].Open ? "This game is open. Click to see it large." : "Not open. Click to go to its team.") : block ? RestTip + (team >= 0 ? "\nClick to see its characters in the graphs." : "") : null;
        if (tip != tipShown) { tipShown = tip; tips.SetToolTip(this, tip); }
        Cursor = row >= 0 || team >= 0 ? Cursors.Hand : Cursors.Default;
        HoverRow(row); HoverGraphs(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        HoverRow(-1); HoverGraphs(new Point(-1, -1)); HoverNeed(-1);
    }

    const string RestTip = "The hunt ends for the whole team when the first one has no hunting time left.\nFully rested counts from then on, going straight to bed.";
    string tipShown;

    void HoverRow(int row)
    {
        if (row == hoverRow) return;
        if (hoverRow >= 0) Invalidate(Row(hoverRow));
        if (row >= 0) Invalidate(Row(row));
        hoverRow = row;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Rectangle grip = Rectangle.Inflate(Thumb(), S(6), 0);
        if (e.Button == MouseButtons.Left && !Thumb().IsEmpty && grip.Contains(e.Location)) { dragFrom = e.Y; dragScroll = scroll; Invalidate(list); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragFrom >= 0) { dragFrom = -1; Invalidate(list); }
    }

    // Another window can take the mouse in the middle of a drag; the button-up then never arrives here.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (dragFrom >= 0 && !Capture) { dragFrom = -1; Invalidate(list); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        bool block; int team = TeamAt(e.Location, out block);
        if (team >= 0 && teams > 1) { Open(team); return; }
        if (GameClicked == null) return;
        for (int i = 0; i < rows.Length; i++) if (rows[i] >= 0 && Row(i).Contains(e.Location)) { GameClicked(views[rows[i]].Index); return; }
    }

    // Windows sends the wheel to whatever is under the pointer, so the list scrolls without taking the focus.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (list.Contains(e.Location)) ScrollTo(scroll - Math.Sign(e.Delta) * 3);
    }
}
