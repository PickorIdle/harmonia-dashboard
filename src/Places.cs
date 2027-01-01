// The page "Places": where each team has hunted and what it earned there, so that a new place can be compared with the others.
// It only shows what the hunt log remembers. What the user says about a hunt (the place, a double XP event) is kept there too.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

public class PlacesPage : Panel
{
    // A hunt of a team: the runs of its characters that began together, as in "Past hunts" of the overview.
    class TeamHunt
    {
        public readonly List<HuntRun> Runs = new List<HuntRun>();
        public DateTime Start, End;
        public bool Running;

        public void Add(HuntRun r) { if (Runs.Count == 0 || r.Start < Start) Start = r.Start; if (Runs.Count == 0 || r.End > End) End = r.End; Runs.Add(r); }

        // Began together with this one, went on at the same time, and its character is not in here yet.
        public bool Takes(HuntRun r)
        {
            if (Runs[0].Index / Limits.TeamSize != r.Index / Limits.TeamSize || r.Start > End || r.End < Start || Runs.Exists(delegate(HuntRun a) { return a.Index == r.Index; })) return false;
            return HuntNow.SameStart((r.Start - Start).TotalMinutes, (r.End - r.Start).TotalMinutes, 0, (End - Start).TotalMinutes);
        }

        public double Hours { get { return Math.Max(0, (End - Start).TotalHours); } }
        public bool Event { get { return Runs.Exists(delegate(HuntRun r) { return r.Event; }); } }
        public string Place { get { foreach (var r in Runs) if (!string.IsNullOrEmpty(r.Place)) return r.Place.Trim(); return ""; } }

        // Per character. Null when nobody has a number.
        public double? Each(Func<HuntRun, double?> pick)
        {
            double sum = 0; int n = 0;
            foreach (var r in Runs) { double? v = pick(r); if (v != null) { sum += v.Value; n++; } }
            return n == 0 ? (double?)null : sum / n;
        }
        public double? Xp { get { return Each(delegate(HuntRun r) { return r.XpHour; }); } }
        // For the whole team, also when only some of the four were read: otherwise a hunt with one reading would look four times worse.
        public double? Profit { get { return Each(delegate(HuntRun r) { return r.ProfitHour; }) * Limits.TeamSize; } }
        // What 8 hours of supplies cost the team.
        public double? Supplies { get { return Each(SupplyLog.CostPerHour) * Limits.TeamSize * SupplyLog.Hours; } }
        public bool Whole { get { return Runs.Count == Limits.TeamSize; } }
    }

    // All hunts of one team at one place, with averages weighted by the hours.
    class Spot
    {
        public string Name = "";                 // "" when the place is not known
        public readonly List<TeamHunt> Hunts = new List<TeamHunt>(); // newest first
        public double Hours;
        public double? Xp, Profit, Supplies;
        public double XpHours, ProfitHours;      // how long the numbers were measured
        public bool OnlyEvent, BestXp, BestProfit, Whole = true;
        public bool Running { get { return Hunts.Exists(delegate(TeamHunt h) { return h.Running; }); } }
        public DateTime Last { get { DateTime t = DateTime.MinValue; foreach (var h in Hunts) if (h.End > t) t = h.End; return t; } }

        public void Count()
        {
            Hours = 0; OnlyEvent = Hunts.TrueForAll(delegate(TeamHunt h) { return h.Event; });
            double xp = 0, profit = 0, cost = 0, costHours = 0; XpHours = ProfitHours = 0;
            foreach (var h in Hunts)
            {
                // A hunt that was loaded once, right at its start, still counts a little.
                double hours = Math.Max(h.Hours, 1 / 60.0); Hours += h.Hours; Whole &= h.Whole;
                if (h.Xp != null && (OnlyEvent || !h.Event)) { xp += h.Xp.Value * hours; XpHours += hours; }
                if (h.Profit != null) { profit += h.Profit.Value * hours; ProfitHours += hours; }
                if (h.Supplies != null) { cost += h.Supplies.Value * hours; costHours += hours; }
            }
            Supplies = costHours > 0 ? cost / costHours : (double?)null;
            Xp = XpHours > 0 ? xp / XpHours : (double?)null; Profit = ProfitHours > 0 ? profit / ProfitHours : (double?)null;
        }
    }

