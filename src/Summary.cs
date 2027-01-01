// The page "Summary": what each team earned per day or per week, so that a change of place or gear can be judged over time.
// A chart with one column for each day, and beside it the numbers of one day: of all teams, of the four characters of one team,
// or of a single character.
// It only adds up what the hunt log remembers. A hunt counts up to its last reading.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

public class SummaryPage : Panel
{
    // The runs of a team that began together, as in Places.
    class TeamHunt
    {
        public readonly List<HuntRun> Runs = new List<HuntRun>();
        public DateTime Start, End;
        public void Add(HuntRun r) { if (Runs.Count == 0 || r.Start < Start) Start = r.Start; if (Runs.Count == 0 || r.End > End) End = r.End; Runs.Add(r); }
        public bool Has(int index) { foreach (var r in Runs) if (r.Index == index) return true; return false; }
        public bool Takes(HuntRun r)
        {
            return r.Start <= End && r.End >= Start && !Has(r.Index) && HuntNow.SameStart((r.Start - Start).TotalMinutes, (r.End - r.Start).TotalMinutes, 0, (End - Start).TotalMinutes);
        }
    }

    // What one team, or one character, did in one day or week.
    class Part
    {
        public Part(int members) { Gain = new int?[members]; }
        public bool Hunted, Event;
        public double? Profit, Xp;               // the whole team; per character
        public double Hours;                     // per character
        public bool About, XpAbout;              // partly worked out, because not everything was read
        public readonly int?[] Gain;             // levels of each character, null when not known

        public void Add(Part p)
        {
            Hunted |= p.Hunted; Event |= p.Event; About |= p.About; XpAbout |= p.XpAbout; Hours += p.Hours;
            if (p.Profit != null) Profit = (Profit ?? 0) + p.Profit;
            if (p.Xp != null) Xp = (Xp ?? 0) + p.Xp;
            for (int i = 0; i < Gain.Length; i++) if (p.Gain[i] != null) Gain[i] = (Gain[i] ?? 0) + p.Gain[i];
        }
        public int Known { get { int n = 0; foreach (int? g in Gain) if (g != null) n++; return n; } }
        public int Levels { get { int n = 0; foreach (int? g in Gain) n += g ?? 0; return n; } }
    }

    // A day or a week. Number: days, or weeks, since 1 January of the year 1, which was a Monday.
    class Period
    {
        public int Number; public readonly Part[] Teams, Characters;
        public Period(int number, int teams)
        {
            Number = number; Teams = new Part[teams]; Characters = new Part[teams * Limits.TeamSize];
            for (int i = 0; i < Teams.Length; i++) Teams[i] = new Part(Limits.TeamSize);
            for (int i = 0; i < Characters.Length; i++) Characters[i] = new Part(1);
        }
        public void Add(Period p) { for (int i = 0; i < Teams.Length; i++) Teams[i].Add(p.Teams[i]); for (int i = 0; i < Characters.Length; i++) Characters[i].Add(p.Characters[i]); }
    }

    // A team, or one character when Game is not -1.
    class Column
    {
        public string Name; public Color Color; public int Team, Game = -1;
        public Part Of(Period p) { return Game < 0 ? p.Teams[Team] : p.Characters[Game]; }
        public string Filter { get { return Game < 0 ? "team " + Team : "game " + Game; } }
    }
    // A button of the switches in the top row, with the colour of a team or character.
    class Choice : Button
    {
        readonly Func<int, int> S; bool over, on;
        public Color? Mark;
        public Choice(Func<int, int> scale) { S = scale; FlatStyle = FlatStyle.Flat; UseMnemonic = false; Cursor = Cursors.Hand; Margin = Padding.Empty; Visible = false; }
        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
        public int Ideal { get { return Ink.Wide(Text, Font) + S(28) + (Mark == null ? 0 : S(18)); } }
        protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { over = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Ink.Fill(g, on ? Theme.Gold : over ? Ink.Grip : Theme.Btn, ClientRectangle);
            var room = new Rectangle(S(6), 0, Width - S(12), Height);
            if (Mark != null)
            {
                // The dark edge keeps a yellow mark visible on the yellow button.
                var at = new Rectangle(S(13), (Height - S(11)) / 2, S(11), S(11)); if (on) Ink.Fill(g, Theme.Back, Rectangle.Inflate(at, 1, 1));
                Ink.Fill(g, Mark.Value, at); room = Rectangle.FromLTRB(S(31), 0, Width - S(8), Height);
            }
            Ink.Write(g, Text, Font, room, on ? Color.Black : Theme.Text, Mark == null ? 0 : -1);
            if (Focused && ShowFocusCues) using (var p = new Pen(on ? Color.Black : Theme.Text)) g.DrawRectangle(p, 2, 2, Width - 5, Height - 5);
        }
    }

    const int Profit = 0, Xp = 1, Levels = 2, Hours = 3; // what the chart shows
    static readonly string[] Shows = { "Profit", "XP", "Levels", "Hours" };
    const int MeanDays = 7, MeanWeeks = 4;
    const double LongestHunt = 48;               // hours; more can only come from a number that was read wrong
    static readonly Color Card = ColorTranslator.FromHtml("#122C45"), Lit = ColorTranslator.FromHtml("#1B3B58"), Rule = ColorTranslator.FromHtml("#24435F");
    static readonly Color Guessed = ColorTranslator.FromHtml("#5B7288"); // in a column: worked out for characters that were not read

    readonly HuntLog log;
    readonly Func<int, int> S;
    readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
    readonly ToolTip tips = new ToolTip();
    readonly Choice[] buttons = new Choice[2], showButtons = new Choice[4], teamButtons = new Choice[1 + Limits.Teams], gameButtons = new Choice[1 + Limits.TeamSize]; // the first one of the last two is for all of them
    string[] names = new string[0], characters = new string[0]; Color[] colors = new Color[0]; int?[] levelNow = new int?[0];
    List<Period> days = new List<Period>(), weeks = new List<Period>(); // newest first
    List<Period> shown = new List<Period>();     // the ones of these with something in them for the chosen team or character
    List<Column> columns = new List<Column>();   // what each column of the chart is stacked from
    readonly List<KeyValuePair<Rectangle, string>> nameSpots = new List<KeyValuePair<Rectangle, string>>(); // names in the details, and the filter a click on them sets
    int pickTeam = -1, pickGame = -1;            // the chosen team and character, -1 for all
    int show = Profit, extra, noteLeft;          // extra: the height of a second row of buttons; noteLeft: where the first one ends
    int? chosen;                                 // the number of the day or week in the details, null until one is chosen
    int back, right;                             // how many newer columns are out of sight, and the number of the last one in sight
    int dense, cardHigh, cardScroll;             // how compact the details are, how high they are, and how far they are scrolled
    double? mean; bool meanAbout;                // the profit of an average day or week
    int version = -1, dragFrom = -1, dragStart; bool dragCard, dragged;
    DateTime today = DateTime.MinValue;
    string named = "", tip;
    bool weekly, any;

