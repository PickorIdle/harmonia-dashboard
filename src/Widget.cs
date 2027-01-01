// The widget: a small window that stays on top and shows how the hunts of a team are doing while the user does something else.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

public class WidgetWindow : QuietWindow
{
    class Line
    {
        public int Index;
        public Color Color;
        public string Name, Time, Xp, Profit;
        public bool Urgent, Closed;
        public Rectangle Box;
    }

    const int Nothing = -1, CloseButton = -2, DashboardButton = -3;
    const int SoonMinutes = 15;
    // A game at rest is read every 10 minutes, or once an hour. Numbers much older than that say nothing about now.
    static int OldMinutes { get { return Reading.FreshMinutes; } }
    const string Unknown = "–", Title = "Hunts", Back = "Open dashboard", ClosedText = "Game closed", UpText = "Time is up", NoHunt = "No hunt seen", Town = "In town", Ends = "Ends in ";
    const string Supply = "Supply: ", SupplyEnds = "Supply ends in ", SupplyOut = "Supply is out";
    static readonly string[] Heads = { "Time left", "XP/hour", "Profit/hour" };

    List<Line> lines = new List<Line>();
    readonly Rectangle[] columns = new Rectangle[3]; // time, XP, profit: only the left edge and width are used
    string totalName = "Total", totalXp = Unknown, totalProfit = Unknown, last = "";
    Rectangle close, back;
    int nameLeft, nameWidth, headTop, totalTop;
    int hot = Nothing, pressed = Nothing;
    Point grabbed, start;
    bool down, dragging;
    Rectangle? saved;

    public event Action OpenDashboard;
    public event Action<int> GameClicked;

    // Where the user put the window; null while it was never moved. It keeps the chosen place even when that screen is
    // unplugged and the window has to move, so the window goes back when the screen returns.
    public Rectangle? SavedPlace
    {
        get { return saved; }
        set { saved = value; Settle(); }
    }

    // The visible part of every screen. Tests replace this to unplug one.
    internal Func<Rectangle[]> Screens = delegate { return Array.ConvertAll(Screen.AllScreens, delegate(Screen s) { return s.WorkingArea; }); };

    public WidgetWindow(Func<int, int> scale) : base(scale)
    {
        Text = "Harmonia hunts"; AccessibleName = Text; Cursor = Cursors.SizeAll;
        Arrange();
    }

    public void Present(CharacterView[] v)
    {
        DateTime now = Clock(); double xp = 0, profit = 0; int withXp = 0, withProfit = 0, counted = 0;
        var fresh = new List<Line>();
        foreach (CharacterView c in v)
        {
            if (c == null) continue;
            bool up = c.EndsAt != null && c.EndsAt <= now;
            DateTime? end = c.EndsAt; // a supply that runs out does not end a hunt while there is another kind
            bool soon = end != null && !up && Minutes(end.Value - now) <= SoonMinutes;
            // Only numbers that still hold: the game is open, the hunt is still going and the reading is fresh.
            HuntSnapshot h = c.Open && !up && !c.InTown && c.Hunt != null && (now - c.Hunt.At).TotalMinutes <= OldMinutes ? c.Hunt : null;
            var l = new Line { Index = c.Index, Color = c.Color, Name = c.Name, Closed = !c.Open, Urgent = c.Open && !c.InTown && (up || soon) };
            l.Time = !c.Open ? ClosedText : c.InTown ? Town : up ? UpText : end == null ? (h == null ? NoHunt : Unknown)
                : (soon ? Ends : "") + TimeText(end.Value - now);
            l.Xp = Short(h == null ? null : h.XpHour, false); l.Profit = Short(h == null ? null : h.ProfitHour, true);
            if (h != null && h.XpHour != null) { xp += h.XpHour.Value; withXp++; }
            if (h != null && h.ProfitHour != null) { profit += h.ProfitHour.Value; withProfit++; }
            if (h != null && (h.XpHour != null || h.ProfitHour != null)) counted++;
            fresh.Add(l);
        }
        // Say so when the total does not cover everyone, otherwise it looks like income has dropped.
        totalName = counted == 0 || counted == fresh.Count ? "Total" : "Total (" + counted + " of " + fresh.Count + ")";
        totalXp = Short(withXp == 0 ? (double?)null : xp, false); totalProfit = Short(withProfit == 0 ? (double?)null : profit, true);

        // Paint only when something changed: this runs beside the games all day.
        string what = totalName + totalXp + totalProfit;
        foreach (Line l in fresh) what += "|" + l.Color.ToArgb() + l.Name + "|" + l.Time + "|" + l.Xp + "|" + l.Profit;
        if (what != last) { last = what; lines = fresh; Arrange(); }
        Settle();
    }