    class Block
    {
        public int Team;
        public readonly List<Spot> Spots = new List<Spot>();
        public double XpLow, XpHigh, ProfitLow, ProfitHigh;      // the scale of the bars, the same within a team
    }

    // One line on the page. Without a spot it is the head of a team, with a hunt it is a line under an opened place.
    class Line { public Block Block; public Spot Spot; public TeamHunt Hunt; public int Y, High; }

    const double Enough = 0.5;                   // hours; less tells little about a place

    readonly HuntLog log;
    readonly Func<int, int> S;
    readonly Font small, normal, number, strong, title;
    readonly ToolTip tips = new ToolTip();
    string[] names = new string[0];
    List<Block> blocks = new List<Block>();
    readonly List<Line> lines = new List<Line>();
    readonly HashSet<string> opened = new HashSet<string>();
    int version = -1, total, scroll, hot = -1, hotHead = -1, dragFrom = -1, dragScroll;
    long minute = -1;
    string named = "", tip;
    bool byXp;                                   // the order of the places: by XP, or else by profit

    // Whether a team is known to be at home. Then its last hunt is not running, however fresh its numbers are.
    public Func<int, bool> AtHome = delegate { return false; };

    public event Action<int, string> ShopFor; // show the shopping list of this team for this place
    bool hotShop;

    // The report of the hunt that is going on, see Report.cs.
    public event Action SaveReport, OpenReports; readonly Button save, open; string said = ""; DateTime saidAt;
    public bool Saving { set { save.Text = value ? "Reading the games..." : SaveText; save.Enabled = !value; said = ""; Invalidate(); } }
    public void Say2(string text) { said = text; saidAt = DateTime.Now; Invalidate(); }
    const string SaveText = "Save hunt report";

    public PlacesPage(HuntLog log, Func<int, int> scale)
    {
        this.log = log; S = scale;
        BackColor = Theme.Back; DoubleBuffered = true; ResizeRedraw = true;
        small = Ink.Make(S, 12, false); normal = Ink.Make(S, 13, false); number = Ink.Make(S, 14, false); strong = Ink.Make(S, 14, true); title = Ink.Make(S, 16, true);
        save = Theme.MakeButton(SaveText, "Saves XP, profit, levels and routine codes of a team that is hunting now. It opens the routine of each open game for a moment.", tips, delegate { if (SaveReport != null) SaveReport(); });
        open = Theme.MakeButton("All reports", "Shows the saved hunt reports", tips, delegate { if (OpenReports != null) OpenReports(); });
        foreach (Button b in new[] { save, open }) { b.AutoSize = false; b.Size = new Size(S(b == save ? 160 : 100), S(28)); Controls.Add(b); }
        save.BackColor = Theme.Gold; save.ForeColor = Color.Black;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { tips.Dispose(); foreach (var f in new[] { small, normal, number, strong, title }) f.Dispose(); }
    }

    // ---- What there is to show ----

    // Cheap to call often: it only looks again when something was read, when a minute has passed, or when a team got another name.
    public void Present(string[] teamNames)
    {
        string all = string.Join("|", teamNames); long now = DateTime.Now.Ticks / TimeSpan.TicksPerMinute;
        if (version == log.Version && minute == now && named == all) return;
        version = log.Version; minute = now; named = all; names = teamNames;
        Find();
    }

