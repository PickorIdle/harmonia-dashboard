// Alerts: tells the user when a hunt is about to end, has ended or cannot be seen any more.
// Everything here comes from numbers the dashboard already has. The games themselves are never touched.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Media;
using System.Windows.Forms;

// Saved inside the dashboard's settings.
public class AlertSettings
{
    public bool On = true;
    public bool Sound = true;
    public int WarnMinutes = 15;     // before the hunting time runs out
    public int SupplyMinutes = 30;   // before the first supply runs out
    public bool Remind = true;       // tell when a character should be sent out
}

// A small window of our own that floats above other programs and never takes the keyboard, so it cannot interrupt typing.
// Everything in it is painted by hand: buttons and other controls would ask for the keyboard when clicked.
public abstract class QuietWindow : Form
{
    // Tests replace these to move time and the mouse without waiting.
    public static Func<DateTime> Clock = delegate { return DateTime.Now; };
    public static Func<Point> Mouse = delegate { return Cursor.Position; };

    protected const TextFormatFlags Plain = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    // TextBoxControl also breaks inside a word that is wider than the line, so a long name is never cut.
    protected const TextFormatFlags Wrap = Plain | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
    protected readonly Func<int, int> S;
    protected readonly Font Strong, Normal, Small;

    protected QuietWindow(Func<int, int> scale)
    {
        S = scale;
        // Sizes in pixels, so text and boxes always grow by the same scale.
        Strong = new Font("Segoe UI Semibold", S(13), GraphicsUnit.Pixel);
        Normal = new Font("Segoe UI", S(12), GraphicsUnit.Pixel);
        Small = new Font("Segoe UI", S(11), GraphicsUnit.Pixel);
        AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; BackColor = Theme.Bar; ForeColor = Theme.Text; DoubleBuffered = true;
        // Without this, Windows Forms gives the window the keyboard when it is clicked.
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            const int topMost = 0x8, toolWindow = 0x80, noActivate = 0x8000000, dropShadow = 0x20000;
            CreateParams p = base.CreateParams;
            // "On top" is set here because the TopMost property makes Windows Forms take the keyboard when the window opens.
            p.ExStyle |= topMost | toolWindow | noActivate; p.ClassStyle |= dropShadow;
            return p;
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int mouseActivate = 0x21, justClick = 3;
        if (m.Msg == mouseActivate) { m.Result = (IntPtr)justClick; return; } // take the click, but do not become the active window
        base.WndProc(ref m);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        // Put it above other windows that are also "always on top", such as a full-screen program.
        if (Visible) Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { Strong.Dispose(); Normal.Dispose(); Small.Dispose(); }
    }

    protected static Size Measure(string text, Font font, int width) { return TextRenderer.MeasureText(text, font, new Size(width, 10000), Wrap); }
    protected static int Wide(string text, Font font) { return TextRenderer.MeasureText(text, font, new Size(10000, 10000), Plain).Width; }

    protected static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }

    protected void PaintFrame(Graphics g) { using (var p = new Pen(Theme.Btn)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }

    protected void PaintClose(Graphics g, Rectangle r, bool hot)
    {
        if (hot) Fill(g, Theme.Btn, r);
        int half = S(4), x = r.X + r.Width / 2, y = r.Y + r.Height / 2;
        SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(hot ? Theme.Text : Theme.Dim, S(3) / 2f)) { g.DrawLine(p, x - half, y - half, x + half, y + half); g.DrawLine(p, x - half, y + half, x + half, y - half); }
        g.SmoothingMode = old;
    }

    // "5h 58m" or "14 min", rounded the way the game rounds it. Never "0 min" while there is time left.
    public static string TimeText(TimeSpan left)
    {
        int m = Minutes(left);
        return m >= 60 ? m / 60 + "h\u00A0" + m % 60 + "m" : m + "\u00A0min"; // a space that never ends a line, so a time stays in one piece
    }

    public static int Minutes(TimeSpan left) { return Math.Max(1, (int)Math.Ceiling(left.TotalMinutes - 0.5)); }

    // "14:32", with the day when it is far enough away to be misunderstood.
    public static string ClockText(DateTime at, DateTime now)
    {
        return at.ToString(Math.Abs((at - now).TotalHours) < 12 ? "HH:mm" : "HH:mm 'on' d MMM", CultureInfo.InvariantCulture);
    }
}

