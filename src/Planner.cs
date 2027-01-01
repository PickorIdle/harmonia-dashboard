// The planner page: how much hunting time each character has left, and when it has 4, 6 and 8 hours again.
// A team that hunts counts from the end of its hunt, as it was loaded for the overview. A team at home counts from the moment the
// user pressed "Record hunting time left", or from the town as seen in an open game. The page never touches a game window itself.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

// What the user filled in for a team and what came out of it. Times in UTC, hunting time in minutes.
public class TeamPlan
{
    public string Start = "", Stop = "";     // as typed
    public bool On, Started;                 // Started: a hunt begins at From. Otherwise the one that was going on just ends.
    public DateTime Made, From, End;
    public double[] Left = new double[Limits.TeamSize];              // of each one at the end
    public DateTime[] BaseFrom = new DateTime[Limits.TeamSize];      // what it was worked out from: see HuntPlan.Stand
    public double[] BaseLeft = new double[Limits.TeamSize]; public bool[] BaseHunt = new bool[Limits.TeamSize];

    public bool Whole { get { return Start != null && Stop != null && Left != null && BaseFrom != null && BaseLeft != null && BaseHunt != null && Left.Length == Limits.TeamSize && BaseFrom.Length == Limits.TeamSize && BaseLeft.Length == Limits.TeamSize && BaseHunt.Length == Limits.TeamSize; } }
}

// Saved by the dashboard with its other settings.
public class PlannerSettings
{
    public double[] TeamBed = new double[Limits.Teams]; // how much faster each team rests in its beds, in percent; filled in under Settings
    public int[] Recorded = Fill(null);                // hunting time left when it was recorded, in minutes; -1: never
    public DateTime[] RecordedAt = new DateTime[Limits.Games];   // and when that was, in UTC

    public TeamPlan[] Plans = new TeamPlan[0];                   // one for each team

    static int[] Fill(int[] saved)
    {
        var all = new int[Limits.Games];
        for (int i = 0; i < all.Length; i++) all[i] = saved == null || i >= saved.Length ? -1 : saved[i];
        return all;
    }

    // A settings file can be from before some of this existed.
    public void Repair()
    {
        var bed = new double[Limits.Teams];
        for (int i = 0; i < bed.Length; i++) bed[i] = TeamBed == null || i >= TeamBed.Length || TeamBed[i] < 0 || TeamBed[i] > 100 ? 0 : TeamBed[i];
        TeamBed = bed; Recorded = Fill(Recorded);
        var at = new DateTime[Limits.Games];
        for (int i = 0; i < at.Length && RecordedAt != null && i < RecordedAt.Length; i++) at[i] = RecordedAt[i].ToUniversalTime();
        RecordedAt = at;
        var plans = new TeamPlan[Limits.Teams];
        for (int i = 0; i < plans.Length; i++) plans[i] = Plans != null && i < Plans.Length && Plans[i] != null && Plans[i].Whole ? Plans[i] : new TeamPlan();
        Plans = plans;
    }

    // The bed bonus of one game's character as a fraction, such as 0.2.
    public double Bed(int game) { return TeamBed[game / Limits.TeamSize] / 100; }
}

// The arithmetic. Nothing here looks at the clock or the screen: the current time is always passed in.
public static class HuntPlan
{
    public enum State { Unknown, Hunting, Resting }

    // Rules of the game, with Premium: 8 hours at most, and 8 hours of rest give 6. A bed makes the rest faster.
    public const double Max = 480;
    public static double Rate(double bed) { return 0.75 * (1 + bed); }

    // What is known about one character at this moment.
    public class Standing
    {
        public State State;
        public double? Left;             // hunting time in hand, in minutes; null when not known
        public DateTime? Ends;           // when the current hunt ends, or when the last one ended
        public DateTime? ReadAt;         // when the game was last read
        public bool InTown;              // seen in town, so it is certainly resting
    }

    public static double AfterRest(double left, double minutes, double bed)
    {
        return left >= Max ? left : Math.Min(Max, left + Math.Max(0, minutes) * Rate(bed)); // bought time can be above the maximum
    }

    // Minutes in bed until there is this much hunting time.
    public static double MinutesTo(double target, double left, double bed) { return Math.Max(0, (target - left) / Rate(bed)); }
    public static double MinutesToFull(double left, double bed) { return MinutesTo(Max, left, bed); }