    void Find()
    {
        DateTime now = DateTime.Now; var found = new List<Block>();
        for (int team = 0; team < names.Length; team++) found.Add(new Block { Team = team });
        var hunts = new List<TeamHunt>();
        foreach (var r in log.Runs)
        {
            if (r.Index / Limits.TeamSize >= names.Length) continue; // a team that was turned off
            TeamHunt hunt = hunts.Find(delegate(TeamHunt h) { return h.Takes(r); });
            if (hunt == null) hunts.Add(hunt = new TeamHunt());
            hunt.Add(r);
        }
        foreach (var h in hunts)
        {
            int team = h.Runs[0].Index / Limits.TeamSize;
            h.Running = !AtHome(team) && (now - h.End).TotalMinutes <= Reading.FreshMinutes && h.Runs.Exists(delegate(HuntRun r) { return log.Latest(r.Index) == r; });
            string place = h.Place; Spot spot = found[team].Spots.Find(delegate(Spot s) { return string.Equals(s.Name, place, StringComparison.OrdinalIgnoreCase); });
            if (spot == null) found[team].Spots.Add(spot = new Spot { Name = place });
            spot.Hunts.Add(h);
        }
        foreach (var b in found) Weigh(b);
        blocks = found; Arrange();
    }

    void Weigh(Block b)
    {
        int xp = 0, profit = 0; Spot bestXp = null, bestProfit = null;
        foreach (var s in b.Spots)
        {
            s.Count();
            if (s.Xp != null) { b.XpLow = Math.Min(b.XpLow, s.Xp.Value); b.XpHigh = Math.Max(b.XpHigh, s.Xp.Value); }
            if (s.Profit != null) { b.ProfitLow = Math.Min(b.ProfitLow, s.Profit.Value); b.ProfitHigh = Math.Max(b.ProfitHigh, s.Profit.Value); }
            // The single hunts under an opened place use the same scale.
            if (opened.Contains(Key(b, s)))
                foreach (var h in s.Hunts)
                {
                    if (h.Xp != null) { b.XpLow = Math.Min(b.XpLow, h.Xp.Value); b.XpHigh = Math.Max(b.XpHigh, h.Xp.Value); }
                    if (h.Profit != null) { b.ProfitLow = Math.Min(b.ProfitLow, h.Profit.Value); b.ProfitHigh = Math.Max(b.ProfitHigh, h.Profit.Value); }
                }
            if (s.Name == "") continue;
            // Only places that are known well enough can be the best, and only when there is something to compare them with.
            if (s.Xp != null && !s.OnlyEvent && s.XpHours >= Enough) { xp++; if (bestXp == null || s.Xp > bestXp.Xp) bestXp = s; }
            if (s.Profit != null && s.ProfitHours >= Enough) { profit++; if (bestProfit == null || s.Profit > bestProfit.Profit) bestProfit = s; }
        }
        if (xp > 1) bestXp.BestXp = true;
        if (profit > 1) bestProfit.BestProfit = true;
        b.Spots.Sort(delegate(Spot p, Spot q)
        {
            if ((p.Name == "") != (q.Name == "")) return p.Name == "" ? 1 : -1;
            bool pTold = Tells(p), qTold = Tells(q); if (pTold != qTold) return pTold ? -1 : 1;
            int by = Nullable.Compare(byXp ? q.Xp : q.Profit, byXp ? p.Xp : p.Profit);
            return by != 0 ? by : string.Compare(p.Name, q.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    // Whether the number it is sorted by says something about the place.
    bool Tells(Spot s) { return byXp ? s.Xp != null && !s.OnlyEvent && s.XpHours >= Enough : s.Profit != null && s.ProfitHours >= Enough; }

    static string Key(Block b, Spot s) { return b.Team + "|" + s.Name.ToUpperInvariant(); }

    // ---- Where it all is ----

    int Upper { get { return S(76); } }            // the title and the heads stay while the rest scrolls

    void Arrange()
    {
        lines.Clear(); int y = 0;
        foreach (var b in blocks)
        {
            if (y > 0) y += S(10);
            lines.Add(new Line { Block = b, Y = y, High = S(32) }); y += S(32);
            foreach (var s in b.Spots)
            {
                lines.Add(new Line { Block = b, Spot = s, Y = y, High = S(36) }); y += S(36);
                if (!opened.Contains(Key(b, s))) continue;
                foreach (var h in s.Hunts) { lines.Add(new Line { Block = b, Spot = s, Hunt = h, Y = y, High = S(26) }); y += S(26); }
            }
        }
        total = y; hot = -1; ScrollTo(scroll); Invalidate();
    }

    Rectangle View { get { return new Rectangle(S(2), Upper, Math.Max(1, Width - S(4)), Math.Max(1, Height - Upper - S(2))); } }

    void ScrollTo(int to)
    {
        to = Math.Max(0, Math.Min(to, total - View.Height));
        if (to == scroll) return;
        scroll = to; Invalidate();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (open != null) { open.Location = new Point(Width - S(16) - open.Width, S(9)); save.Location = new Point(open.Left - S(8) - save.Width, S(9)); } ScrollTo(scroll); }

    // The left edges of: place, hunts, hours, XP, profit, last hunted, and the right end.
    int[] Edges()
    {
        double[] shares = { 23, 6, 9, 21, 23, 9, 9 }; Rectangle v = View; int left = v.X + S(18), wide = v.Width - S(18) - S(20);
        var edge = new int[shares.Length + 1]; double sum = 0, x = left; foreach (double s in shares) sum += s;
        for (int i = 0; i < shares.Length; i++) { edge[i] = (int)x; x += shares[i] / sum * wide; }
        edge[shares.Length] = left + wide; return edge;
    }

    Rectangle Thumb()
    {
        Rectangle v = View; if (total <= v.Height) return Rectangle.Empty;
        int high = Math.Max(S(28), v.Height * v.Height / total);
        return new Rectangle(v.Right - S(8), v.Y + (v.Height - high) * scroll / (total - v.Height), S(5), high);
    }

    Rectangle HeadXp { get { int[] e = Edges(); return Rectangle.FromLTRB(e[3], S(46), e[4] - S(16), Upper); } }
    Rectangle HeadProfit { get { int[] e = Edges(); return Rectangle.FromLTRB(e[4], S(46), e[5] - S(16), Upper); } }

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < S(500) || Height < S(200)) return; // while the window is being minimized
        Graphics g = e.Graphics; int[] edge = Edges(); int gap = S(16); DateTime now = DateTime.Now;
        if (blocks.TrueForAll(delegate(Block b) { return b.Spots.Count == 0; }))
        {
            Ink.Fill(g, Theme.Bar, new Rectangle(S(2), S(2), Width - S(4), Height - S(4)));
            Ink.Write(g, "Nowhere to compare yet.", title, new Rectangle(0, Height / 2 - S(26), Width, S(24)), Theme.Text, 0);
            Ink.Write(g, "After the first load, every place your teams hunt at appears here with its XP and profit per hour.", normal, new Rectangle(S(20), Height / 2 + S(2), Width - S(40), S(22)), Theme.Dim, 0);
            return;
        }

        Rectangle v = View;
        Ink.Fill(g, Theme.Bar, v);
        g.SetClip(v);
        for (int i = 0; i < lines.Count; i++)
        {
            Line l = lines[i]; var row = new Rectangle(v.X, v.Y + l.Y - scroll, v.Width, l.High);
            if (row.Bottom < v.Y || row.Y > v.Bottom) continue;
            if (l.Spot == null) DrawTeam(g, l.Block, row, edge); else if (l.Hunt == null) DrawSpot(g, l, row, edge, gap, i == hot, now); else DrawHunt(g, l, row, edge, gap, i == hot, now);
        }
        g.ResetClip();
        Rectangle thumb = Thumb(); if (!thumb.IsEmpty) Ink.Fill(g, dragFrom >= 0 ? Theme.Dim : Ink.Grip, thumb);

        // The title, and the heads just above the first team.
        Ink.Fill(g, Theme.Bar, new Rectangle(v.X, S(2), v.Width, Upper - S(2)));
        Ink.Write(g, "Places", title, new Rectangle(edge[0], S(10), S(80), S(26)), Theme.Text, -1);
        string note = "Click a place to see its hunts. Hunts with double XP do not count for XP/hour; their profit does."; bool tell = said != "" && (DateTime.Now - saidAt).TotalSeconds < 60;
        Ink.Write(g, tell ? said : note, small, new Rectangle(edge[0] + S(80), S(11), save.Left - S(16) - edge[0] - S(80), S(26)), tell ? Theme.Gold : Theme.Dim, -1);
        string[] heads = { "Place", "Hunts", "Hunted", "XP/hour each", "Team profit/hour", "8 h supplies", "Last hunted" };
        for (int i = 0; i < heads.Length; i++)
        {
            bool sorts = i == 3 || i == 4, chosen = i == 3 && byXp || i == 4 && !byXp;
            var at = new Rectangle(edge[i], S(48), edge[i + 1] - edge[i] - (i == 6 ? 0 : gap), S(22));
            Ink.Write(g, sorts && chosen ? heads[i] + "  \u25BE" : heads[i], small, at, chosen ? Theme.Gold : hotHead == i ? Theme.Text : Theme.Dim, i == 0 || sorts ? -1 : 1);
        }
        Ink.Fill(g, Ink.Line, new Rectangle(v.X, Upper - 1, v.Width, 1));
    }

    static Color TeamColor(Block b) { return TeamBlock.Colors[b.Team % TeamBlock.Colors.Length]; }

    void DrawTeam(Graphics g, Block b, Rectangle row, int[] edge)
    {
        Ink.Fill(g, Ink.Hover, row); Ink.Fill(g, TeamColor(b), new Rectangle(row.X, row.Y, S(5), row.Height));
        Ink.Write(g, names[b.Team], strong, new Rectangle(edge[0], row.Y, edge[1] - edge[0], row.Height), Theme.Text, -1);
        if (b.Spots.Count == 0) Ink.Write(g, "No hunts loaded yet.", normal, new Rectangle(edge[1], row.Y, edge[7] - edge[1], row.Height), Theme.Dim, -1);
    }

    void DrawSpot(Graphics g, Line l, Rectangle row, int[] edge, int gap, bool lit, DateTime now)
    {
        Spot s = l.Spot; bool open = opened.Contains(Key(l.Block, s)), little = s.Hours < Enough;
        if (lit) Ink.Fill(g, Ink.Hover, row);
        Ink.Fill(g, Ink.Line, new Rectangle(row.X, row.Y, row.Width, 1));
        Ink.Fill(g, TeamColor(l.Block), new Rectangle(row.X, row.Y, S(5), row.Height));
        Arrow(g, new Point(edge[0] + S(4), row.Y + row.Height / 2), open, lit ? Theme.Text : Theme.Dim);
        Color ink = little || s.Name == "" ? Theme.Dim : Theme.Text;
        Ink.Write(g, s.Name == "" ? "Unknown place" : s.Name, s.Name == "" ? number : strong, new Rectangle(edge[0] + S(16), row.Y, edge[1] - edge[0] - S(16) - gap / 2, row.Height), ink, -1);
        Ink.Write(g, s.Hunts.Count.ToString(), normal, new Rectangle(edge[1], row.Y, edge[2] - edge[1] - gap, row.Height), ink, 1);
        Ink.Write(g, Say.Length(TimeSpan.FromHours(s.Hours)), normal, new Rectangle(edge[2], row.Y, edge[3] - edge[2] - gap, row.Height), ink, 1);
        DrawValue(g, new Rectangle(edge[3], row.Y, edge[4] - edge[3] - gap, row.Height), s.Xp, "", false, s.BestXp ? "best" : s.OnlyEvent && s.Xp != null ? "2x XP" : "", l.Block.XpLow, l.Block.XpHigh, TeamColor(l.Block), little || s.OnlyEvent, strong);
        DrawValue(g, new Rectangle(edge[4], row.Y, edge[5] - edge[4] - gap, row.Height), s.Profit, s.Whole ? "" : "~", true, s.BestProfit ? "best" : "", l.Block.ProfitLow, l.Block.ProfitHigh, TeamColor(l.Block), little, strong);
        Ink.Write(g, s.Supplies == null ? Say.Nothing : "~" + Say.Short(s.Supplies, false), number, new Rectangle(edge[5], row.Y, edge[6] - edge[5] - gap, row.Height), lit && hotShop ? Theme.Gold : ink, 1);
        Ink.Write(g, s.Running ? "hunting now" : Say.Day(s.Last, now), normal, new Rectangle(edge[6], row.Y, edge[7] - edge[6], row.Height), s.Running ? Theme.Gold : Theme.Dim, 1);
    }

    void DrawHunt(Graphics g, Line l, Rectangle row, int[] edge, int gap, bool lit, DateTime now)
    {
        TeamHunt h = l.Hunt; bool little = h.Hours < Enough;
        Ink.Fill(g, lit ? Ink.Hover : Theme.Back, new Rectangle(row.X + S(5), row.Y, row.Width - S(5), row.Height));
        Ink.Fill(g, TeamColor(l.Block), new Rectangle(row.X, row.Y, S(5), row.Height));
        string when = Say.Day(h.Start, now) + " " + Say.Time(h.Start) + (h.Running ? " \u2013 now" : " \u2013 " + Say.Time(h.End)), few = h.Whole ? "" : h.Runs.Count + " of " + Limits.TeamSize + " read";
        var at = new Rectangle(edge[0] + S(16), row.Y, edge[2] - edge[0] - S(16) - gap / 2, row.Height); int used = Ink.Wide(when, normal) + S(10);
        Ink.Write(g, when, normal, at, Theme.Dim, -1);
        Ink.Write(g, few, small, new Rectangle(at.X + used, at.Y, at.Width - used, at.Height), Theme.Gold, -1);
        Ink.Write(g, Say.Length(h.End - h.Start), normal, new Rectangle(edge[2], row.Y, edge[3] - edge[2] - gap, row.Height), Theme.Dim, 1);
        DrawValue(g, new Rectangle(edge[3], row.Y, edge[4] - edge[3] - gap, row.Height), h.Xp, "", false, h.Event ? "2x XP" : "", l.Block.XpLow, l.Block.XpHigh, TeamColor(l.Block), little || h.Event, normal);
        DrawValue(g, new Rectangle(edge[4], row.Y, edge[5] - edge[4] - gap, row.Height), h.Profit, h.Whole ? "" : "~", true, "", l.Block.ProfitLow, l.Block.ProfitHigh, TeamColor(l.Block), little, normal);
        Ink.Write(g, h.Supplies == null ? Say.Nothing : "~" + Say.Short(h.Supplies, false), normal, new Rectangle(edge[5], row.Y, edge[6] - edge[5] - gap, row.Height), Theme.Dim, 1);
        Ink.Write(g, lit ? "change" : "", small, new Rectangle(edge[6], row.Y, edge[7] - edge[6], row.Height), Theme.Text, 1);
    }

    // A number, a mark beside it, and a bar from zero. Losses go to the left of zero, on the same scale.
    void DrawValue(Graphics g, Rectangle r, double? v, string about, bool signed, string mark, double low, double high, Color ink, bool dim, Font font)
    {
        int figure = S(64), beside = S(42); string text = v == null ? Say.Nothing : about + Say.Short(v, signed && about == "");
        Ink.Write(g, text, font, new Rectangle(r.X, r.Y, figure, r.Height), v < 0 ? Ink.Warn : dim || v == null ? Theme.Dim : Theme.Text, 1);
        Ink.Write(g, mark, small, new Rectangle(r.X + figure + S(6), r.Y, beside, r.Height), mark == "best" ? Theme.Gold : Theme.Dim, -1);
        var room = Rectangle.FromLTRB(r.X + figure + beside + S(8), r.Y, r.Right, r.Bottom);
        if (v == null || room.Width < S(24) || high - low <= 0) return;
        double each = room.Width / (high - low); int zero = room.X + (int)Math.Round(-low * each), end = zero + (int)Math.Round(v.Value * each), thick = font == strong ? S(12) : S(7);
        if (Math.Abs(end - zero) < 2) end = zero + (v < 0 ? -2 : 2);
        var bar = Rectangle.FromLTRB(Math.Min(zero, end), r.Y + (r.Height - thick) / 2, Math.Max(zero, end), r.Y + (r.Height - thick) / 2 + thick);
        // Double XP cannot be compared with the others, so that is only an outline.
        if (mark == "2x XP") { if (bar.Width > 2) using (var p = new Pen(Mix(ink, Theme.Bar, 0.6))) g.DrawRectangle(p, bar.X, bar.Y, bar.Width - 1, bar.Height - 1); }
        else Ink.Fill(g, dim ? Mix(ink, Theme.Bar, 0.38) : ink, bar);
        if (low < 0) Ink.Fill(g, Theme.Dim, new Rectangle(zero, r.Y + (r.Height - thick) / 2 - S(3), 1, thick + S(6)));
    }

    static Color Mix(Color a, Color b, double part) { return Color.FromArgb((int)(a.R * part + b.R * (1 - part)), (int)(a.G * part + b.G * (1 - part)), (int)(a.B * part + b.B * (1 - part))); }

    void Arrow(Graphics g, Point at, bool down, Color ink)
    {
        int a = S(3); SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(ink, S(3) / 2f)) g.DrawLines(p, down ? new[] { new Point(at.X - a, at.Y - a / 2), new Point(at.X, at.Y + a / 2 + 1), new Point(at.X + a, at.Y - a / 2) }
            : new[] { new Point(at.X - a / 2, at.Y - a), new Point(at.X + a / 2 + 1, at.Y), new Point(at.X - a / 2, at.Y + a) });
        g.SmoothingMode = old;
    }

    // ---- Mouse ----

    int LineAt(Point at)
    {
        Rectangle v = View; if (!v.Contains(at) || at.X > v.Right - S(12) && !Thumb().IsEmpty) return -1;
        int y = at.Y - v.Y + scroll;
        for (int i = 0; i < lines.Count; i++) if (lines[i].Spot != null && y >= lines[i].Y && y < lines[i].Y + lines[i].High) return i;
        return -1;
    }

    void Heat(Point at)
    {
        int now = LineAt(at), head = HeadXp.Contains(at) ? 3 : HeadProfit.Contains(at) ? 4 : -1;
        if (blocks.TrueForAll(delegate(Block b) { return b.Spots.Count == 0; })) head = -1;
        int[] edge = Edges(); bool shop = now >= 0 && lines[now].Hunt == null && lines[now].Spot.Name != "" && at.X >= edge[5] && at.X < edge[6];
        if (now != hot || head != hotHead || shop != hotShop) { hot = now; hotHead = head; hotShop = shop; Invalidate(); }
        Cursor = now >= 0 || head >= 0 ? Cursors.Hand : Cursors.Default;
        string say = head == 3 ? "Click to put the best XP first" : head == 4 ? "Click to put the best profit first" : now < 0 ? null : shop ? "Click for the shopping list for 8 hours here"
            : lines[now].Hunt != null ? "Click to set the place, or to say that there was a double XP event" : "Click to see its hunts one by one";
        if (say != tip) { tip = say; tips.SetToolTip(this, say); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFrom < 0) { Heat(e.Location); return; }
        int room = View.Height - Thumb().Height; if (room > 0) ScrollTo(dragScroll + (int)((long)(e.Y - dragFrom) * (total - View.Height) / room));
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(new Point(-1, -1)); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Rectangle t = Thumb();
        if (e.Button == MouseButtons.Left && !t.IsEmpty && Rectangle.Inflate(t, S(6), 0).Contains(e.Location)) { dragFrom = e.Y; dragScroll = scroll; Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (dragFrom >= 0) { dragFrom = -1; Invalidate(); } }
    // Another window can take the mouse in the middle of a drag; the button-up then never arrives here.
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (dragFrom >= 0 && !Capture) { dragFrom = -1; Invalidate(); } }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollTo(scroll - Math.Sign(e.Delta) * S(72)); Heat(e.Location); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (hotHead >= 0 && e.Button == MouseButtons.Left) { byXp = hotHead == 3; Find(); return; }
        int i = LineAt(e.Location); if (i < 0) return;
        if (lines[i].Hunt != null) { MenuFor(lines[i].Hunt).Show(this, e.Location); return; }
        if (e.Button != MouseButtons.Left) return;
        if (hotShop && ShopFor != null) { ShopFor(lines[i].Block.Team, lines[i].Spot.Name); return; }
        string key = Key(lines[i].Block, lines[i].Spot);
        if (!opened.Remove(key)) opened.Add(key);
        Find();
    }