// One line in a pop-up. Index is the game it is about, or -1 for the sample.
class AlertNews
{
    public int Index;
    public string Name, Text;
    public Color Color;
    public bool TimeUp;
    public bool Town;        // a team is in town: stays until it is clicked or the team hunts again
}

// The pop-up: everything that happened at the same moment, one line per character.
class AlertPopup : QuietWindow
{
    const int Nothing = -1, CloseButton = -2;
    readonly List<AlertNews> news;
    readonly Rectangle[] rows;
    readonly Rectangle close;
    readonly string time;
    readonly DateTime since;
    int hot = Nothing, pressed = Nothing;

    public DateTime Until;
    public event Action<int> Chosen; // the index of the clicked game, or -1 when it was only closed

    public AlertPopup(Func<int, int> scale, List<AlertNews> what, DateTime now) : base(scale)
    {
        news = what; since = now; time = ClockText(now, now);
        bool timeUp = false, town = false; string spoken = "";
        int w = S(340), y = S(32);
        rows = new Rectangle[news.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            int h = Measure(news[i].Name, Strong, TextWidth(w)).Height + S(2) + Measure(news[i].Text, Normal, TextWidth(w)).Height + S(12);
            rows[i] = new Rectangle(1, y, w - 2, h); y += h + S(2);
            timeUp |= news[i].TimeUp; town |= news[i].Town; spoken += news[i].Name + ": " + news[i].Text + " ";
        }
        Size = new Size(w, y + S(4));
        close = new Rectangle(w - S(28), S(5), S(24), S(24));
        Until = now.AddSeconds(town ? 1800 : timeUp ? 60 : 20);
        Text = "Harmonia Dashboard alert"; AccessibleRole = AccessibleRole.Alert; AccessibleName = spoken.Trim();
        Cursor = Cursors.Hand;
    }

    // Every line is about a team in town, and none of them is there any more.
    public bool Past(Func<int, bool> inTown)
    {
        foreach (var n in news) if (!n.Town || inTown(n.Index)) return false;
        return true;
    }

    int TextLeft { get { return S(18); } }
    int TextWidth(int window) { return window - TextLeft - S(12); }

    int At(Point p)
    {
        if (close.Contains(p)) return CloseButton;
        for (int i = 0; i < rows.Length; i++) if (rows[i].Contains(p)) return i;
        return ClientRectangle.Contains(p) ? 0 : Nothing; // the heading belongs to the first line
    }