    public static DateTime ToLocal(DateTime utc, TimeZoneInfo zone)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    }

    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        // A time from DateTime.Now still knows which of two equal clock times it is.
        if (local.Kind == DateTimeKind.Utc) return local;
        if (local.Kind == DateTimeKind.Local && zone.Equals(TimeZoneInfo.Local)) return local.ToUniversalTime();
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // In spring one hour does not exist: use the moment the clock jumps. In autumn one hour comes twice: use the first.
        for (int i = 0; i < 180 && zone.IsInvalidTime(local); i++) local = local.AddMinutes(1);
        TimeSpan offset = zone.GetUtcOffset(local);
        if (zone.IsAmbiguousTime(local)) foreach (var o in zone.GetAmbiguousTimeOffsets(local)) if (o > offset) offset = o;
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    public static Standing Look(CharacterView v, double bed, DateTime now, TimeZoneInfo zone)
    {
        var s = new Standing { State = State.Unknown };
        if (v == null) return s;
        if (v.InTown)
        {
            // Before anything else: the numbers of the last hunt are still there, but that hunt is over.
            s.State = State.Resting; s.InTown = true;
            s.ReadAt = v.StoredAt == null ? now : ToUtc(v.StoredAt.Value, zone);
            if (v.StoredMinutes != null) s.Left = AfterRest(v.StoredMinutes.Value, (now - s.ReadAt.Value).TotalMinutes, bed);
            return s;
        }
        if (v.HuntLost) return s;            // it may be in town already
        DateTime? ends = v.EndsAt;
        if (v.Hunt != null)
        {
            s.ReadAt = ToUtc(v.Hunt.At, zone);
            if (ends == null && v.Hunt.MinutesLeft != null) ends = v.Hunt.At.AddMinutes(v.Hunt.MinutesLeft.Value);
        }
        if (ends != null)
        {
            // The end was made by adding minutes to the clock time of the reading, so take the difference in minutes
            // and add it to the real moment. Otherwise it is an hour wrong when the clocks change in between.
            DateTime counted = v.Hunt != null ? v.Hunt.At : ToLocal(now, zone);
            s.Ends = (s.ReadAt ?? now).AddTicks(ends.Value.Ticks - counted.Ticks);
        }
        if (s.Ends != null && s.Ends > now) { s.State = State.Hunting; s.Left = (s.Ends.Value - now).TotalMinutes; return s; }
        if (!v.Open) return s;
        // A hunt seen after the time should have run out means more time was found or bought, and we do not know how much.
        if (v.Hunt != null && v.Hunt.Hunting && (s.Ends == null || s.ReadAt > s.Ends.Value.AddMinutes(2))) return s;
        if (s.Ends == null) return s;        // nothing was seen: it could be hunting or resting
        // The time ran out, so it should be resting since then. An estimate: nobody has looked at the town.
        s.State = State.Resting; s.Left = AfterRest(0, (now - s.Ends.Value).TotalMinutes, bed);
        return s;
    }

    // ---- Start and stop, as filled in by the user ----

    // Where one character stands: it rests from From on with Left minutes in hand. Hunt: until then it hunts.
    public class Stand
    {
        public DateTime From; public double Left; public bool Hunt;
        public double At(DateTime t, double bed) { double m = (t - From).TotalMinutes; return m >= 0 ? AfterRest(Left, m, bed) : Hunt ? Left - m : Left; }
    }

    public class Answer { public DateTime From, End; public bool Started; public double[] Left; public string Trouble, Note; }

    // 15:20, 7:30, 07.30, 730 or 7. Null when it is not a time.
    public static TimeSpan? Clock(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^\s*(\d{1,2})(?:[:., ]?(\d{2}))?\s*$"); if (!m.Success) return null;
        int h = int.Parse(m.Groups[1].Value), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0; if (h == 24 && min == 0) h = 0;
        return h > 23 || min > 59 ? (TimeSpan?)null : new TimeSpan(h, min, 0);
    }

    public static DateTime Next(TimeSpan t, DateTime after) { DateTime d = after.Date + t; return d < after ? d.AddDays(1) : d; }
    static DateTime Last(TimeSpan t, DateTime before) { DateTime d = before.Date + t; return d > before ? d.AddDays(-1) : d; }

    // The day of a time. No hunt lasts longer than 8 hours, so one from before that is meant for the next time. So is one from before the
    // last reading, because the reading knows better.
    public static DateTime Day(TimeSpan t, DateTime now, DateTime known)
    {
        DateTime past = Last(t, now); return (now - past).TotalMinutes <= Max && past >= known.AddMinutes(-2) ? past : Next(t, now);
    }

    // b: the four of a team. known: the last reading. began: when the hunt of that reading began, or null.
    public static Answer Work(Stand[] b, double bed, TimeSpan? start, TimeSpan? stop, DateTime now, DateTime known, DateTime? began)
    {
        var a = new Answer(); DateTime over = b[0].From; bool hunt = b[0].Hunt;
        // Its own start, filled in for a hunt that was loaded meanwhile: then there is nothing to start.
        bool same = start != null && hunt && over > now && began != null && Math.Abs((Last(start.Value, now) - began.Value).TotalMinutes) <= 20;
        DateTime? s = start == null || same ? (DateTime?)null : Day(start.Value, now, known), e = stop == null ? (DateTime?)null : Day(stop.Value, now, known);
        if (s == null)
        {
            if (!hunt) { a.Trouble = "is not hunting, as far as the planner knows. Fill in Start as well."; return a; }
            if (e != null && e > over) a.Note = "runs out at {0}, before the stop at " + Say.Time(e.Value) + ".";
            a.End = e == null || e > over ? over : e.Value; a.From = began ?? now; a.Left = Array.ConvertAll(b, delegate(Stand x) { return x.At(a.End, bed); });
            return a;
        }
        if (e != null && hunt && e < over && e < s)
        {
            // First the stop of the hunt that is going on, and after the rest the next start.
            DateTime at = e.Value; b = Array.ConvertAll(b, delegate(Stand x) { return new Stand { From = at, Left = x.At(at, bed) }; }); e = null;
        }
        else if (e != null) e = Next(stop.Value, s.Value.AddMinutes(1));
        a.Started = true; a.From = s.Value; double[] has = Array.ConvertAll(b, delegate(Stand x) { return x.At(a.From, bed); });
        double least = double.MaxValue; foreach (double h in has) least = Math.Min(least, h);
        a.End = a.From.AddMinutes(least);    // it ends for all when the first one runs out
        if (e != null && e < a.End) a.End = e.Value; else if (e != null && (e.Value - a.From).TotalMinutes <= Max + 60) a.Note = "runs out at {0}, before the stop at " + Say.Time(e.Value) + ".";
        a.Left = Array.ConvertAll(has, delegate(double h) { return Math.Max(0, h - (a.End - a.From).TotalMinutes); });
        return a;
    }

    // 48 min, 2 h 05 min, 8 h
    public static string Span(double minutes)
    {
        int m = (int)Math.Round(minutes, MidpointRounding.AwayFromZero);
        if (m < 60) return m + " min";
        return m / 60 + " h" + (m % 60 == 0 ? "" : " " + (m % 60).ToString("00") + " min");
    }
}

