// Teams of four games. One is on show, the others wait out of sight and are only read now and then.
// TeamSwitch: the buttons at the top that change teams and say how each team is doing.
// Curtain: a picture of the old team that fades away over the new one, so a change never flickers.
using System;
using System.Drawing;
using System.Windows.Forms;

static class Team
{
    // How a team is doing, in a few words. "now" is true when it is worth going there.
    public static string Text(CharacterView[] team, PlannerSettings p, DateTime at, DateTime? party, out bool now)
    {
        int open = 0, hunting = 0, town = 0, full = 0; DateTime? first = null, rested = null; bool unknown = false;
        now = false;
        foreach (CharacterView c in team)
        {
            if (!c.Open) continue;
            open++;
            if (c.InTown || c.Hunt != null && HuntNow.Finished(c, at))
            {
                town++;
                double? has = c.InTown ? (c.StoredMinutes == null || c.StoredAt == null ? (double?)null : HuntPlan.AfterRest(c.StoredMinutes.Value, (at - c.StoredAt.Value).TotalMinutes, p.Bed(c.Index))) : null;
                if (has == null) { unknown = true; continue; }
                double wait = HuntPlan.MinutesToFull(has.Value, p.Bed(c.Index));
                if (wait <= 0) full++;
                DateTime ready = at.AddMinutes(Math.Max(0, wait)); if (rested == null || ready > rested) rested = ready;
            }
            else if (c.Hunt != null && !c.HuntLost)
            {
                hunting++; DateTime? end = HuntNow.End(c);
                if (end != null && (first == null || end < first)) first = end;
            }
        }
        if (party > at && (first == null || party < first)) first = party; // the first who runs out takes everybody along
        if (open == 0) return "Not open";
        if (hunting > 0 && town > 0) { now = true; return hunting + " hunting, " + town + " home"; }
        if (hunting > 0) return first == null ? "Hunting" : "Hunting until " + Say.Clock(first.Value, at);
        if (town == 0) return "Open";
        if (full == town) { now = true; return "Fully rested"; }
        return unknown || rested == null ? "In town" : "Rested at " + Say.Clock(rested.Value, at);
    }
}

class TeamSwitch : Control
{
    readonly Func<int, int> S;
    readonly Font name, small;
    string[] names = { "Team 1" }, states = { "" };
    bool[] now = new bool[1]; int[] open = new int[1];   // how many games of each team are open
    int on, hot = -1;

    public event Action<int> Chosen;
    public event Action<int> Near;           // the mouse came to a team that is not on show: it may be asked for next

    public TeamSwitch(Func<int, int> scale)
    {
        S = scale; name = Ink.Make(S, 13, true); small = Ink.Make(S, 11, false);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        Text = "Teams"; BackColor = Theme.Bar; Cursor = Cursors.Hand; Margin = new Padding(0, S(1), S(12), 0);
        Fit();
    }

    bool CanAdd { get { return names.Length < Limits.Teams; } }
    void Fit() { var want = new Size(names.Length * S(139) + (CanAdd ? S(104) : 0) - S(3), S(34)); if (Size != want) Size = want; }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { name.Dispose(); small.Dispose(); }
        base.Dispose(disposing);
    }

    public void Present(string[] teamNames, int shown, string[] texts, bool[] attention, int[] games)
    {
        string before = on + string.Join("|", names) + string.Join("|", states) + string.Join("|", now) + string.Join("|", open);
        names = teamNames; states = texts; now = attention; on = shown; open = games;
        if (before == on + string.Join("|", names) + string.Join("|", states) + string.Join("|", now) + string.Join("|", open)) return;
        string all = ""; for (int i = 0; i < names.Length; i++) all += names[i] + ": " + open[i] + " open, " + states[i] + ". ";
        AccessibleName = all; Fit(); Invalidate();
    }

    // The last place, when there can be another team, is for adding one.
    int Places { get { return names.Length + (CanAdd ? 1 : 0); } }
    Rectangle Place(int i) { return new Rectangle(i * S(139), 0, i < names.Length ? S(136) : S(101), Height); }
    int At(Point p) { for (int i = 0; i < Places; i++) if (Place(i).Contains(p)) return i; return -1; }
    void Heat(int i) { if (hot == i) return; hot = i; Invalidate(); if (i >= 0 && i != on && i < names.Length && Near != null) Near(i); }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Heat(At(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(-1); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int i = At(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && Chosen != null) Chosen(i);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        for (int i = 0; i < Places; i++)
        {
            Rectangle r = Place(i); bool lit = i == on, add = i == names.Length;
            Ink.Fill(e.Graphics, lit ? Theme.Gold : hot == i ? ControlPaint.Light(Theme.Btn, 0.15f) : add ? Theme.Bar : Theme.Btn, r);
            if (add) using (var p = new Pen(Theme.Btn)) e.Graphics.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            int x = r.X + S(9), w = r.Width - S(14);
            // The number of open games stands at the right; a long team name gives way to it.
            string count = add || open[i] == 0 ? "" : open[i] + " open"; int beside = count == "" ? 0 : Ink.Wide(count, small) + S(6);
            Ink.Write(e.Graphics, count, small, new Rectangle(x, r.Y + S(2), w, S(16)), lit ? Color.FromArgb(70, 55, 20) : Theme.Text, 1);
            Ink.Write(e.Graphics, add ? "+ Team " + (i + 1) : names[i], name, new Rectangle(x, r.Y + S(2), w - beside, S(16)), lit ? Color.Black : Theme.Text, -1);
            Ink.Write(e.Graphics, add ? "four more games" : states[i], small, new Rectangle(x, r.Y + S(17), w, S(15)), lit ? Color.FromArgb(70, 55, 20) : !add && now[i] ? Theme.Gold : Theme.Dim, -1);
        }
    }
}

// Lies over the games for a moment while the teams change behind it. Clicks go straight through it.
class Curtain : Form
{
    const int Fade = 320;                    // milliseconds
    readonly Timer timer = new Timer { Interval = 15 };
    readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
    readonly Bitmap picture;
    readonly Point start;
    readonly int slide;
    int hold;

    public bool Done { get; private set; }

    // toLeft: which way the old team leaves, so that going back looks like going back.
    public Curtain(Bitmap shot, Rectangle at, bool toLeft, int distance)
    {
        picture = shot; start = at.Location; slide = toLeft ? -distance : distance;
        AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        Bounds = at; DoubleBuffered = true; Opacity = 0.999; // see-through from the start: becoming so later would flicker
        timer.Tick += delegate { Step(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { const int clickThrough = 0x20, toolWindow = 0x80, layered = 0x80000, noActivate = 0x8000000; CreateParams p = base.CreateParams; p.ExStyle |= clickThrough | toolWindow | layered | noActivate; return p; }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.DrawImageUnscaled(picture, 0, 0); }

    // Stays for this many milliseconds, until the new team is drawn, and then goes.
    public void Lift(int after) { hold = after; clock.Restart(); timer.Start(); }

    void Step()
    {
        double t = (clock.ElapsedMilliseconds - hold) / (double)Fade;
        if (t < 0) return;
        if (t >= 1) { Finish(); return; }
        double gone = 1 - (1 - t) * (1 - t); // quick at first, then gentle
        Location = new Point(start.X + (int)(slide * gone), start.Y); Opacity = 0.999 * (1 - gone);
    }

    public void Finish() { if (Done) return; Done = true; timer.Stop(); Close(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); picture.Dispose(); }
        base.Dispose(disposing);
    }
}