    void Heat(int now) { if (hot != now) { hot = now; Invalidate(); } }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Heat(At(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(Nothing); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // A click in the first half second was meant for whatever was here before the pop-up came.
        pressed = e.Button == MouseButtons.Left && Clock() >= since.AddMilliseconds(500) ? At(e.Location) : Nothing;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int target = pressed; pressed = Nothing;
        if (e.Button != MouseButtons.Left || target == Nothing || target != At(e.Location) || Chosen == null) return;
        Chosen(target == CloseButton ? -1 : news[target].Index);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        PaintFrame(g); Fill(g, Theme.Gold, new Rectangle(0, 0, Width, S(2)));
        TextRenderer.DrawText(g, "Harmonia Dashboard", Small, new Point(S(10), S(10)), Theme.Gold, Plain);
        TextRenderer.DrawText(g, time, Small, new Point(close.Left - S(6) - Wide(time, Small), S(10)), Theme.Dim, Plain);
        PaintClose(g, close, hot == CloseButton);
        for (int i = 0; i < rows.Length; i++)
        {
            Rectangle r = rows[i];
            if (hot == i) Fill(g, Theme.Btn, r);
            Fill(g, news[i].Color, new Rectangle(S(8), r.Y + S(6), S(4), r.Height - S(12)));
            var box = new Rectangle(TextLeft, r.Y + S(6), TextWidth(Width), r.Height - S(12));
            TextRenderer.DrawText(g, news[i].Name, Strong, box, Theme.Text, Wrap);
            int down = Measure(news[i].Name, Strong, box.Width).Height + S(2);
            box.Y += down; box.Height -= down;
            TextRenderer.DrawText(g, news[i].Text, Normal, box, news[i].TimeUp ? Theme.Gold : Theme.Text, Wrap);
        }
    }
}

// Decides what is worth an alert and looks after the pop-ups. Use it from the window thread only.
public class AlertCenter : IDisposable
{
    // What was already told about one character.
    class State
    {
        public DateTime? OpenSince;              // since when we have watched this game; null while it is closed
        public DateTime? Lowest;                 // lowest end time since the last new hunt; readings wobble by a minute
        public DateTime QuietUntil = DateTime.MinValue;
        public bool WarnTold, UpTold, LostTold, WasLost, Seen;
        public bool SupplyTold;
        public DateTime? SupplyLowest, SupplyDue; // when the first supply runs out: the earliest time read since it was refilled, and the last one
        public DateTime? NoSupplyAt;              // the first of the readings in a row without a supply time
        public bool Town, TownTold;               // in town since its last hunt
        public DateTime? LastEnd;                 // when the hunting time of this hunt would run out, as last read
        public DateTime UpAt;                     // when "time is up" was told
        public TimeSpan Unused;                   // hunting time left when the hunt was found to have ended
        public DateTime? LostSince;               // first look in a row without the hunt
        public DateTime? OldSupply;               // with hourly readings: a supply time that a later reading made worthless
        public HuntSnapshot Read;                 // with hourly readings: the last complete one, and when that hunt would end
        public DateTime? ReadEnd;
        public bool Again;                        // another hunt has begun since then, and that was not told yet
    }

    const int MostPopups = 4;
    const int SupplyStep = 10; // the game rounds supply times to 5 or 10 minutes, so a smaller difference means nothing
    const int StartingUp = 10; // minutes in which a game that was opened for its hourly reading surely shows its hunt
    readonly AlertSettings settings;
    readonly Func<int, int> scale;
    readonly Dictionary<int, State> states = new Dictionary<int, State>();
    readonly List<AlertPopup> open = new List<AlertPopup>(); // lowest on the screen first, which is also oldest first
    readonly Timer timer = new Timer { Interval = 250 };

    // Tests replace these, so that nothing is shown or heard.
    internal Action Beep = delegate { SystemSounds.Exclamation.Play(); };
    internal Func<Rectangle> Area = delegate { return Screen.PrimaryScreen.WorkingArea; };
    internal Action<AlertPopup> Reveal = delegate(AlertPopup p) { p.Show(); };
    internal List<AlertPopup> Popups { get { return open; } }

    public event Action<int> GameClicked;

    public AlertCenter(AlertSettings s, Func<int, int> scale)
    {
        settings = s; this.scale = scale;
        timer.Tick += delegate { Tick(); };
    }

    public void Check(CharacterView[] v, bool[] huntLost)
    {
        DateTime now = QuietWindow.Clock();
        var news = new List<AlertNews>();
        for (int i = 0; v != null && i < v.Length; i++)
        {
            if (v[i] == null) continue;
            AlertNews n = Look(v[i], huntLost != null && i < huntLost.Length && huntLost[i], now);
            if (n != null) news.Add(n);
        }
        foreach (var p in open.ToArray()) if (p.Past(delegate(int i) { return StateOf(i).Town && StateOf(i).OpenSince != null; })) Close(p);
        if (news.Count > 0) Pop(news, now);
    }

    // What the team of a game is called, or null when there is only one team.
    internal Func<int, string> TeamName = delegate { return null; };
    // Why the hunt of a team ended, or null when that is not known.
    internal Func<int, string> Because = delegate { return null; };
    readonly Dictionary<int, DateTime> teamTold = new Dictionary<int, DateTime>();

    internal void Tell(List<AlertNews> news) { if (settings.On && news.Count > 0) Pop(news, QuietWindow.Clock()); }