    // "1.2m", "138.5k", "-458"; with a plus sign for profit.
    public static string Short(double? value, bool plus)
    {
        if (value == null || double.IsNaN(value.Value) || double.IsInfinity(value.Value)) return Unknown;
        double a = Math.Abs(value.Value), r = Math.Round(a); string unit = "";
        // Round before choosing the unit, so that 999,960 becomes "1.0m" and not "1000.0k".
        if (r >= 1000) { r = Math.Round(a / 1e3, 1); unit = "k"; }
        if (unit == "k" && r >= 1000) { r = Math.Round(a / 1e6, 1); unit = "m"; }
        if (unit == "m" && r >= 1000) { r = Math.Round(a / 1e9, 1); unit = "b"; }
        string sign = r == 0 ? "" : value < 0 ? "-" : plus ? "+" : "";
        return sign + r.ToString(unit == "" ? "0" : "0.0", CultureInfo.InvariantCulture) + unit;
    }

    // Works out where everything goes and how large the window has to be. Nothing is cut: long names use more lines.
    void Arrange()
    {
        int gap = S(14), edge = S(10);
        nameLeft = S(14); nameWidth = Math.Max(S(90), Wide(totalName, Strong));
        foreach (Line l in lines) nameWidth = Math.Max(nameWidth, Math.Min(S(200), Wide(l.Name, Strong)));

        // Wide enough for every text that can appear, so the window does not change size when numbers change.
        int[] wide = { 0, 0, 0 };
        foreach (string t in new[] { ClosedText, UpText, NoHunt, SupplyOut, Ends + "15 min", SupplyEnds + "15 min", "88h 88m", Supply + "8h 88m" }) wide[0] = Math.Max(wide[0], Wide(t, Strong) + S(12));
        wide[1] = Wide("888.8m", Strong); wide[2] = Wide("+888.8m", Strong);
        for (int i = 0; i < 3; i++) wide[i] = Math.Max(wide[i], Wide(Heads[i], Small));
        int button = Wide(Back, Small) + S(16);
        int w = Math.Max(nameLeft + nameWidth + 3 * gap + wide[0] + wide[1] + wide[2] + edge, nameLeft + Wide(Title, Strong) + gap + button + S(34));
        int right = w - edge;
        for (int i = 2; i >= 0; i--) { columns[i] = new Rectangle(right - wide[i], 0, wide[i], 0); right -= wide[i] + gap; }

        close = new Rectangle(w - S(27), S(4), S(23), S(23));
        back = new Rectangle(close.Left - S(4) - button, S(4), button, S(23));
        headTop = S(31);
        int y = headTop + Small.Height + S(3);
        foreach (Line l in lines)
        {
            int h = Math.Max(Measure(l.Name, Strong, nameWidth).Height, S(18)) + S(8);
            l.Box = new Rectangle(1, y, w - 2, h); y += h + S(2);
        }
        totalTop = y + S(2);
        Size = new Size(w, totalTop + S(8) + Strong.Height + S(8));
        Invalidate();
    }

    // Puts the window where the user left it, or in the top right corner below the buttons of a full-size window.
    void Settle()
    {
        if (dragging) return;
        Rectangle[] screens = Screens();
        if (screens.Length == 0) return; // can happen for a moment while screens are being switched
        Rectangle first = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : screens[0];
        Rectangle at = Inside(saved ?? new Rectangle(first.Right - S(12) - Width, first.Top + S(48), Width, Height), Size, screens);
        if (Location != at.Location) Location = at.Location;
    }

    // The nearest place for a window of this size that lies completely on one screen. When the size has changed, the
    // edge closest to the side of the screen stays put, so a window in a corner stays in that corner.
    internal static Rectangle Inside(Rectangle place, Size size, Rectangle[] screens)
    {
        Rectangle best = screens[0]; long bestScore = long.MinValue;
        foreach (Rectangle s in screens)
        {
            Rectangle common = Rectangle.Intersect(s, place);
            long dx = Math.Max(0, Math.Max(s.Left - place.Right, place.Left - s.Right)), dy = Math.Max(0, Math.Max(s.Top - place.Bottom, place.Top - s.Bottom));
            long score = common.Width > 0 && common.Height > 0 ? (long)common.Width * common.Height : -(dx * dx + dy * dy) - 1;
            if (score > bestScore) { best = s; bestScore = score; }
        }
        int x = best.Right - place.Right < place.Left - best.Left ? place.Right - size.Width : place.Left;
        int y = best.Bottom - place.Bottom < place.Top - best.Top ? place.Bottom - size.Height : place.Top;
        x = Math.Max(best.Left, Math.Min(x, best.Right - size.Width)); y = Math.Max(best.Top, Math.Min(y, best.Bottom - size.Height));
        return new Rectangle(new Point(x, y), size);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // A screen was added, removed or changed. Wait until Windows Forms knows about it too.
        const int displayChange = 0x7E;
        if (m.Msg == displayChange && IsHandleCreated) BeginInvoke((Action)Settle);
    }