    public event Action FilterChanged;

    public SummaryPage(HuntLog log, Func<int, int> scale)
    {
        this.log = log; S = scale;
        BackColor = Theme.Back; DoubleBuffered = true; ResizeRedraw = true;
        for (int i = 0; i < 2; i++)
        {
            bool pick = i == 1; buttons[i] = AddChoice(delegate { Weekly = pick; });
            buttons[i].Text = i == 0 ? "Days" : "Weeks"; Tell(buttons[i], i == 0 ? "One column for each day" : "One column for each week, Monday to Sunday");
        }
        for (int i = 0; i < teamButtons.Length; i++) { int team = i - 1; teamButtons[i] = AddChoice(delegate { Choose(team, -1); }); }
        for (int i = 0; i < gameButtons.Length; i++) { int who = i - 1; gameButtons[i] = AddChoice(delegate { Choose(Team, who < 0 ? -1 : Team * Limits.TeamSize + who); }); }
        string[] what = { "Profit after supplies", "XP of all characters together", "Levels gained by all characters together", "How long the teams hunted" };
        for (int i = 0; i < 4; i++) { int pick = i; showButtons[i] = AddChoice(delegate { show = pick; ShowChoice(); Invalidate(); }); showButtons[i].Text = Shows[i]; Tell(showButtons[i], what[i]); }
        teamButtons[0].Text = "All teams"; Tell(teamButtons[0], "All teams together"); gameButtons[0].Text = "All four";
        ShowChoice();
    }