public class PlannerPage : Panel
{
    public event Action RecordPressed;
    public event Action<int> CharacterClicked, TeamClicked;  // update this one, or its whole team
    public event Action Noted;                               // something was calculated: the settings have to be saved
    public Func<int, string> Doing = delegate { return null; }; // what is happening to a character right now, or null

    const string RecordText = "Record hunting time left";
    const string HowTo = "Click a name to update it. Calculate changes nothing in the game.";
    const int NowStart = 1, NowStop = 2, Calc = 3;
    static readonly int[] Targets = { 240, 360, 480 };
    static readonly string[] Heads = { "Character", "Hunting time left", "Counted from", "To 4 h", "To 6 h", "To 8 h (full)" };
    static readonly double[] Shares = { 18, 22, 15, 15, 15, 15 };

    // One line of the table, as text. Main and Note have one entry for each column.
    class Line
    {
        public int Game;                     // the character, or for a team its number
        public bool Team, Front, Known, Working;
        public Color Color;
        public string Message = "";
        public string[] Main = { "", "", "", "", "", "" }, Note = { "", "", "", "", "", "" };
        public bool[] Ready = new bool[6];
        public double Part;                  // hunting time left, 0 to 1
        public HuntPlan.Stand Stand;         // what a calculation can start from, or null
        public bool Planned;                 // a team that shows what was calculated
        public string Key { get { return Working + "|" + Team + "|" + Front + "|" + Known + "|" + Color.ToArgb() + "|" + Message + "|" + string.Join("|", Main) + "|" + string.Join("|", Note) + "|" + string.Join("|", Ready) + "|" + Part + "|" + Planned; } }
    }

    readonly PlannerSettings settings;
    readonly Func<int, int> S;
    readonly Font small, normal, strong, big;
    readonly Button record;
    readonly ToolTip tips = new ToolTip();
    readonly string[] problems = new string[Limits.Games];   // why a game could not be recorded the last time
    readonly List<Line> lines = new List<Line>();
    string status = "", shown = "";
    readonly List<Rectangle> places = new List<Rectangle>(); // where each line was drawn
    int hot = -1;
    class Knob { public Rectangle At; public int Row, Kind; }     // Row: the team, or for all teams the number after the last
    readonly List<Knob> knobs = new List<Knob>(); Knob over;
    readonly TextBox[,] boxes = new TextBox[Limits.Teams + 1, 2]; // start and stop
    readonly Rectangle[] strips = new Rectangle[Limits.Teams + 1];
    readonly HuntPlan.Stand[] stands = new HuntPlan.Stand[Limits.Games]; readonly DateTime[] knownAt = new DateTime[Limits.Teams]; readonly DateTime?[] began = new DateTime?[Limits.Teams];
    string[] called = new string[0], teamsCalled = new string[0]; int teams;
    bool busy;