    // ---- What the user says about a hunt ----

    ContextMenuStrip MenuFor(TeamHunt h)
    {
        var menu = new ContextMenuStrip(); DateTime now = DateTime.Now; string here = h.Place;
        menu.Items.Add(names[h.Runs[0].Index / Limits.TeamSize] + ", " + Say.Day(h.Start, now) + " " + Say.Time(h.Start)).Enabled = false;
        menu.Items.Add(new ToolStripSeparator());
        var twice = (ToolStripMenuItem)menu.Items.Add("Double XP event", null, delegate { Mark(h, here, !h.Event); });
        twice.Checked = h.Event;
        var set = (ToolStripMenuItem)menu.Items.Add("Set the place");
        foreach (string place in Known())
        {
            string pick = place;
            var item = (ToolStripMenuItem)set.DropDownItems.Add(pick.Replace("&", "&&"), null, delegate { Mark(h, pick, h.Event); });
            item.Checked = string.Equals(pick, here, StringComparison.OrdinalIgnoreCase);
        }
        if (here != "") set.DropDownItems.Add("Not known", null, delegate { Mark(h, null, h.Event); });
        if (set.DropDownItems.Count > 0) set.DropDownItems.Add(new ToolStripSeparator());
        set.DropDownItems.Add("Another name, then Enter:").Enabled = false;
        var name = new ToolStripTextBox { AutoSize = false, Width = S(180), MaxLength = 40, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Name of the place" };
        name.KeyDown += delegate(object o, KeyEventArgs k)
        {
            if (k.KeyCode != Keys.Enter) return;
            k.Handled = k.SuppressKeyPress = true; string text = name.Text.Trim();
            menu.Close(); if (text != "") Mark(h, text, h.Event);
        };
        set.DropDownItems.Add(name);
        return menu;
    }

    // Every place in the log, of all teams, in the spelling that was seen last.
    List<string> Known()
    {
        var known = new List<string>();
        foreach (var r in log.Runs)
        {
            string p = (r.Place ?? "").Trim();
            if (p != "" && !known.Exists(delegate(string k) { return string.Equals(k, p, StringComparison.OrdinalIgnoreCase); })) known.Add(p);
        }
        known.Sort(StringComparer.OrdinalIgnoreCase); return known;
    }

    void Mark(TeamHunt h, string place, bool xpEvent)
    {
        // The same place in another spelling is not another place.
        if (place != null) foreach (string k in Known()) if (string.Equals(k, place, StringComparison.OrdinalIgnoreCase)) place = k;
        int team = h.Runs[0].Index / Limits.TeamSize; opened.Add(team + "|" + (place ?? "").ToUpperInvariant()); // so that it stays in sight
        log.Mark(h.Runs, place, xpEvent);
        version = log.Version; Find();
    }
}