    Choice AddChoice(EventHandler click) { var b = new Choice(S) { Font = Type(14, false) }; b.Click += click; Controls.Add(b); return b; }
    void Tell(Choice b, string what) { if (b.AccessibleName == what) return; b.AccessibleName = what; tips.SetToolTip(b, what); }
    Font Type(int px, bool strong) { Font f; int key = px * 2 + (strong ? 1 : 0); if (!fonts.TryGetValue(key, out f)) fonts[key] = f = Ink.Make(S, px, strong); return f; }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { tips.Dispose(); foreach (var f in fonts.Values) f.Dispose(); fonts.Clear(); }
    }

    // Weeks instead of days.
    public bool Weekly
    {
        get { return weekly; }
        set { if (weekly == value) return; weekly = value; back = 0; chosen = null; cardScroll = 0; ShowChoice(); Measure(); Invalidate(); }
    }
    // What is shown: "" for all teams, "team 0" for the characters of the first team, "game 3" for the fourth character. Anything
    // else means all teams.
    public string Filter
    {
        get { return pickGame >= 0 ? "game " + pickGame : pickTeam >= 0 ? "team " + pickTeam : ""; }
        set
        {
            string[] p = (value ?? "").Split(' '); int n;
            if (p.Length != 2 || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out n)) n = -1;
            if (n >= 0 && p[0] == "team" && n < Limits.Teams) Choose(n, -1); else if (n >= 0 && p[0] == "game" && n < Limits.Games) Choose(n / Limits.TeamSize, n); else Choose(-1, -1);
        }
    }

    // The team whose characters are shown, or -1 for all teams. A single team has nothing beside it to compare with.
    int Team { get { return pickTeam < 0 && names.Length == 1 ? 0 : pickTeam; } }

    void Choose(int team, int game)
    {
        if (names.Length > 0 && team >= names.Length) team = game = -1; // not in use
        if (team == pickTeam && game == pickGame) return;
        pickTeam = team; pickGame = game; back = 0; cardScroll = 0;
        if (names.Length > 0)
        {
            ShowPicked(); if (!WholeOf(shown[Picked]).Hunted) { chosen = null; Fold(); } // that day has nothing to tell about these
            Reveal();
        }
        if (FilterChanged != null) FilterChanged();
    }

    void ShowChoice() { for (int i = 0; i < 2; i++) buttons[i].On = (i == 1) == weekly; for (int i = 0; i < 4; i++) showButtons[i].On = i == show; }

    // The columns and buttons for what is chosen.
    void ShowPicked()
    {
        columns = new List<Column>(); int team = Team;
        if (team < 0) for (int i = 0; i < names.Length; i++) columns.Add(new Column { Team = i, Name = names[i], Color = OverviewPage.TeamColor(i) });
        else for (int i = team * Limits.TeamSize; i < (team + 1) * Limits.TeamSize; i++) if (pickGame < 0 || pickGame == i) columns.Add(new Column { Team = team, Game = i, Name = characters[i], Color = colors[i] });
        for (int i = 1; i <= Math.Min(names.Length, Limits.Teams); i++) { teamButtons[i].Text = names[i - 1]; teamButtons[i].Mark = OverviewPage.TeamColor(i - 1); Tell(teamButtons[i], "The four characters of " + names[i - 1]); }
        for (int i = 0; i < teamButtons.Length; i++) teamButtons[i].On = i - 1 == team;
        if (team >= 0)
        {
            Tell(gameButtons[0], "The four characters of " + names[team]);
            for (int i = 1; i < gameButtons.Length; i++) { int game = team * Limits.TeamSize + i - 1; gameButtons[i].Text = characters[game]; gameButtons[i].Mark = colors[game]; Tell(gameButtons[i], "Only " + characters[game]); gameButtons[i].Invalidate(); }
            for (int i = 0; i < gameButtons.Length; i++) gameButtons[i].On = i == 0 ? pickGame < 0 : pickGame == team * Limits.TeamSize + i - 1;
        }
        Arrange(); Measure(); Invalidate();
    }

    // The buttons side by side. In a narrow window the characters go in a second row.
    void Arrange()
    {
        int end = Width - S(20), apart = S(18); bool teams = any && names.Length > 1, games = any && Team >= 0;
        var first = new List<Choice>(); if (teams) for (int i = 0; i <= Math.Min(names.Length, Limits.Teams); i++) first.Add(teamButtons[i]);
        var second = new List<Choice>(); if (games) second.AddRange(gameButtons);
        int x = Place(new List<Choice>(buttons), S(20), S(14), end) + apart, wide = 0;
        foreach (var b in first) wide += b.Ideal + S(4); if (teams) wide += apart; foreach (var b in second) wide += b.Ideal + S(4);
        bool two = games && x + wide > end; extra = two ? S(36) : 0;
        x = Place(first, x, S(14), end) + (teams ? apart : 0); noteLeft = x;
        if (two) Place(second, S(20), S(50), end); else if (games) noteLeft = Place(second, x, S(14), end) + apart;
        Rectangle chart = Chart; wide = 0; foreach (var b in showButtons) wide += b.Ideal + S(4);
        Place(new List<Choice>(showButtons), chart.Right - S(18) - wide, chart.Y + S(16), chart.Right);
        foreach (var b in buttons) b.Visible = any;
        foreach (var b in showButtons) b.Visible = any;
        foreach (var b in teamButtons) b.Visible = first.Contains(b);
        foreach (var b in gameButtons) b.Visible = second.Contains(b);
    }

    // Returns the right end. When there is too little room, the longest names are cut.
    int Place(List<Choice> all, int x, int y, int end)
    {
        int[] wide = all.ConvertAll<int>(delegate(Choice b) { return b.Ideal; }).ToArray(); int cap = 0, sum; foreach (int w in wide) cap = Math.Max(cap, w);
        do { sum = 0; foreach (int w in wide) sum += Math.Min(w, cap) + S(4); } while (x + sum > end + S(4) && --cap > S(40));
        for (int i = 0; i < wide.Length; i++) { int w = Math.Min(wide[i], cap); all[i].Bounds = new Rectangle(x, y, w, S(30)); x += w + S(4); }
        return x;
    }
    // ---- Adding up ----

    // Cheap to call often: it only looks again when something was read, on a new day, or when a name, colour or level is another one.
    public void Present(string[] teamNames, CharacterView[] views)
    {
        var who = new string[teamNames.Length * Limits.TeamSize]; var ink = new Color[who.Length]; var level = new int?[who.Length];
        for (int i = 0; i < who.Length; i++) { who[i] = "Character " + (i % Limits.TeamSize + 1); ink[i] = Theme.Gold; }
        foreach (var c in views ?? new CharacterView[0]) if (c != null && c.Index >= 0 && c.Index < who.Length) { if (!string.IsNullOrEmpty(c.Name)) who[c.Index] = c.Name; ink[c.Index] = c.Color; level[c.Index] = c.Level; }
        string all = string.Join("|", teamNames) + "\n" + string.Join("|", who); for (int i = 0; i < ink.Length; i++) all += "|" + ink[i].ToArgb() + "|" + level[i];
        DateTime now = DateTime.Now.Date;
        if (version == log.Version && today == now && named == all) return;
        version = log.Version; today = now; named = all; names = (string[])teamNames.Clone(); characters = who; colors = ink; levelNow = level;
        bool gone = pickTeam >= names.Length; if (gone) { pickTeam = pickGame = -1; back = 0; }
        Find();
        if (gone && FilterChanged != null) FilterChanged();
    }

    static int DayOf(DateTime t) { return (int)(t.Ticks / TimeSpan.TicksPerDay); }

    // By the game's own numbers, or else between the first and the last reading.
    static double HoursOf(HuntRun r)
    {
        double seen = Math.Max(0, (HuntLog.Seconds(r.End) - HuntLog.Seconds(r.Start)) / 3600.0);
        if (r.TotalXp == null || r.TotalXp < 0 || !(r.XpHour > 0)) return seen;
        double hours = r.TotalXp.Value / r.XpHour.Value;
        return hours <= Math.Max(LongestHunt, seen * 1.5) ? hours : seen;
    }

    void Find()
    {
        int last = DayOf(today), teams = names.Length; var found = new Dictionary<int, Period>();
        found[last] = new Period(last, teams); any = false;
        IList<HuntRun> runs = log.Runs;          // the one that began last comes first
        var hunts = new List<TeamHunt>[teams]; var alone = new List<HuntRun>[teams * Limits.TeamSize];
        for (int i = 0; i < teams; i++) hunts[i] = new List<TeamHunt>();
        for (int i = 0; i < alone.Length; i++) alone[i] = new List<HuntRun>();
        double longest = 0; foreach (var r in runs) longest = Math.Max(longest, (r.End - r.Start).TotalMinutes);
        double reach = Math.Max(10, longest * 0.05); // minutes; hunts that began further apart are never the same one
        foreach (var r in runs)
        {
            if (r.Index < 0 || r.Index >= alone.Length) continue; // a team that was turned off
            alone[r.Index].Add(r);
            List<TeamHunt> list = hunts[r.Index / Limits.TeamSize]; TeamHunt hunt = null; int from = list.Count;
            while (from > 0 && (list[from - 1].Start - r.Start).TotalMinutes <= reach) from--;
            for (int i = from; i < list.Count && hunt == null; i++) if (list[i].Takes(r)) hunt = list[i];
            if (hunt == null) list.Add(hunt = new TeamHunt());
            hunt.Add(r);
        }
        for (int team = 0; team < teams; team++) foreach (var h in hunts[team]) AddHunt(h, team, alone, found, last);

        // Levels, oldest first: each one counts from the one before it, also when that was in an earlier day.
        var levels = new int?[alone.Length];
        for (int i = runs.Count - 1; i >= 0; i--)
        {
            HuntRun r = runs[i]; if (r.Index < 0 || r.Index >= alone.Length || r.Level == null) continue;
            bool first = levels[r.Index] == null;
            Reached(found, levels, r.Index, r.Start, r.FirstLevel);
            // Two equal levels in the very first hunt can be a single reading, which says nothing about how many were gained.
            if (!first || r.FirstLevel != r.Level) Reached(found, levels, r.Index, r.End > r.Start ? r.End.AddSeconds(-1) : r.End, r.Level);
        }

        for (int i = 0; i < levels.Length; i++) levelNow[i] = levelNow[i] ?? levels[i];

        days = new List<Period>(found.Values); days.Sort(delegate(Period a, Period b) { return b.Number.CompareTo(a.Number); });
        weeks = new List<Period>();
        foreach (var d in days)
        {
            if (weeks.Count == 0 || weeks[weeks.Count - 1].Number != d.Number / 7) weeks.Add(new Period(d.Number / 7, teams));
            weeks[weeks.Count - 1].Add(d);
        }
        ShowPicked();
    }

    static void Reached(Dictionary<int, Period> found, int?[] levels, int index, DateTime at, int? level)
    {
        Period day; if (level == null || !found.TryGetValue(DayOf(at), out day)) return;
        int?[] gain = day.Teams[index / Limits.TeamSize].Gain; int who = index % Limits.TeamSize;
        if (levels[index] != null) { gain[who] = (gain[who] ?? 0) + level - levels[index]; day.Characters[index].Gain[0] = gain[who]; }
        levels[index] = level;
    }

    void AddHunt(TeamHunt h, int team, List<HuntRun>[] alone, Dictionary<int, Period> found, int last)
    {
        // Members that were not read count like the others. But one that was in another hunt meanwhile, for example because it began
        // again after a break, is counted there.
        int absent = 0, profits = 0, xps = 0, events = 0, n = h.Runs.Count;
        for (int i = team * Limits.TeamSize; i < (team + 1) * Limits.TeamSize; i++) if (!h.Has(i) && !Elsewhere(alone[i], h)) absent++;
        foreach (var r in h.Runs) { if (r.ProfitHour != null) profits++; if (r.TotalXp != null) xps++; if (r.Event) events++; }
        double forProfit = profits == 0 ? 0 : (n + absent) / (double)profits, forXp = xps == 0 ? 0 : (n + absent) / (double)xps / Limits.TeamSize, forHours = (n + absent) / (double)n / Limits.TeamSize;
        foreach (var r in h.Runs)
        {
            double hours = HoursOf(r); long from = HuntLog.Seconds(r.Start), to = HuntLog.Seconds(r.End);
            // First seen long after it began: the game knows how long it went on.
            if (hours * 3600 > (to - from) * 1.15 + 60) from = to - (long)(hours * 3600);
            DateTime day = r.Start.AddSeconds(from - HuntLog.Seconds(r.Start)).Date;
            for (; to == from || HuntLog.Seconds(day) < to; day = day.AddDays(1))
            {
                double part = to == from ? 1 : (Math.Min(to, HuntLog.Seconds(day.AddDays(1))) - Math.Max(from, HuntLog.Seconds(day))) / (double)(to - from);
                int no = DayOf(day);
                if (part > 0 && no <= last)      // later than today only after the PC's clock was wrong
                {
                    Period p; if (!found.TryGetValue(no, out p)) found[no] = p = new Period(no, names.Length);
                    Part t = p.Teams[team]; t.Hunted = any = true; t.Event |= events > 0; t.About |= profits < n + absent; t.XpAbout |= xps < n + absent;
                    t.Hours += hours * part * forHours;
                    if (r.ProfitHour != null) t.Profit = (t.Profit ?? 0) + r.ProfitHour * hours * part * forProfit;
                    if (r.TotalXp != null) t.Xp = (t.Xp ?? 0) + r.TotalXp * part * forXp;
                    // The character itself, just as it was read.
                    Part c = p.Characters[r.Index]; c.Hunted = true; c.Event |= events > 0; c.About |= r.ProfitHour == null; c.XpAbout |= r.TotalXp == null; c.Hours += hours * part;
                    if (r.ProfitHour != null) c.Profit = (c.Profit ?? 0) + r.ProfitHour * hours * part;
                    if (r.TotalXp != null) c.Xp = (c.Xp ?? 0) + r.TotalXp * part;
                }
                if (to == from) break;
            }
        }
    }

    // Whether this character was in another hunt for at least half of the time. Its runs are given newest first.
    static bool Elsewhere(List<HuntRun> own, TeamHunt h)
    {
        int a = 0, b = own.Count; while (a < b) { int m = (a + b) / 2; if (own[m].Start > h.End) a = m + 1; else b = m; }
        for (; a < own.Count && own[a].End >= h.Start; a++)
        {
            HuntRun r = own[a]; double both = ((r.End < h.End ? r.End : h.End) - (r.Start > h.Start ? r.Start : h.Start)).TotalSeconds;
            if (both > 0 && both * 2 >= Math.Min((r.End - r.Start).TotalSeconds, (h.End - h.Start).TotalSeconds)) return true;
        }
        return false;
    }

    // Everything that is chosen together: all teams, one team, or one character. XP is per character, as in the teams.
    Part WholeOf(Period p)
    {
        if (pickGame >= 0) return p.Characters[pickGame];
        if (Team >= 0) return p.Teams[Team];
        int n = 0; foreach (var t in p.Teams) if (t.Hunted) n += Limits.TeamSize;
        var all = new Part(n); n = 0;
        foreach (var t in p.Teams)
        {
            if (!t.Hunted) continue;
            all.Hunted = true; all.Event |= t.Event; all.Hours += t.Hours; all.About |= t.About || t.Profit == null; all.XpAbout |= t.XpAbout || t.Xp == null;
            if (t.Profit != null) all.Profit = (all.Profit ?? 0) + t.Profit;
            if (t.Xp != null) all.Xp = (all.Xp ?? 0) + t.Xp;
            foreach (int? g in t.Gain) all.Gain[n++] = g;
        }
        return all;
    }

    // The number a part has in the chart. XP is that of all its characters together.
    static double? ValueOf(Part t, int what, bool one)
    {
        if (!t.Hunted) return null;
        return what == Profit ? t.Profit : what == Xp ? t.Xp * (one ? 1 : Limits.TeamSize) : what == Levels ? (t.Known == 0 ? (double?)null : t.Levels) : t.Hours;
    }

    // What a column is stacked from. For a team there is also a piece for characters that were not read, so that it is as high as the
    // number above it says. Four characters hunt at the same time, so their hours are not stacked.
    List<KeyValuePair<Color, double>> Pieces(Period p)
    {
        var all = new List<KeyValuePair<Color, double>>(); double sum = 0; bool four = Team >= 0 && pickGame < 0;
        if (four && show == Hours) { if (p.Teams[Team].Hunted) all.Add(new KeyValuePair<Color, double>(OverviewPage.TeamColor(Team), p.Teams[Team].Hours)); return all; }
        foreach (var c in columns) { double v = ValueOf(c.Of(p), show, c.Game >= 0) ?? 0; sum += v; if (v != 0) all.Add(new KeyValuePair<Color, double>(c.Color, v)); }
        if (!four || show == Levels) return all;
        double rest = (ValueOf(p.Teams[Team], show, false) ?? 0) - sum; if (Math.Abs(rest) >= 1) all.Add(new KeyValuePair<Color, double>(Guessed, rest));
        return all;
    }

    // Which columns there are, and what an average one earned. The newest is not over, so it does not count for that.
    void Measure()
    {
        List<Period> all = weekly ? weeks : days; if (all.Count == 0) return; int now = all[0].Number;
        shown = Team < 0 ? all : all.FindAll(delegate(Period p) { return p.Number == now || (pickGame < 0 ? p.Teams[Team] : p.Characters[pickGame]).Hunted; });
        double sum = 0; int n = 0; meanAbout = false;
        foreach (var p in shown)
        {
            if (p.Number == now) continue; Part t = WholeOf(p); if (t.Profit == null) continue;
            sum += t.Profit.Value; meanAbout |= t.About; if (++n == (weekly ? MeanWeeks : MeanDays)) break;
        }
        mean = n == 0 ? (double?)null : sum / n;
        if (back > 0) { int at = shown.FindIndex(delegate(Period p) { return p.Number == right; }); if (at >= 0) back = at; } // a new day came in: the same ones stay in sight
        ScrollTo(back); Fold();
    }

    // The place of the chosen day in "shown". Without a choice, or when that day has nothing for this team or character, it is the
    // newest one with hunts: early in the day "Today" has nothing to tell yet.
    int Picked
    {
        get
        {
            int at = chosen == null ? -1 : shown.FindIndex(delegate(Period p) { return p.Number == chosen; });
            return at >= 0 ? at : Math.Max(0, shown.FindIndex(delegate(Period p) { return WholeOf(p).Hunted; }));
        }
    }

    void Pick(int at)
    {
        if (at < 0 || at >= shown.Count) return;
        chosen = shown[at].Number; cardScroll = 0; Fold(); Reveal(); Invalidate();
    }

    void Reveal() { int at = Picked; if (at < back) ScrollTo(at); else if (at >= back + Fit) ScrollTo(at - Fit + 1); }

    // ---- Where it all is ----

    int Upper { get { return S(58) + extra; } }
    int CardWide { get { return Math.Max(S(330), Math.Min(S(440), Width * 34 / 100)); } }
    Rectangle Details { get { return new Rectangle(Width - S(20) - CardWide, Upper, CardWide, Math.Max(1, Height - Upper - S(16))); } }
    Rectangle Chart { get { return new Rectangle(S(20), Upper, Math.Max(1, Width - S(56) - CardWide), Math.Max(1, Height - Upper - S(16))); } }
    // The columns with their names.
    Rectangle Plot { get { Rectangle c = Chart; return Rectangle.FromLTRB(c.X + S(16), c.Y + S(60), Math.Max(c.X + S(17), c.Right - S(16)), Math.Max(c.Y + S(61), c.Bottom - S(26))); } }

    int Fit { get { return Math.Max(1, Plot.Width / S(weekly ? 112 : 106)); } }  // how many columns there is room for
    int Slot { get { int n = Math.Min(Fit, Math.Max(1, shown.Count)), wide = Plot.Width / n; return shown.Count > Fit ? wide : Math.Min(wide, S(132)); } }
    Rectangle SlotOf(int at) { Rectangle p = Plot; int n = Math.Min(Fit, shown.Count); return new Rectangle(p.X + (n - 1 - (at - back)) * Slot, p.Y, Slot, p.Height); }

    void ScrollTo(int to)
    {
        to = Math.Max(0, Math.Min(to, shown.Count - Fit)); if (to != back) { back = to; Invalidate(); }
        if (back < shown.Count) right = shown[back].Number;
    }
    void ScrollCard(int to) { to = Math.Max(0, Math.Min(to, cardHigh - Details.Height)); if (to != cardScroll) { cardScroll = to; Fold(); Invalidate(); } }

    // The details in the largest size that fits. When even the smallest does not, they can be scrolled.
    void Fold()
    {
        if (!any || shown.Count == 0) return; int room = Details.Height;
        for (dense = 0; ; dense++) { cardHigh = DrawDetails(null, 0); if (cardHigh <= room || dense == 3) break; }
        cardScroll = Math.Max(0, Math.Min(cardScroll, cardHigh - room)); DrawDetails(null, Details.Y - cardScroll); // where the names are
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (log == null) return; Arrange(); ScrollTo(back); Fold(); }

    Rectangle Thumb()
    {
        if (!any || shown.Count <= Fit) return Rectangle.Empty;
        Rectangle p = Plot; int wide = Math.Max(S(40), (int)((long)p.Width * Fit / shown.Count));
        return new Rectangle(p.Right - wide - (int)((long)(p.Width - wide) * back / (shown.Count - Fit)), p.Bottom + S(10), wide, S(6));
    }
    Rectangle CardThumb()
    {
        Rectangle c = Details; if (!any || cardHigh <= c.Height) return Rectangle.Empty;
        int tall = Math.Max(S(28), (int)((long)c.Height * c.Height / cardHigh));
        return new Rectangle(c.Right - S(8), c.Y + (int)((long)(c.Height - tall) * cardScroll / (cardHigh - c.Height)), S(5), tall);
    }

    // The place in "shown" of the column there, or -1.
    int ColumnAt(Point at)
    {
        if (!any || !Plot.Contains(at)) return -1;
        for (int i = back; i < Math.Min(shown.Count, back + Fit); i++) if (SlotOf(i).Contains(at)) return i;
        return -1;
    }

    string NameAt(Point at) { if (any && Details.Contains(at)) foreach (var s in nameSpots) if (s.Key.Contains(at)) return s.Value; return null; }

    // ---- How it is written ----

    static string Money(double? v, bool about) { return v == null ? Say.Nothing : (about ? "~" : "") + Say.Short(v, false); }
    static Color Tone(double? v) { return v == null ? Theme.Dim : v < 0 ? Ink.Warn : Theme.Text; }

    // "18 lvls, 4.8m exp", with "(3 of 4)" when the levels of some are not known, and without levels when none are.
    static string Gained(Part t, bool one)
    {
        double? xp = ValueOf(t, Xp, one); int known = t.Known, n = t.Levels; string s = "";
        if (known > 0) s = n + (Math.Abs(n) == 1 ? " lvl" : " lvls") + (known < t.Gain.Length ? " (" + known + " of " + t.Gain.Length + ")" : "");
        return xp == null ? (s == "" ? Say.Nothing : s) : (s == "" ? "" : s + ", ") + Money(xp, t.XpAbout) + " exp";
    }

    // "6 h 3 min"
    static string Length(double hours)
    {
        int minutes = (int)Math.Round(hours * 60), h = minutes / 60, m = minutes % 60;
        return minutes < 1 ? "under 1 min" : h == 0 ? m + " min" : m == 0 ? h + " h" : h + " h " + m + " min";
    }

    // The name below a column and the date below that. For an older week the dates are the name.
    string NameOf(int no, out string under)
    {
        CultureInfo en = CultureInfo.InvariantCulture; var from = new DateTime((weekly ? no * 7L : no) * TimeSpan.TicksPerDay);
        if (!weekly)
        {
            int ago = DayOf(today) - no; under = from.ToString(from.Year == today.Year ? "d MMM" : "d MMM yyyy", en);
            return ago == 0 ? "Today" : ago == 1 ? "Yesterday" : from.ToString("dddd", en);
        }
        DateTime to = from.AddDays(6); int past = DayOf(today) / 7 - no;
        string range = from.ToString(from.Month == to.Month ? "%d" : "d MMM", en) + " \u2013 " + to.ToString("d MMM", en);
        if (past < 2) { under = range; return past == 0 ? "This week" : "Last week"; }
        under = to.Year != today.Year ? to.ToString("yyyy", en) : ""; return range;
    }

    // In the first of these fonts that fits, or else cut in the last one.
    static void Write(Graphics g, string s, Rectangle r, Color c, int side, params Font[] fonts)
    {
        Font f = fonts[fonts.Length - 1]; foreach (var one in fonts) if (Ink.Wide(s, one) <= r.Width) { f = one; break; }
        Ink.Write(g, s, f, r, c, side);
    }

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < S(500) || Height < S(200)) return; // while the window is being minimized
        Graphics g = e.Graphics; var page = new Rectangle(S(2), S(2), Width - S(4), Height - S(4));
        Ink.Fill(g, Theme.Bar, page);
        if (!any) { Ink.Write(g, "No hunts yet. After the first load, each day appears here.", Type(18, true), new Rectangle(S(20), Height / 2 - S(16), Width - S(40), S(32)), Theme.Text, 0); return; }

        // The details first: when they are scrolled, what sticks out of the card is covered again.
        Rectangle card = Details; Ink.Fill(g, Card, card); DrawDetails(g, card.Y - cardScroll);
        Ink.Fill(g, Theme.Bar, Rectangle.FromLTRB(card.X, page.Y, card.Right, card.Y)); Ink.Fill(g, Theme.Back, new Rectangle(card.X, 0, card.Width, page.Y)); Ink.Fill(g, Theme.Bar, Rectangle.FromLTRB(card.X, card.Bottom, card.Right, page.Bottom)); Ink.Fill(g, Theme.Back, Rectangle.FromLTRB(card.X, page.Bottom, card.Right, Height));
        Rectangle thumb = CardThumb(); if (!thumb.IsEmpty) Ink.Fill(g, dragFrom >= 0 && dragCard ? Theme.Dim : Ink.Grip, thumb);

        const string note = "Profit is after supplies";
        if (Ink.Wide(note, Type(14, false)) <= card.Right - noteLeft) Ink.Write(g, note, Type(14, false), new Rectangle(noteLeft, S(14), card.Right - noteLeft, S(30)), Theme.Dim, 1);

        Rectangle chart = Chart; Ink.Fill(g, Card, chart);
        Write(g, Shows[show] + (weekly ? " per week" : " per day"), Rectangle.FromLTRB(chart.X + S(22), chart.Y + S(14), showButtons[0].Left - S(8), chart.Y + S(48)), Theme.Text, -1, Type(20, true), Type(17, true), Type(14, true));
        DrawColumns(g);
        thumb = Thumb(); if (!thumb.IsEmpty) { Ink.Fill(g, Theme.Bar, new Rectangle(Plot.X, thumb.Y, Plot.Width, thumb.Height)); Ink.Fill(g, dragFrom >= 0 && !dragCard ? Theme.Dim : Ink.Grip, thumb); }
    }

    void DrawColumns(Graphics g)
    {
        int last = Math.Min(shown.Count, back + Fit), picked = Picked; double low = 0, high = 0; bool marks = false, one = pickGame >= 0;
        // The scale of the columns in sight, so that a single huge day long ago does not make all others flat.
        for (int i = back; i < last; i++)
        {
            double down = 0, up = 0; foreach (var v in Pieces(shown[i])) if (v.Value < 0) down += v.Value; else up += v.Value;
            low = Math.Min(low, down); high = Math.Max(high, up); marks |= show == Xp && WholeOf(shown[i]).Event;
        }
        Rectangle plot = Plot; int top = plot.Y + S(marks ? 56 : 38), foot = plot.Bottom - S(62), room = Math.Max(1, foot - top);
        double each = high - low <= 0 ? 0 : room / (high - low); int zero = high - low <= 0 ? foot : top + (int)Math.Round(high * each);
        // The same size for all of them: the largest in which every one fits.
        var sums = new string[last - back]; var titles = new string[last - back]; var dates = new string[last - back]; int space = Slot - S(4);
        for (int i = back; i < last; i++)
        {
            Part whole = WholeOf(shown[i]); double? sum = ValueOf(whole, show, one); titles[i - back] = NameOf(shown[i].Number, out dates[i - back]);
            sums[i - back] = sum == null ? Say.Nothing : show == Levels ? sum.Value.ToString("0", CultureInfo.InvariantCulture) : show == Hours ? HoursAbove(sum.Value, space) : Money(sum, show == Profit ? whole.About : whole.XpAbout);
        }
        Font forSums = Largest(sums, space, Type(20, true), Type(17, true), Type(14, true)), forTitles = Largest(titles, space, Type(16, false), Type(14, false), Type(12, false)), forDates = Largest(dates, space, Type(14, false), Type(12, false));
        for (int i = back; i < last; i++) if (i == picked) Ink.Fill(g, Lit, Rectangle.Inflate(SlotOf(i), -S(6), 0));
        if (low < 0) Ink.Fill(g, Guessed, new Rectangle(plot.X, zero, Slot * (last - back), 1));
        for (int i = back; i < last; i++)
        {
            Rectangle slot = SlotOf(i); int wide = slot.Width * 70 / 100, x = slot.X + (slot.Width - wide) / 2, peak = zero; double up = 0, down = 0;
            foreach (var piece in Pieces(shown[i]))
            {
                double v = piece.Value, from = v > 0 ? up : down, to = from + v; if (v > 0) up = to; else down = to;
                int a = zero - (int)Math.Round(Math.Max(from, to) * each), b = zero - (int)Math.Round(Math.Min(from, to) * each);
                if (b - a > S(2) + 2 && from != 0) { if (v > 0) b -= S(2); else a += S(2); } // a thin line between two pieces
                if (b - a < 2) { if (v > 0) a = b - 2; else b = a + 2; }
                Ink.Fill(g, piece.Key, Rectangle.FromLTRB(x, a, x + wide, b)); peak = Math.Min(peak, a);
            }
            Part whole = WholeOf(shown[i]); double? sum = ValueOf(whole, show, one); var line = new Rectangle(slot.X + S(2), peak - S(34), slot.Width - S(4), S(30));
            Ink.Write(g, sums[i - back], forSums, line, Tone(sum), 0);
            if (show == Xp && whole.Event) Ink.Write(g, "2x XP", Type(14, false), new Rectangle(line.X, line.Y - S(16), line.Width, S(20)), Theme.Gold, 0);
            Ink.Write(g, titles[i - back], forTitles, new Rectangle(slot.X + S(2), foot + S(12), space, S(24)), Theme.Text, 0);
            Ink.Write(g, dates[i - back], forDates, new Rectangle(slot.X + S(2), foot + S(35), space, S(20)), Theme.Dim, 0);
        }
    }

    static Font Largest(string[] all, int room, params Font[] fonts)
    {
        foreach (var f in fonts) if (Array.TrueForAll(all, delegate(string s) { return Ink.Wide(s, f) <= room; })) return f;
        return fonts[fonts.Length - 1];
    }

    // Whole hours for a week, or when the minutes do not fit.
    string HoursAbove(double hours, int room)
    {
        string s = Length(hours); return hours < 24 && Ink.Wide(s, Type(17, true)) <= room ? s : Say.Format(hours, hours < 10 ? "0.#" : "0") + " h";
    }

    // The details of the chosen day, from "top" down. Returns their height. Without "g" it only works out that and where the names are.
    int DrawDetails(Graphics g, int top)
    {
        int d = dense; Func<int, int, int, int, int> of = delegate(int a, int b, int c, int e) { return d == 0 ? a : d == 1 ? b : d == 2 ? c : e; };
        Period p = shown[Picked]; Part whole = WholeOf(p); bool one = pickGame >= 0; Rectangle card = Details; string under, name = NameOf(p.Number, out under);
        int pad = S(of(24, 20, 18, 16)), x = card.X + pad, wide = card.Width - 2 * pad, y = top + S(of(18, 14, 11, 8)), high, above = S(of(12, 9, 6, 4));
        Font text = Type(of(16, 15, 14, 13), false), number = Type(of(17, 16, 14, 13), false), sum = Type(of(18, 17, 15, 14), true), head = Type(of(18, 17, 15, 14), true), least = Type(12, false);
        nameSpots.Clear();

        // "Monday 28 Dec", "Today, 30 Dec", "21 - 27 Dec"
        bool said = weekly || DayOf(today) - p.Number < 2; high = S(of(34, 30, 26, 22));
        if (g != null) Write(g, under == "" ? name : name + (said ? ", " : " ") + under, new Rectangle(x, y, wide, high), Theme.Text, -1, Type(of(22, 20, 18, 16), true), Type(16, true), Type(13, true));
        y += high; high = S(of(30, 26, 22, 19));
        string who = one ? characters[pickGame] : Team >= 0 ? names[Team] : "All teams together", level = one && levelNow[pickGame] != null ? "Level " + levelNow[pickGame] + " now" : "";
        if (g != null) DrawName(g, who, one ? colors[pickGame] : Team >= 0 ? OverviewPage.TeamColor(Team) : (Color?)null, new Rectangle(x, y, wide, high), Type(of(16, 15, 14, 13), false), Theme.Dim, whole.Event, level);
        y += high;
        if (!whole.Hunted)
        {
            high = S(of(40, 34, 28, 24)); if (g != null) Ink.Write(g, "No hunts yet.", head, new Rectangle(x, y, wide, high), Theme.Text, -1);
            y += high;
        }
        else
        {
            // The profit large, with its label beside it.
            high = S(of(54, 44, 36, 30)); Font big = Type(of(40, 32, 26, 22), true); string profit = Money(whole.Profit, whole.About);
            if (g != null)
            {
                int used = Math.Min(wide, Ink.Wide(profit, big) + S(10)); Ink.Write(g, profit, big, new Rectangle(x, y, wide, high), Tone(whole.Profit), -1);
                Write(g, "profit after supplies", new Rectangle(x + used, y + S(of(9, 6, 4, 2)), wide - used, high - S(of(9, 6, 4, 2))), Theme.Dim, 1, text, least);
            }
            y += high; high = S(of(27, 23, 20, 17));
            DrawFact(g, "Levels gained", Gained(whole, one), Theme.Text, new Rectangle(x, y, wide, high), text, number); y += high;
            DrawFact(g, "Hunted total time", Length(whole.Hours), Theme.Text, new Rectangle(x, y, wide, high), text, number); y += high;
            if (!one) foreach (var c in columns)
            {
                Part t = c.Of(p); bool single = c.Game >= 0;
                y += above; if (g != null) Ink.Fill(g, Rule, new Rectangle(x, y, wide, 1)); y += above;
                var row = new Rectangle(x, y, wide, S(of(30, 26, 22, 19)));
                if (g != null) DrawName(g, c.Name, c.Color, row, head, Theme.Text, t.Event, t.Hunted ? "" : single && p.Teams[c.Team].Hunted ? "not read" : "no hunts");
                nameSpots.Add(new KeyValuePair<Rectangle, string>(new Rectangle(x, y, Math.Min(wide, Ink.Wide(c.Name, head) + S(18)), row.Height), c.Filter)); y += row.Height;
                if (!t.Hunted) continue;
                DrawFact(g, "Levels gained", Gained(t, single), Theme.Text, new Rectangle(x, y, wide, high), text, number); y += high;
                DrawFact(g, "Profit after supplies", Money(t.Profit, t.About), Tone(t.Profit), new Rectangle(x, y, wide, high), text, sum); y += high;
                DrawFact(g, "Hunted total time", Length(t.Hours), Theme.Text, new Rectangle(x, y, wide, high), text, number); y += high;
            }
        }
        high = S(of(24, 21, 18, 16)); Font last = Type(of(15, 14, 13, 12), false); y += above;
        if (mean != null || shown.Count > 1) { if (g != null) Ink.Fill(g, Rule, new Rectangle(x, y, wide, 1)); y += above; }
        if (mean != null) { if (g != null) Write(g, "Average " + (weekly ? "week" : "day") + ": " + Money(mean, meanAbout) + " profit", new Rectangle(x, y, wide, high), Theme.Dim, -1, last, least); y += high; }
        if (shown.Count > 1) { if (g != null) Write(g, "Click another " + (weekly ? "week" : "day") + " to see it here.", new Rectangle(x, y, wide, high), Theme.Dim, -1, last, least); y += high; }
        return y + S(of(12, 10, 8, 6)) - top;
    }

    // A name with its colour, "2x XP" behind it, and something on the right.
    void DrawName(Graphics g, string name, Color? mark, Rectangle r, Font f, Color ink, bool twice, string right)
    {
        Font small = Type(Math.Max(12, dense == 0 ? 14 : 13), false); int end = r.Right; const string xp = "2x XP";
        if (right != "") { int w = Ink.Wide(right, small); Ink.Write(g, right, small, new Rectangle(end - w, r.Y, w, r.Height), Theme.Dim, 1); end -= w + S(10); }
        if (mark != null) { int a = S(11); Ink.Fill(g, mark.Value, new Rectangle(r.X, r.Y + (r.Height - a) / 2 + S(1), a, a)); r.X += S(18); }
        int beside = twice ? Ink.Wide(xp, small) : 0, wide = Math.Min(Ink.Wide(name, f), end - r.X - (twice ? beside + S(10) : 0));
        Ink.Write(g, name, f, new Rectangle(r.X, r.Y, wide, r.Height), ink, -1);
        if (twice) Ink.Write(g, xp, small, new Rectangle(r.X + wide + S(10), r.Y, beside, r.Height), Theme.Gold, -1);
    }

    void DrawFact(Graphics g, string label, string value, Color ink, Rectangle r, Font text, Font number)
    {
        if (g == null) return; int used = Ink.Wide(label, text) + S(8);
        Ink.Write(g, label, text, r, Theme.Dim, -1); Write(g, value, new Rectangle(r.X + used, r.Y, r.Width - used, r.Height), ink, 1, number, Type(14, false), Type(13, false), Type(12, false));
    }

    // ---- Mouse and keys ----

    // Explains the marks under the mouse, and shows what can be clicked.
    void Explain(Point at)
    {
        int column = ColumnAt(at); string name = NameAt(at), say = null;
        Cursor = column >= 0 || name != null ? Cursors.Hand : Cursors.Default;
        if (name != null) say = name.StartsWith("team") ? "Click for its four characters" : "Click for only this character";
        else if (column >= 0 || any && Details.Contains(at))
        {
            Part t = WholeOf(shown[column >= 0 ? column : Picked]); var lines = new List<string>(); string time = weekly ? "week" : "day"; bool one = pickGame >= 0;
            bool about = column < 0 ? t.About || t.XpAbout : show == Profit ? t.About : show == Xp && t.XpAbout;
            if (about) lines.Add(one ? "~  Not everything was read of its hunts, so something is missing here." : "~  Not all characters were read, so this is worked out from the others." + (Team >= 0 && column >= 0 ? " That is the grey part." : ""));
            if (t.Event && (column < 0 || show == Xp)) lines.Add("2x XP  Double XP event: do not compare this XP with other " + time + "s.");
            if (t.Known > 0 && t.Known < t.Gain.Length && (column < 0 || show == Levels)) lines.Add("Levels are known for " + t.Known + " of " + t.Gain.Length + " characters.");
            if (lines.Count > 0) say = string.Join("\n", lines.ToArray());
        }
        if (say != tip) { tip = say; tips.SetToolTip(this, say); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e); if (e.Button != MouseButtons.Left || dragged) return;
        int column = ColumnAt(e.Location); string name = NameAt(e.Location);
        if (column >= 0) { Pick(column); showButtons[show].Focus(); } // then the arrow keys work as well
        else if (name != null) Filter = name;
        Explain(e.Location);
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Explain(new Point(-1, -1)); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFrom < 0) { Explain(e.Location); return; }
        if (dragCard) { int room = Details.Height - CardThumb().Height; if (room > 0) ScrollCard(dragStart + (int)((long)(e.Y - dragFrom) * (cardHigh - Details.Height) / room)); }
        else { int room = Plot.Width - Thumb().Width; if (room > 0) ScrollTo(dragStart - (int)Math.Round((double)(e.X - dragFrom) * (shown.Count - Fit) / room)); }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); dragged = false; if (e.Button != MouseButtons.Left) return;
        Rectangle t = Thumb(), c = CardThumb();
        if (!t.IsEmpty && Rectangle.Inflate(t, 0, S(6)).Contains(e.Location)) { dragCard = false; dragFrom = e.X; dragStart = back; dragged = true; Invalidate(); }
        else if (!c.IsEmpty && Rectangle.Inflate(c, S(6), 0).Contains(e.Location)) { dragCard = true; dragFrom = e.Y; dragStart = cardScroll; dragged = true; Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (dragFrom >= 0) { dragFrom = -1; Invalidate(); } }
    // Another window can take the mouse in the middle of a drag; the button-up then never arrives here.
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (dragFrom >= 0 && !Capture) { dragFrom = -1; Invalidate(); } }

    // Up is back in time, as the older days are on the left. Over details that do not fit, it scrolls those.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e); if (!any) return;
        if (Details.Contains(e.Location)) ScrollCard(cardScroll - Math.Sign(e.Delta) * S(60)); else ScrollTo(back + Math.Sign(e.Delta));
        Explain(e.Location);
    }

    // Only while a button of this page has the keyboard, so never while playing.
    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        if (any && (key == Keys.Left || key == Keys.Right)) { Pick(Picked + (key == Keys.Left ? 1 : -1)); return true; }
        return base.ProcessCmdKey(ref m, key);
    }
}