    public void Snooze(int index) { StateOf(index).QuietUntil = QuietWindow.Clock().AddMinutes(5); }

    // Shown even when alerts are off: the user asked to see one.
    public void Test()
    {
        var sample = new AlertNews { Index = -1, Name = "Test alert", Text = "This is only a test. Real alerts look like this.", Color = Theme.Gold };
        Pop(new List<AlertNews> { sample }, QuietWindow.Clock());
    }

    State StateOf(int index)
    {
        State s;
        if (!states.TryGetValue(index, out s)) states[index] = s = new State();
        return s;
    }

    // Returns what to tell about one character now, or null. At most one line each: the most important news.
    AlertNews Look(CharacterView c, bool lost, DateTime now)
    {
        State s = StateOf(c.Index);
        if (!c.Open) { s.OpenSince = null; s.Seen = false; s.TownTold = true; s.Read = null; s.ReadEnd = null; return null; }
        if (s.OpenSince == null) s.OpenSince = now;
        if (c.InTown) return LookInTown(s, c, now);
        if (s.Town && !lost && c.Hunt != null)
        {
            // It left town, so this is certainly a new hunt: everything is news again.
            s.Town = s.WarnTold = s.UpTold = s.LostTold = s.SupplyTold = s.Again = false;
            s.Lowest = s.LastEnd = s.SupplyLowest = s.SupplyDue = s.NoSupplyAt = s.ReadEnd = null; s.Read = null;
        }

        // Keep track of new hunts first, also while alerts are off or snoozed.
        if (Reading.Hourly && !lost && Restarted(s, c)) s.Again = true;
        if (c.EndsAt != null)
        {
            // During a long hunt the end moves up slowly, by ten minutes in all. An hour apart only the last step counts.
            DateTime? known = Reading.Hourly ? s.LastEnd : s.Lowest;
            s.LastEnd = c.EndsAt;
            if (known != null && c.EndsAt > known.Value.AddMinutes(10)) { s.WarnTold = s.UpTold = s.LostTold = false; s.Lowest = c.EndsAt; }
            else if (s.Lowest == null || c.EndsAt < s.Lowest) s.Lowest = c.EndsAt;
        }
        if (!lost && c.Hunt != null)
        {
            // Only "cannot be seen" is armed again here. The hunting time is still the same time, so repeating
            // its alerts each time the user looks at another page of the game would only be a nuisance.
            if (s.WasLost) s.WasLost = s.LostTold = false;
            s.Seen = true;
        }
        if (lost)
        {
            s.WasLost = true;
            // It was already gone when we started looking, so it is not news.
            if (!s.Seen && now < s.OpenSince.Value.AddMinutes(1)) s.LostTold = true;
            if (s.LostSince == null) s.LostSince = now;
        }
        else s.LostSince = null;
        // A game that opens for its hourly reading shows no hunt at first. That is no news.
        bool gone = lost && (!Reading.Hourly || now >= s.LostSince.Value.AddMinutes(StartingUp));
        // "6h+" means that nothing runs out soon, but the time of an earlier reading may still be there.
        if (Reading.Hourly && c.Hunt != null && c.Hunt.SupplyLong) s.OldSupply = c.SuppliesEndAt;
        DateTime? supplies = c.SuppliesEndAt == s.OldSupply ? null : c.SuppliesEndAt;
        FollowSupplies(s, c, supplies, lost);
        if (!settings.On || now < s.QuietUntil) { s.Again = false; return null; } // who is playing it knows

        bool up = c.EndsAt != null && c.EndsAt <= now;
        bool soon = c.EndsAt != null && !up && c.EndsAt <= now.AddMinutes(settings.WarnMinutes) && !s.WarnTold;
        // Supplies only matter when they end the hunt before its time does. A hunt out of sight may have stopped using them.
        bool supply = supplies > now && supplies <= now.AddMinutes(settings.SupplyMinutes) && !s.SupplyTold && !lost
            && (c.EndsAt == null || supplies < c.EndsAt.Value.AddMinutes(s.WarnTold ? -SupplyStep : 0));
        // After an alert about supplies, the hunting time waits until they are out: one thing to act on at a time.
        bool supplyFirst = s.SupplyTold && s.SupplyDue > now && c.EndsAt != null && s.SupplyDue < c.EndsAt.Value.AddMinutes(SupplyStep);
        var n = new AlertNews { Index = c.Index, Name = c.Name, Color = c.Color };
        // In a team the hunt ends for all at that moment, and the town alert tells it: that one stays until it is seen.
        if (up && !s.UpTold && TeamName(c.Index) == null)
        {
            // The hunt disappears by itself after this, so that is not told separately.
            s.UpTold = s.WarnTold = s.LostTold = true; s.UpAt = now; n.TimeUp = true;
            n.Text = "Hunting time is up. It ran out at " + QuietWindow.ClockText(c.EndsAt.Value, now) + ".";
        }
        else if (gone && !s.LostTold)
        {
            s.LostTold = true;
            n.Text = "The hunt is no longer visible. It may have stopped, or the game needs you.";
            if (soon) { s.WarnTold = true; n.Text += " It had about " + QuietWindow.TimeText(c.EndsAt.Value - now) + " of hunting time left."; }
        }
        else if (supply)
        {
            s.SupplyTold = true;
            n.Text = "A supply runs out in about " + QuietWindow.TimeText(supplies.Value - now) + ", at " + QuietWindow.ClockText(supplies.Value, now) + ". With another kind in the bag the hunt goes on.";
        }
        else if (soon && !supplyFirst)
        {
            s.WarnTold = true;
            n.Text = "Hunting time runs out in " + QuietWindow.TimeText(c.EndsAt.Value - now) + ", at " + QuietWindow.ClockText(c.EndsAt.Value, now) + "."
                + (TeamName(c.Index) == null ? "" : " That ends the hunt for the whole team.");
        }
        else if (s.Again)
        {
            s.Again = false;
            n.Text = "Its hunt has ended and another one has begun. The new one has hunting time until " + QuietWindow.ClockText(c.EndsAt ?? now, now) + ".";
        }
        else return null;
        return n;
    }