    int At(Point p)
    {
        if (close.Contains(p)) return CloseButton;
        if (back.Contains(p)) return DashboardButton;
        for (int i = 0; i < lines.Count; i++) if (lines[i].Box.Contains(p)) return i;
        return Nothing;
    }

    void Heat(int now)
    {
        if (hot == now) return;
        hot = now; Cursor = hot == Nothing ? Cursors.SizeAll : Cursors.Hand; Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        down = true; dragging = false; pressed = At(e.Location); grabbed = Mouse(); start = Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!down) { Heat(At(e.Location)); return; }
        Point at = Mouse(); Size slack = SystemInformation.DragSize;
        // A small tremble of the hand is still a click.
        if (!dragging && Math.Abs(at.X - grabbed.X) <= slack.Width && Math.Abs(at.Y - grabbed.Y) <= slack.Height) return;
        dragging = true;
        Rectangle[] screens = Screens();
        if (screens.Length > 0) Location = Inside(new Rectangle(start.X + at.X - grabbed.X, start.Y + at.Y - grabbed.Y, Width, Height), Size, screens).Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !down) return;
        bool moved = dragging; int target = pressed;
        down = dragging = false; pressed = Nothing;
        if (moved) { saved = Bounds; return; }
        if (target == Nothing || target != At(e.Location)) return;
        // Hidden, not destroyed: the dashboard can show the same window again.
        if (target == CloseButton) Hide();
        else if (target == DashboardButton) { if (OpenDashboard != null) OpenDashboard(); }
        else if (GameClicked != null) GameClicked(lines[target].Index);
    }

    // Another window can take the mouse away in the middle of a drag.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!down || Capture) return;
        if (dragging) saved = Bounds;
        down = dragging = false; pressed = Nothing;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!down) Heat(Nothing); }

    void Cell(Graphics g, string text, Font font, int column, int y, int height, Color color)
    {
        TextRenderer.DrawText(g, text, font, new Rectangle(columns[column].X, y, columns[column].Width, height), color, Plain | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        PaintFrame(g);
        TextRenderer.DrawText(g, Title, Strong, new Rectangle(nameLeft, back.Y, back.Left - nameLeft, back.Height), Theme.Gold, Plain | TextFormatFlags.VerticalCenter);
        Fill(g, hot == DashboardButton ? Theme.Gold : Theme.Btn, back);
        TextRenderer.DrawText(g, Back, Small, back, hot == DashboardButton ? Color.Black : Theme.Text, Plain | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        PaintClose(g, close, hot == CloseButton);
        for (int i = 0; i < 3; i++) Cell(g, Heads[i], Small, i, headTop, Small.Height, Theme.Dim);

        for (int i = 0; i < lines.Count; i++)
        {
            Line l = lines[i]; Rectangle r = l.Box;
            Fill(g, hot == i ? Theme.Btn : Theme.Back, r);
            Fill(g, l.Color, new Rectangle(r.X, r.Y, S(5), r.Height));
            int tall = Measure(l.Name, Strong, nameWidth).Height;
            TextRenderer.DrawText(g, l.Name, Strong, new Rectangle(nameLeft, r.Y + (r.Height - tall) / 2, nameWidth, tall), l.Closed ? Theme.Dim : Theme.Text, Wrap);
            if (l.Urgent || l.Closed)
            {
                // A filled label with its own words, so it is noticed without telling colours apart.
                int w = Wide(l.Time, Strong) + S(12), h = S(20);
                var label = new Rectangle(columns[0].Right - w, r.Y + (r.Height - h) / 2, w, h);
                Fill(g, l.Urgent ? Theme.Gold : Theme.Dim, label);
                TextRenderer.DrawText(g, l.Time, Strong, label, Color.Black, Plain | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            else Cell(g, l.Time, Normal, 0, r.Y, r.Height, l.Time == NoHunt || l.Time == Town ? Theme.Dim : Theme.Text);
            Cell(g, l.Xp, Normal, 1, r.Y, r.Height, l.Xp == Unknown ? Theme.Dim : Theme.Text);
            Cell(g, l.Profit, Normal, 2, r.Y, r.Height, l.Profit == Unknown ? Theme.Dim : Theme.Text);
        }
        using (var p = new Pen(Theme.Btn)) g.DrawLine(p, S(8), totalTop, Width - S(8), totalTop);
        int row = totalTop + S(8);
        TextRenderer.DrawText(g, totalName, Strong, new Point(nameLeft, row), Theme.Gold, Plain);
        Cell(g, totalXp, Strong, 1, row, Strong.Height, Theme.Gold); Cell(g, totalProfit, Strong, 2, row, Strong.Height, Theme.Gold);
    }
}