    public PlannerPage(PlannerSettings s, Func<int, int> scale)
    {
        settings = s ?? new PlannerSettings(); settings.Repair(); S = scale;
        BackColor = Theme.Back; DoubleBuffered = true; ResizeRedraw = true;
        small = Ink.Make(S, 12, false); normal = Ink.Make(S, 13, false); strong = Ink.Make(S, 14, true); big = Ink.Make(S, 16, true);
        record = Theme.MakeButton(RecordText, "Reads the hunting time left of the open games of the team in front, once", tips, delegate { if (!busy && RecordPressed != null) RecordPressed(); });
        record.AutoSize = false; record.Size = new Size(S(210), S(32)); record.Location = new Point(S(10), S(10));
        record.BackColor = Theme.Gold; record.ForeColor = Color.Black;
        record.Visible = false;              // a click on a character does it better; the button only tells what goes on
        Controls.Add(record);
        for (int r = 0; r <= Limits.Teams; r++) for (int k = 0; k < 2; k++)
        {
            int row = r; TeamPlan p = r < Limits.Teams ? settings.Plans[r] : null;
            var b = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Back, ForeColor = Theme.Text, Font = normal, TextAlign = HorizontalAlignment.Center, MaxLength = 5, Visible = false, Text = p == null ? "" : k == 0 ? p.Start : p.Stop, AccessibleName = (r < Limits.Teams ? "Team " + (r + 1) : "All teams") + (k == 0 ? " start" : " stop") };
            b.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Calculate(row); } };
            tips.SetToolTip(b, k == 0 ? "When the team is sent out, for example 15:20. Leave it empty for a hunt that is going on." : "When the hunt is stopped, for example 01:00. Leave it empty to hunt until the time runs out.");
            boxes[r, k] = b; Controls.Add(b);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { tips.Dispose(); small.Dispose(); normal.Dispose(); strong.Dispose(); big.Dispose(); }
    }

    // ---- What the dashboard tells ----

    public void Begin() { busy = true; record.Text = "Reading..."; status = ""; Invalidate(); }

    public void Done(string text) { busy = false; record.Text = RecordText; status = text; shown = ""; Invalidate(); }

    // minutes: null when the time could not be read; the time recorded before stays.
    public void Take(int game, int? minutes, string problem)
    {
        problems[game] = minutes == null ? problem : null;
        if (minutes == null) return;
        settings.Recorded[game] = minutes.Value; settings.RecordedAt[game] = DateTime.UtcNow;
    }

    // Shows all teams. Cheap to call often: it only draws when something a person can see is different.
    // live: how the open games are now. kept: what was loaded last.
    public void Present(CharacterView[] views, CharacterView[] kept, string[] teamNames, int front)
    {
        DateTime now = DateTime.Now; called = Array.ConvertAll(views, delegate(CharacterView v) { return v.Name; }); teamsCalled = teamNames; teams = views.Length / Limits.TeamSize;
        lines.Clear();
        for (int t = 0; t * Limits.TeamSize < views.Length; t++)
        {
            var head = new Line { Team = true, Game = t, Front = t == front, Known = true };
            head.Main[0] = t < teamNames.Length ? teamNames[t] : "Team " + (t + 1);
            head.Note[0] = "bed +" + Say.Format(settings.TeamBed[t], "0.#") + "%"; TeamPlan plan = settings.Plans[t]; Known(t, kept); head.Planned = Counts(t); Forget(t, now);
            lines.Add(head);
            var last = new DateTime[Targets.Length]; int known = 0, size = Math.Min(views.Length, (t + 1) * Limits.TeamSize) - t * Limits.TeamSize;
            var party = new Party(t, kept, views, settings, now); DateTime? home = Home(party, views, kept);
            bool hunting = home == null && !party.InTown && (party.Again || party.End > now);
            DateTime? end = head.Planned ? plan.End.ToLocalTime() : party.End; bool goes = head.Planned ? end > now : hunting;
            if (head.Planned) head.Main[2] = Course(plan, now); else if (hunting) head.Main[2] = party.Again ? "Hunting again" : "Hunting until " + Say.Clock(party.End.Value, now);
            for (int i = t * Limits.TeamSize; i < t * Limits.TeamSize + size; i++)
            {
                Line l = One(views[i], kept[i], party, home, hunting, now, head.Planned ? new DateTime[Targets.Length] : last); stands[i] = l.Known ? l.Stand : null;
                if (head.Planned) l = AsPlanned(views[i], plan, now, last); lines.Add(l); if (l.Known) known++;
                string doing = Doing(i); l.Game = i;
                if (doing != null) { l.Working = true; l.Note[0] = doing; }
            }
            string who = known == size ? "all" : known + " of " + size;
            // At home only a whole team has an answer. A hunt also ends for those that were not loaded, so there the others count.
            for (int k = 0; known > 0 && (known == size || goes) && k < Targets.Length; k++)
                head.Main[3 + k] = goes && last[k] <= end ? who + " after the hunt" : last[k] <= now ? who + " ready" : who + " at " + Say.Clock(last[k], now);
        }
        // After a calculation the question is how long it still takes.
        foreach (Line l in lines) if (l.Planned) { DateTime full = Full(l.Game); l.Main[5] = full <= now ? "all full" : "all at " + Say.Clock(full, now) + ", in " + HuntPlan.Span(Math.Ceiling((full - now).TotalMinutes)); }
        var key = new StringBuilder(); foreach (Line l in lines) key.Append(l.Key).Append('\n');
        if (key.ToString() == shown) return;
        shown = key.ToString(); Arrange(); Invalidate();
    }

    // ---- Start, stop, Calculate ----

    // When the team was read last, and when the hunt began that was read.
    void Known(int team, CharacterView[] kept)
    {
        DateTime at = DateTime.MinValue; began[team] = null;
        for (int i = team * Limits.TeamSize; i < Math.Min(kept.Length, (team + 1) * Limits.TeamSize); i++)
        {
            CharacterView c = kept[i];
            if (settings.Recorded[i] >= 0 && RecordedAt(i) > at) at = RecordedAt(i);
            if (c.InTown && c.StoredAt != null && c.StoredAt > at) at = c.StoredAt.Value;
            if (c.Hunt == null) continue;
            if (c.Hunt.At > at) at = c.Hunt.At;
            if (began[team] == null && !c.InTown && HuntNow.Age(c.Hunt) > 0) began[team] = c.Hunt.At.AddMinutes(-HuntNow.Age(c.Hunt));
        }
        knownAt[team] = at;
    }

    // A calculation counts until something newer was read: that is what the game itself said.
    bool Counts(int team) { TeamPlan p = settings.Plans[team]; return p.On && knownAt[team] <= p.Made.ToLocalTime(); }

    // Old times leave the boxes by themselves, unless something else was typed meanwhile.
    void Forget(int team, DateTime now)
    {
        TeamPlan p = settings.Plans[team]; if (p.Start == "" && p.Stop == "") return;
        DateTime end = p.End.ToLocalTime(); if (Counts(team) ? (now - end).TotalHours < 16 : end > now) return;
        if (boxes[team, 0].Text != p.Start || boxes[team, 1].Text != p.Stop || boxes[team, 0].Focused || boxes[team, 1].Focused) return;
        p.Start = p.Stop = boxes[team, 0].Text = boxes[team, 1].Text = "";
    }

    static string Course(TeamPlan p, DateTime now)
    {
        DateTime from = p.From.ToLocalTime(), end = p.End.ToLocalTime();
        return p.Started && from > now ? "Hunt " + Say.Clock(from, now) + " to " + Say.Clock(end, now) : (end > now ? "Hunting until " : "Hunt over ") + Say.Clock(end, now);
    }

    DateTime Full(int team)
    {
        TeamPlan p = settings.Plans[team]; DateTime end = p.End.ToLocalTime(), full = end;
        for (int i = 0; i < Limits.TeamSize; i++) { DateTime one = end.AddMinutes(HuntPlan.MinutesToFull(p.Left[i], settings.Bed(team * Limits.TeamSize + i))); if (one > full) full = one; }
        return full;
    }

    Line AsPlanned(CharacterView c, TeamPlan p, DateTime now, DateTime[] last)
    {
        double left = p.Left[c.Index % Limits.TeamSize]; DateTime from = p.From.ToLocalTime(), end = p.End.ToLocalTime();
        var l = new Line { Color = c.Color, Known = true }; l.Main[0] = c.Name; l.Note[0] = c.Open ? "" : "not open"; l.Main[2] = Course(p, now);
        bool waits = p.Started && from > now, goes = end > now; double has = left + (goes ? (end - (waits ? from : now)).TotalMinutes : 0);
        l.Part = Math.Min(1, has / HuntPlan.Max); l.Main[1] = HuntPlan.Span(has) + (waits ? " at " + Say.Clock(from, now) : "");
        l.Note[2] = !goes ? "if in bed since then" : left < 1 ? "nothing left then" : HuntPlan.Span(left) + " left then";
        Count(l, end, left, settings.Bed(c.Index), goes, false, now, last); return l;
    }

    // row: a team, or all of them.
    void Calculate(int row)
    {
        if (busy) return;
        if (row == Limits.Teams && (boxes[row, 0].Text.Trim() != "" || boxes[row, 1].Text.Trim() != "")) for (int t = 0; t < teams; t++) for (int k = 0; k < 2; k++) boxes[t, k].Text = boxes[row, k].Text;
        var says = new List<string>(); int filled = 0;
        for (int t = 0; t < teams; t++)
        {
            if (row != Limits.Teams && t != row) continue;
            string name = t < teamsCalled.Length ? teamsCalled[t] : "Team " + (t + 1), wrong = null; var times = new TimeSpan?[2];
            for (int k = 0; k < 2; k++)
            {
                string s = boxes[t, k].Text.Trim(); if (s == "") { boxes[t, k].Text = ""; continue; }
                times[k] = HuntPlan.Clock(s); if (times[k] == null) wrong = s; else boxes[t, k].Text = times[k].Value.ToString(@"hh\:mm");
            }
            if (wrong != null) { filled++; says.Add(name + ": \"" + wrong + "\" is not a time. Write it like 15:20."); continue; }
            TeamPlan p = settings.Plans[t];
            if (times[0] == null && times[1] == null) { if (p.On) { filled++; p.On = false; p.Start = p.Stop = ""; } continue; } // empty: back to what was loaded
            filled++; string text = Team(t, name, times[0], times[1], row != Limits.Teams); if (text != null) says.Add(text);
        }
        if (row == Limits.Teams) for (int k = 0; k < 2; k++) { TimeSpan? c = HuntPlan.Clock(boxes[row, k].Text); if (c != null) boxes[row, k].Text = c.Value.ToString(@"hh\:mm"); }
        status = filled == 0 ? "Fill in a start or a stop first, for example 15:20." : string.Join("  ", says);
        shown = ""; Invalidate(); if (Noted != null) Noted();
    }

    // Returns what to tell. all: also when everything is as expected.
    string Team(int t, string name, TimeSpan? start, TimeSpan? stop, bool all)
    {
        DateTime now = DateTime.Now; TeamPlan p = settings.Plans[t]; int first = t * Limits.TeamSize; double bed = settings.Bed(first);
        var b = new HuntPlan.Stand[Limits.TeamSize]; var missing = new List<string>(); DateTime? since = began[t];
        if (Counts(t))
        {
            // The same is worked out again with other times, unless what was calculated has happened: then it goes on from there.
            DateTime from = p.From.ToLocalTime(), end = p.End.ToLocalTime(); bool next = start != null && end <= now && HuntPlan.Day(start.Value, now, knownAt[t]) >= end;
            bool ends = start == null && p.Started && HuntPlan.Day(stop.Value, now, knownAt[t]) >= from && HuntPlan.Day(stop.Value, now, knownAt[t]) < end;
            for (int i = 0; i < b.Length; i++) b[i] = next || ends ? new HuntPlan.Stand { From = end, Left = p.Left[i], Hunt = ends } : new HuntPlan.Stand { From = p.BaseFrom[i].ToLocalTime(), Left = p.BaseLeft[i], Hunt = p.BaseHunt[i] };
            if (ends) since = from;
        }
        else for (int i = 0; i < b.Length; i++) { b[i] = stands[first + i]; if (b[i] == null) missing.Add(called[first + i]); }
        if (missing.Count > 0) return name + ": the hunting time of " + string.Join(", ", missing) + " is not known. Update first.";
        HuntPlan.Answer a = HuntPlan.Work(b, bed, start, stop, now, knownAt[t], since); if (a.Trouble != null) return name + " " + a.Trouble;
        p.On = true; p.Made = DateTime.UtcNow; p.Started = a.Started; p.From = a.From.ToUniversalTime(); p.End = a.End.ToUniversalTime(); p.Left = a.Left; p.Start = boxes[t, 0].Text; p.Stop = boxes[t, 1].Text;
        for (int i = 0; i < b.Length; i++) { p.BaseFrom[i] = b[i].From.ToUniversalTime(); p.BaseLeft[i] = b[i].Left; p.BaseHunt[i] = b[i].Hunt; }
        if (a.Note != null) return name + " " + string.Format(a.Note, Say.Clock(a.End, now));
        return null;
    }

    // Puts the boxes and buttons where the lines are.
    void Arrange()
    {
        knobs.Clear(); bool room = Width >= S(500) && Height >= S(250) && lines.Count > 0;
        for (int r = 0; r <= Limits.Teams; r++) strips[r] = Rectangle.Empty;
        if (room)
        {
            int[] edge; List<Rectangle> rows = Rows(out edge); int n = 0;
            foreach (Rectangle row in rows) { Line l = lines[n++]; if (l.Team) Strip(l.Game, edge[1], row, edge[3] - S(14) - edge[1] < S(330)); }
            if (Width >= S(860)) Strip(Limits.Teams, Width - S(12) - S(328), new Rectangle(0, S(4), Width, S(30)), false);
        }
        for (int r = 0; r <= Limits.Teams; r++) for (int k = 0; k < 2; k++) boxes[r, k].Visible = !strips[r].IsEmpty;
    }

    void Strip(int r, int x, Rectangle row, bool narrow)
    {
        int tall = Math.Min(S(24), row.Height - S(4)), y = row.Y + (row.Height - tall) / 2, from = x;
        for (int k = 0; k < 2; k++)
        {
            x += S(k == 0 ? 32 : 30); int high = boxes[r, k].PreferredHeight; boxes[r, k].Bounds = new Rectangle(x + S(2), y + (tall - high) / 2, S(42), high); x += S(46);
            if (!narrow) { knobs.Add(new Knob { At = new Rectangle(x + S(4), y, S(36), tall), Row = r, Kind = k == 0 ? NowStart : NowStop }); x += S(40); }
            x += S(10);
        }
        knobs.Add(new Knob { At = new Rectangle(x, y, S(74), tall), Row = r, Kind = Calc }); strips[r] = new Rectangle(from, y, x + S(74) - from, tall);
    }

    void DrawStrip(Graphics g, int r)
    {
        Rectangle a = strips[r]; if (a.IsEmpty) return;
        for (int k = 0; k < 2; k++)
        {
            Rectangle b = boxes[r, k].Bounds; var frame = new Rectangle(b.X - S(2), a.Y, S(46), a.Height); int wide = S(k == 0 ? 32 : 30);
            Ink.Write(g, k == 0 ? "Start" : "Stop", small, new Rectangle(frame.X - wide, a.Y, wide, a.Height), Theme.Dim, -1);
            Ink.Fill(g, Ink.Grip, frame); Ink.Fill(g, Theme.Back, Rectangle.Inflate(frame, -1, -1));
        }
        foreach (Knob k in knobs)
        {
            if (k.Row != r) continue; bool hover = over != null && over.Row == k.Row && over.Kind == k.Kind;
            Ink.Fill(g, k.Kind == Calc ? Theme.Gold : Ink.Grip, k.At); if (k.Kind != Calc && !hover) Ink.Fill(g, Theme.Bar, Rectangle.Inflate(k.At, -1, -1));
            Ink.Write(g, k.Kind == Calc ? "Calculate" : "Now", small, k.At, k.Kind == Calc ? Color.Black : Theme.Text, 0);
        }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (boxes[Limits.Teams, 1] != null) Arrange(); }

    // A recording that shows the time of the running hunt says nothing new: it goes down with it.
    bool OfHunt(CharacterView c)
    {
        DateTime? end = Party.OwnEnd(c);
        return end != null && Math.Abs((end.Value - RecordedAt(c.Index)).TotalMinutes - settings.Recorded[c.Index]) <= 3;
    }

    DateTime RecordedAt(int game) { return settings.RecordedAt[game].ToLocalTime(); }

    // When somebody of the team was recorded at home after its last known hunt: then that hunt is over for all of them. Or null.
    DateTime? Home(Party p, CharacterView[] views, CharacterView[] kept)
    {
        DateTime? first = null;
        for (int i = p.Team * Limits.TeamSize; i < Math.Min(views.Length, (p.Team + 1) * Limits.TeamSize); i++)
        {
            if (settings.Recorded[i] < 0 || p.Last != null && (RecordedAt(i) <= p.Last.Hunt.At || OfHunt(kept[i]))) continue;
            // An open game that shows a hunt after that: it went out again.
            foreach (var v in views) if (v.Index / Limits.TeamSize == p.Team && v.Open && !v.InTown && v.Hunt != null && v.Hunt.At > RecordedAt(i)) return null;
            if (first == null || RecordedAt(i) < first) first = RecordedAt(i);
        }
        return first;
    }

    // c: how the game is now. old: what was loaded last. home: see above.
    Line One(CharacterView c, CharacterView old, Party p, DateTime? home, bool hunting, DateTime now, DateTime[] last)
    {
        int recorded = settings.Recorded[c.Index]; string problem = problems[c.Index]; double bed = settings.Bed(c.Index);
        var l = new Line { Color = c.Color, Known = true };
        l.Main[0] = c.Name; l.Note[0] = problem ?? (c.Open ? "" : "not open");
        DateTime from, at = RecordedAt(c.Index); double left; bool seen, known = p.RestFrom(old, out from, out left, out seen);
        if (hunting)
        {
            if (known && !p.Again)
            {
                // Now it still has its own time, but the hunt ends for all when the first one runs out.
                DateTime own = Party.OwnEnd(old).Value; double has = Math.Max(0, (own - now).TotalMinutes);
                l.Stand = new HuntPlan.Stand { From = from, Left = left, Hunt = true }; l.Part = Math.Min(1, has / HuntPlan.Max); l.Main[1] = HuntPlan.Span(has);
                l.Main[2] = "Hunting until " + Say.Clock(from, now); l.Note[2] = left < 1 ? "nothing left then" : HuntPlan.Span(left) + " left then";
                Count(l, from, left, bed, true, false, now, last);
                return l;
            }
            l.Known = false;
            l.Message = p.Again ? "Hunting again since it was loaded. Click to update it." : p.Old(old) ? "Hunting with its team. Last loaded " + Say.Clock(old.Hunt.At, now) + ", in an earlier hunt. Click to update it." : "Hunting with its team, but not loaded yet. Click to update it.";
            return l;
        }
        // What was recorded before its last known hunt is used up by that hunt.
        bool mine = recorded >= 0 && (old.Hunt == null || at > old.Hunt.At) && (home != null || p.Last == null || !known) && (home == null || at >= home.Value) && !(p.Last != null && OfHunt(old) && home == null);
        if (mine && !(seen && from > at))
        {
            l.Stand = new HuntPlan.Stand { From = at, Left = recorded }; l.Part = Math.Min(1, recorded / HuntPlan.Max); l.Main[1] = HuntPlan.Span(recorded);
            l.Main[2] = "Recorded " + Say.Clock(at, now); l.Note[2] = Say.Age(at, now);
            Count(l, at, recorded, bed, false, true, now, last);
            return l;
        }
        if (known && !seen && home != null)
        {
            // Its team was recorded at home, but this one was not: at the latest it was home by then too.
            DateTime ends = Party.OwnEnd(old).Value; if (from > home.Value) { from = home.Value; left = Math.Max(0, (ends - from).TotalMinutes); }
        }
        if (!known) { l.Known = false; l.Message = problem ?? (p.Last != null && p.Old(old) ? "Last loaded " + Say.Clock(old.Hunt.At, now) + ", in an earlier hunt. Click to update it." : "Not known yet. Click to update it."); l.Note[0] = c.Open ? "" : "not open"; return l; }
        l.Stand = new HuntPlan.Stand { From = from, Left = left, Hunt = !seen && !p.InTown && home == null }; l.Part = Math.Min(1, left / HuntPlan.Max); l.Main[1] = HuntPlan.Span(left);
        l.Main[2] = (seen || p.InTown ? "In town " : "Hunt over ") + Say.Clock(from, now); l.Note[2] = seen ? Say.Age(from, now) : "if in bed since then";
        Count(l, from, left, bed, false, false, now, last);
        return l;
    }

    // When it has 4, 6 and 8 hours. later: the rest only begins when the hunt ends. up: whole minutes, rounded up, because a recorded time
    // is one too.
    static void Count(Line l, DateTime from, double left, double bed, bool later, bool up, DateTime now, DateTime[] last)
    {
        for (int k = 0; k < Targets.Length; k++)
        {
            double wait = HuntPlan.MinutesTo(Targets[k], left, bed);
            if (up) wait = Math.Ceiling(wait - 0.001);
            DateTime ready = from.AddMinutes(wait);
            if (ready > last[k]) last[k] = ready;
            if (wait <= 0) { l.Main[3 + k] = later ? "has it then" : "has it already"; continue; }
            l.Main[3 + k] = HuntPlan.Span(wait); l.Ready[3 + k] = ready <= now;
            l.Note[3 + k] = (ready <= now ? "ready since " : "ready at ") + Say.Clock(ready, now);
        }
    }
    // ---- Mouse ----

    Knob KnobAt(Point at) { return knobs.Find(delegate(Knob k) { return k.At.Contains(at); }); }

    // Around the boxes and buttons of a team nothing happens: a click that just misses them must not open its games.
    int LineAt(Point at) { foreach (Rectangle a in strips) if (!a.IsEmpty && Rectangle.Inflate(a, S(16), S(10)).Contains(at)) return -1; for (int i = 0; i < places.Count && i < lines.Count; i++) if (places[i].Contains(at)) return i; return -1; }

    void Heat(int now)
    {
        if (now == hot) return;
        hot = now; Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default; Invalidate();
        tips.SetToolTip(this, hot < 0 ? null : lines[hot].Team ? "Click to update all four of this team" : "Click to update this character");
    }

    void HeatKnob(Knob now)
    {
        if (now == over) return;
        over = now; Invalidate(); if (now == null) { hot = -2; Heat(-1); return; }
        hot = -1; Cursor = Cursors.Hand; tips.SetToolTip(this, now.Kind != Calc ? "Fills in the time it is now" : now.Row == Limits.Teams ? "Fills in these times for every team and calculates. Left empty, each team keeps its own times." : "Shows until when they hunt and when they are full again. With both boxes empty it goes back to what was loaded.");
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Knob k = KnobAt(e.Location); HeatKnob(k); if (k == null) Heat(LineAt(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); HeatKnob(null); Heat(-1); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        Knob k = e.Button == MouseButtons.Left ? KnobAt(e.Location) : null;
        if (k != null) { if (k.Kind == Calc) Calculate(k.Row); else boxes[k.Row, k.Kind == NowStart ? 0 : 1].Text = Say.Time(DateTime.Now); return; }
        int i = e.Button == MouseButtons.Left ? LineAt(e.Location) : -1;
        if (i < 0) return;
        Action<int> tell = lines[i].Team ? TeamClicked : CharacterClicked;
        if (tell != null) tell(lines[i].Game);
    }

    // ---- Drawing ----

    // Where the columns and the lines are.
    List<Rectangle> Rows(out int[] edge)
    {
        int top = S(38), head = S(44); var table = new Rectangle(S(2), top, Width - S(4), Height - top - S(2)); edge = new int[Heads.Length + 1]; double sum = 0, x = table.X + S(14);
        foreach (double s in Shares) sum += s;
        for (int i = 0; i < Heads.Length; i++) { edge[i] = (int)x; x += Shares[i] / sum * (table.Width - S(14)); }
        edge[Heads.Length] = table.Right; var rows = new List<Rectangle>();
        double units = 0; foreach (Line l in lines) units += l.Team ? 0.62 : 1;
        if (units == 0) return rows;
        double high = Math.Min(S(62), (table.Height - head) / units), y = table.Y + head;
        foreach (Line l in lines) { int from = (int)Math.Round(y); y += l.Team ? high * 0.62 : high; rows.Add(new Rectangle(table.X, from, table.Width, (int)Math.Round(y) - from)); }
        return rows;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < S(500) || Height < S(250)) return; // while the window is being minimized
        Graphics g = e.Graphics; int pad = S(10), top = S(38);
        var says = new Rectangle(S(16), S(4), (strips[Limits.Teams].IsEmpty ? Width - pad : strips[Limits.Teams].X - S(74)) - S(16), S(30));
        if (!strips[Limits.Teams].IsEmpty) { Ink.Write(g, "All teams", small, new Rectangle(strips[Limits.Teams].X - S(70), says.Y, S(60), says.Height), Theme.Dim, -1); DrawStrip(g, Limits.Teams); }
        Ink.Write(g, busy ? "Looking at the games. This takes a few seconds." : status != "" ? status : HowTo, normal, says, status != "" && !busy ? Theme.Gold : Theme.Dim, -1);

        var table = new Rectangle(S(2), top, Width - S(4), Height - top - S(2));
        Ink.Fill(g, Theme.Bar, table);
        int[] edge; List<Rectangle> rows = Rows(out edge); int gap = S(14);

        // What the time is counted from stands above the three columns it belongs to.
        Ink.Write(g, "Time in bed it needs, right after the hunt or the recording", small, new Rectangle(edge[3], table.Y + S(3), table.Right - edge[3] - gap, S(18)), Theme.Gold, -1);
        for (int i = 0; i < Heads.Length; i++) Ink.Write(g, Heads[i], small, new Rectangle(edge[i], table.Y + S(21), edge[i + 1] - edge[i] - gap, S(20)), Theme.Dim, -1);

        if (rows.Count == 0) return;
        bool two = rows.Count > 1 && rows[1].Height >= S(38); // room for two lines of text in a row
        places.Clear();
        foreach (Line l in lines)
        {
            Rectangle row = rows[places.Count];
            bool lit = places.Count == hot; places.Add(row);
            if (l.Team) DrawTeam(g, l, row, edge, gap, lit); else DrawOne(g, l, row, edge, gap, two, lit);
        }
    }

    void DrawTeam(Graphics g, Line l, Rectangle row, int[] edge, int gap, bool lit)
    {
        Ink.Fill(g, lit ? Ink.Grip : l.Front ? Theme.Btn : Ink.Hover, row);
        int name = Ink.Wide(l.Main[0], strong) + S(12); Ink.Write(g, l.Note[0], small, new Rectangle(edge[0] + name, row.Y, edge[1] - edge[0] - gap - name, row.Height), Theme.Dim, -1);
        DrawStrip(g, l.Game);
        for (int i = 0; i < Heads.Length; i++)
            if (i != 1 && (i != 2 || strips[l.Game].Right <= edge[2] - S(4))) Ink.Write(g, l.Main[i], i == 0 ? strong : normal, new Rectangle(edge[i], row.Y, edge[i + 1] - edge[i] - gap, row.Height), i == 0 ? (l.Front ? Theme.Gold : Theme.Text) : i == 5 && l.Planned ? Theme.Gold : Theme.Text, -1);
    }

    void DrawOne(Graphics g, Line l, Rectangle row, int[] edge, int gap, bool two, bool lit)
    {
        if (lit) Ink.Fill(g, Ink.Hover, row);
        Ink.Fill(g, Ink.Line, new Rectangle(row.X, row.Y, row.Width, 1));
        Ink.Fill(g, l.Color, new Rectangle(row.X, row.Y + 1, S(5), row.Height - 1));
        Ink.Write(g, l.Main[0], strong, Upper(row, edge[0], edge[1] - gap, two && l.Note[0] != ""), Theme.Text, -1);
        if (two) Ink.Write(g, l.Note[0], small, Lower(row, edge[0], edge[1] - gap), problemInk(l), -1);
        if (!l.Known) { Ink.Write(g, l.Message, normal, new Rectangle(edge[1], row.Y, row.Right - edge[1] - gap, row.Height), Theme.Dim, -1); return; }

        // The time left as a number and as a bar, with marks at 4 and 6 hours.
        Rectangle at = Upper(row, edge[1], edge[2] - gap, two);
        Ink.Write(g, l.Main[1], big, at, Theme.Text, -1);
        if (two)
        {
            Rectangle low = Lower(row, edge[1], edge[2] - gap); var bar = new Rectangle(low.X, low.Y + S(4), low.Width, S(6));
            Ink.Fill(g, Theme.Back, bar); Ink.Fill(g, l.Color, new Rectangle(bar.X, bar.Y, (int)(bar.Width * l.Part), bar.Height));
            foreach (int mark in new[] { 240, 360 }) Ink.Fill(g, Theme.Dim, new Rectangle(bar.X + bar.Width * mark / 480, bar.Y - S(2), 1, bar.Height + S(4)));
        }
        for (int i = 2; i < Heads.Length; i++)
        {
            bool there = i > 2 && l.Note[i] == "";
            string main = two || there ? l.Main[i] : l.Main[i] + (i == 2 ? "" : ", " + l.Note[i].Replace("ready ", ""));
            Ink.Write(g, main, there || i == 2 ? normal : strong, Upper(row, edge[i], edge[i + 1] - gap, two && !there), there ? Theme.Dim : l.Ready[i] ? Theme.Gold : Theme.Text, -1);
            if (two) Ink.Write(g, l.Note[i], small, Lower(row, edge[i], edge[i + 1] - gap), l.Ready[i] ? Theme.Gold : Theme.Dim, -1);
        }
    }

    static Color problemInk(Line l) { return l.Working ? Theme.Gold : l.Note[0] == "not open" ? Theme.Dim : Ink.Warn; }
    Rectangle Upper(Rectangle row, int left, int right, bool half) { return half ? new Rectangle(left, row.Y + row.Height / 2 - S(21), right - left, S(22)) : new Rectangle(left, row.Y, right - left, row.Height); }
    Rectangle Lower(Rectangle row, int left, int right) { return new Rectangle(left, row.Y + row.Height / 2 + S(2), right - left, S(17)); }
}