    // Between two hourly readings a hunt can end and the next one begin, without the town being seen. True when that is so
    // and the end of the first one was not told either. Two signs are needed, as one number can be read wrong.
    static bool Restarted(State s, CharacterView c)
    {
        HuntSnapshot now = c.Hunt, before = s.Read; DateTime? end = s.ReadEnd;
        // Only complete readings count: what could not be read is still the number from the reading before.
        if (now == null || now == before || now.MinutesLeft == null || now.TotalXp == null || before != null && now.TotalXp == before.TotalXp) return false;
        s.Read = now; s.ReadEnd = c.EndsAt;
        return end != null && c.EndsAt > end.Value.AddMinutes(3) && HuntLog.Another(before, now) && s.UpAt < before.At.AddMinutes(-5);
    }

    // Being in town says for certain that the hunt has ended, even when the user has since opened another page of the game.
    AlertNews LookInTown(State s, CharacterView c, DateTime now)
    {
        if (!s.Town)
        {
            s.Town = true; s.WasLost = false;
            // Not news when no hunt was seen before it, or when the user has just heard that the time was up.
            // The town can be found an hour later. Then it counts whether the hunt itself was still seen after the time was up.
            DateTime seen = Reading.Hourly && c.Hunt != null ? c.Hunt.At : now;
            s.TownTold = !s.Seen || s.UpTold && seen < s.UpAt.AddMinutes(10);
            s.Unused = s.LastEnd == null ? TimeSpan.Zero : s.LastEnd.Value - now;
        }
        // Whoever has just used this game knows it. A minute later it is worth telling: the team may have been forgotten there.
        if (s.TownTold || !settings.On || now.AddMinutes(4) < s.QuietUntil) return null;
        s.TownTold = true;
        // One leaves the hunt, and the whole party is out: one line for the team is enough, whoever is seen first.
        string team = TeamName(c.Index); DateTime told;
        if (team != null && teamTold.TryGetValue(c.Index / 4, out told) && (now - told).TotalMinutes < 5) return null;
        teamTold[c.Index / 4] = now;
        var n = new AlertNews { Index = c.Index, Name = team == null ? c.Name : team + " is in town", Color = c.Color, Town = true };
        n.Text = team == null ? "The hunt has ended. It is back in town." : "The hunt has ended for the whole team, seen at " + c.Name.Replace(" (" + team + ")", "") + ".";
        string why = Because(c.Index);
        if (why != null) n.Text += " " + why;
        else if (s.Unused.TotalMinutes > 5) n.Text += " About " + QuietWindow.TimeText(s.Unused) + " of its hunting time was left, so someone may have died, or run out of supplies or time.";
        return n;
    }

    // Notices when supplies were refilled, so that running low is news again.
    static void FollowSupplies(State s, CharacterView c, DateTime? end, bool lost)
    {
        if (end != null)
        {
            s.NoSupplyAt = null; s.SupplyDue = end;
            if (s.SupplyLowest != null && end > s.SupplyLowest.Value.AddMinutes(30)) { s.SupplyTold = false; s.SupplyLowest = end; }
            else if (s.SupplyLowest == null || end < s.SupplyLowest) s.SupplyLowest = end;
        }
        else if (!lost && c.Hunt != null)
        {
            // No time: either all supplies last long, or it could not be read this once. Believe it after a second
            // reading. Looks do not count, because there are many of them between two readings.
            if (s.NoSupplyAt == null) s.NoSupplyAt = c.Hunt.At;
            else if (c.Hunt.At > s.NoSupplyAt) { s.SupplyTold = false; s.SupplyLowest = s.SupplyDue = null; }
        }
    }

    void Pop(List<AlertNews> news, DateTime now)
    {
        var p = new AlertPopup(scale, news, now);
        p.Chosen += delegate(int index) { Close(p); if (index >= 0 && GameClicked != null) GameClicked(index); };
        p.FormClosed += delegate { open.Remove(p); };
        // Make room: the oldest goes first, but not the one the user is pointing at.
        while (open.Count > 0 && (open.Count >= MostPopups || Tall(p) > Area().Height))
            Close(open.Find(delegate(AlertPopup o) { return !Under(o); }) ?? open[0]);
        bool pointing = open.Exists(Under);
        open.Add(p); Arrange(!pointing);
        if (settings.Sound) Beep();
        Reveal(p); timer.Start();
    }

    static bool Under(AlertPopup p) { return p.Bounds.Contains(QuietWindow.Mouse()); }

    int Tall(AlertPopup extra)
    {
        int sum = scale(10) + extra.Height + scale(10);
        foreach (var p in open) sum += p.Height + scale(10);
        return sum;
    }

    void Close(AlertPopup p) { open.Remove(p); p.Close(); }

    // Stacks the pop-ups upward from the bottom right corner. Those already shown stay where they are while the user
    // points at one, otherwise a click could land on the wrong one.
    void Arrange(bool all)
    {
        Rectangle area = Area(); int gap = scale(10), bottom = area.Bottom - gap;
        for (int i = 0; i < open.Count; i++)
        {
            if (all || i == open.Count - 1) open[i].Location = new Point(area.Right - gap - open[i].Width, bottom - open[i].Height);
            bottom = open[i].Top - gap;
        }
        if (!all && bottom < area.Top) Arrange(true);
    }

    internal void Tick()
    {
        DateTime now = QuietWindow.Clock(); bool pointing = false;
        foreach (var p in open.ToArray())
        {
            if (Under(p))
            {
                // Stays while the mouse is on it, and a moment longer so that it does not vanish at once.
                pointing = true;
                if (p.Until < now.AddSeconds(3)) p.Until = now.AddSeconds(3);
            }
            else if (now >= p.Until || p.Until > now.AddMinutes(32)) Close(p); // the second part: the PC clock was set back
        }
        if (open.Count == 0) timer.Stop(); else if (!pointing) Arrange(true);
    }

    // Takes all pop-ups away. The dashboard calls this when it closes.
    public void Dispose()
    {
        timer.Dispose();
        foreach (var p in open.ToArray()) Close(p);
    }
}
