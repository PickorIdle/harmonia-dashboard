// "Hunt stats": damage per second of a team and where it comes from, as a page and as a small window that stays on top.
// Both only show what was loaded last (see Damage.cs); nothing is read by itself.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

// What page and widget share: which numbers belong to whom.
static class StatsOf
{
    public class Card { public int Index; public string Name; public Color Color; public DamageMember Own; public DamageMate Sum; public int Seconds; public bool Full; public double Dps, Share; public string Trouble = ""; }

    public static List<Card> Cards(DamageReport r, int team, Account[] accounts)
    {
        var all = new List<Card>(); double sum = 0;
        for (int i = team * Limits.TeamSize; i < (team + 1) * Limits.TeamSize; i++)
        {
            var c = new Card { Index = i, Name = accounts[i].Name, Color = Theme.Parse(accounts[i].Color) }; all.Add(c); if (r == null) continue;
            c.Own = r.Members.Find(delegate(DamageMember m) { return m.Index == i; }); c.Sum = r.Of(i, out c.Seconds, out c.Full);
            if (c.Own != null) c.Trouble = c.Own.Trouble;
            if (c.Sum != null && c.Seconds > 0) c.Dps = c.Sum.Dealt / c.Seconds;
            sum += c.Dps;
        }
        foreach (var c in all) c.Share = sum > 0 ? c.Dps / sum : 0;
        return all;
    }

    public static string Whole(double v) { return Say.Format(Math.Round(v), "#,0"); }
    public static string Percent(double part) { return Say.Format(part * 100, part > 0 && part < 0.0995 ? "0.0" : "0") + "%"; }
    public static string Dps(Card c) { return c.Sum == null ? Say.Nothing : (c.Full ? "" : "~") + Whole(c.Dps) + " DPS"; }
    public static string Clock(int seconds) { return Say.Format(seconds / 3600, "00") + ":" + Say.Format(seconds / 60 % 60, "00") + ":" + Say.Format(seconds % 60, "00"); }
}

public class HuntStatsPage : Control
{
    const string LoadText = "Load hunt stats", LoadTip = "Reads the damage of a team that is hunting now. It unfolds \"Hunt statistics\" in each open game for a moment.";
    static readonly string[] TabNames = { "Damage dealt", "Damage taken", "Kills and use", "Team" };

    class Spot { public Rectangle Box; public Action Click; }
    readonly DamageBook book; readonly Func<int, int> S; readonly Func<Account[]> accounts;
    readonly Font small, normal, strong, title, big; readonly ToolTip tips = new ToolTip(); readonly Button load, pin;
    readonly List<Spot> spots = new List<Spot>();
    string[] names = { "Team 1" }; int team, who, tab, scroll, tall, room; int hot = -1; string said = "", last = ""; DateTime saidAt;

    public event Action<int> LoadPressed; public event Action PinPressed; public Func<bool> Pinned = delegate { return false; };
    public int Team { get { return team; } }

    public HuntStatsPage(DamageBook book, Func<Account[]> accounts, Func<int, int> scale)
    {
        this.book = book; this.accounts = accounts; S = scale; BackColor = Theme.Back; DoubleBuffered = true; ResizeRedraw = true;
        small = Ink.Make(S, 12, false); normal = Ink.Make(S, 13, false); strong = Ink.Make(S, 14, true); title = Ink.Make(S, 17, true); big = Ink.Make(S, 24, true);
        load = Theme.MakeButton(LoadText, LoadTip, tips, delegate { if (LoadPressed != null) LoadPressed(team); }); load.BackColor = Theme.Gold; load.ForeColor = Color.Black;
        pin = Theme.MakeButton("Small window", "Shows the hunt stats in a small window that stays on top of the games", tips, delegate { if (PinPressed != null) PinPressed(); });
        foreach (Button b in new[] { load, pin }) { b.AutoSize = false; b.Size = new Size(S(b == load ? 150 : 120), S(28)); Controls.Add(b); }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { tips.Dispose(); foreach (var f in new[] { small, normal, strong, title, big }) f.Dispose(); }
    }

    public bool Loading { set { load.Text = value ? "Reading the games..." : LoadText; load.Enabled = !value; if (value) said = ""; Invalidate(); } }
    public void Tell(string text) { said = text; saidAt = DateTime.Now; Invalidate(); }
    public void Choose(int which) { if (which == team) return; team = which; who = scroll = 0; Invalidate(); }

    // Cheap to call often: it only paints when something it shows has changed.
    public void Present(string[] teamNames)
    {
        names = teamNames; if (team >= names.Length) Choose(0); var what = new StringBuilder(string.Join("|", names)).Append(book.Version).Append(DateTime.Now.ToString("HHmm")).Append(Pinned());
        foreach (var a in accounts()) what.Append('|').Append(a.Name).Append(a.Color);
        bool old = said != "" && (DateTime.Now - saidAt).TotalSeconds > 12; if (old) said = "";
        if (!old && what.ToString() == last) return; last = what.ToString(); Invalidate();
    }

    // ---- Drawing ----

    bool Hot(Rectangle box, Action click) { spots.Add(new Spot { Box = box, Click = click }); return hot == spots.Count - 1; }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (load == null) return; Rectangle p = Panel; load.Location = new Point(p.Right - load.Width, p.Y + S(6)); pin.Location = new Point(load.Left - S(8) - pin.Width, load.Top); }

    // As wide as the window, but not so wide that the numbers stand far away from their names.
    Rectangle Panel { get { int w = Math.Min(Width - S(32), S(1240)); return new Rectangle((Width - w) / 2, S(8), Math.Max(1, w), Math.Max(1, Height - S(16))); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; spots.Clear(); Rectangle p = Panel; int y = p.Y; DamageReport r = book.Of(team); DateTime now = DateTime.Now;
        List<StatsOf.Card> cards = StatsOf.Cards(r, team, accounts()); StatsOf.Card c = cards[who];
        pin.BackColor = Pinned() ? Theme.Gold : Theme.Btn; pin.ForeColor = Pinned() ? Color.Black : Theme.Text;

        int x = p.X;
        for (int i = 0; names.Length > 1 && i < names.Length; i++)
        {
            int w = Math.Max(S(80), Ink.Wide(names[i], strong) + S(24)), pick = i; var chip = new Rectangle(x, y + S(6), w, S(28));
            bool over = Hot(chip, delegate { Choose(pick); }); Ink.Fill(g, i == team ? Theme.Btn : over ? Ink.Hover : Theme.Bar, chip);
            Ink.Fill(g, OverviewPage.TeamColor(i), new Rectangle(chip.X, chip.Bottom - S(3), chip.Width, S(3)));
            Ink.Write(g, names[i], strong, chip, i == team ? Theme.Text : Theme.Dim, 0); x = chip.Right + S(6);
        }
        if (names.Length > 1) x += S(10);
        int until = pin.Left - S(12) - x;
        Ink.Write(g, r == null ? "Hunt stats" : r.Place == "" ? "Last hunt" : r.Place, title, new Rectangle(x, y + S(2), until, S(22)), Theme.Text, -1);
        Ink.Write(g, said != "" ? said : r == null ? "Nothing loaded yet" : "Loaded " + Say.Clock(r.At, now) + ", " + Say.Age(r.At, now), small, new Rectangle(x, y + S(23), until, S(16)), said != "" ? Theme.Gold : Theme.Dim, -1);
        y += S(50);

        // Four characters, one chosen.
        int gap = S(8), wide = (p.Width - 3 * gap) / 4;
        for (int i = 0; i < 4; i++)
        {
            StatsOf.Card k = cards[i]; int pick = i; var box = new Rectangle(p.X + i * (wide + gap), y, wide, S(66)); bool over = Hot(box, delegate { who = pick; scroll = 0; Invalidate(); });
            Ink.Fill(g, i == who ? Theme.Btn : over ? Ink.Hover : Theme.Bar, box); Ink.Fill(g, k.Color, new Rectangle(box.X, box.Y, S(4), box.Height));
            Ink.Write(g, k.Name, normal, new Rectangle(box.X + S(16), box.Y + S(8), wide - S(28), S(20)), i == who ? Theme.Text : Theme.Dim, -1);
            Ink.Write(g, StatsOf.Dps(k), title, new Rectangle(box.X + S(16), box.Y + S(32), wide - S(28), S(24)), k.Sum == null ? Theme.Dim : Theme.Text, -1);
            if (k.Share > 0) Ink.Write(g, StatsOf.Percent(k.Share) + " of team", small, new Rectangle(box.X + S(16), box.Y + S(32), wide - S(28), S(24)), Theme.Dim, 1);
            if (i == who) Ink.Fill(g, Theme.Gold, new Rectangle(box.X, box.Bottom - S(2), box.Width, S(2)));
        }
        y += S(74);

        int each = p.Width / TabNames.Length; Ink.Fill(g, Theme.Bar, new Rectangle(p.X, y, p.Width, S(34)));
        for (int i = 0; i < TabNames.Length; i++)
        {
            int pick = i; var box = new Rectangle(p.X + i * each, y, each, S(34)); bool over = Hot(box, delegate { tab = pick; scroll = 0; Invalidate(); });
            if (i == tab) Ink.Fill(g, Theme.Btn, box); else if (over) Ink.Fill(g, Ink.Hover, box);
            Ink.Write(g, TabNames[i], i == tab ? strong : normal, box, i == tab ? Theme.Gold : Theme.Text, 0);
        }
        y += S(42);

        bool any = tab == 3 ? r != null && r.Witness() != null : c.Full;
        if (!any) { Empty(g, new Rectangle(p.X, y, p.Width, p.Bottom - y), r, c); tall = room = 0; return; }
        DamageMember m = tab == 3 ? r.Witness() : c.Own;
        double total = 0; foreach (var k in cards) total += k.Dps;
        double of = Math.Max(1, m.Seconds) / 3600.0;
        if (tab == 0) Three(g, p, ref y, "DPS", StatsOf.Whole(c.Dps), "Duration", StatsOf.Clock(m.Seconds), "Damage", StatsOf.Whole(m.Total));
        else if (tab == 1) Three(g, p, ref y, "Taken per second", StatsOf.Whole(m.PerSecond(m.Taken)), "Duration", StatsOf.Clock(m.Seconds), "Damage taken", StatsOf.Whole(m.Taken));
        else if (tab == 2) Three(g, p, ref y, "Kills per hour", m.Kills == null ? Say.Nothing : StatsOf.Whole(m.Kills.Value / of), "Duration", StatsOf.Clock(m.Seconds), "Monsters defeated", m.Kills == null ? Say.Nothing : StatsOf.Whole(m.Kills.Value));
        else { string about = cards.Exists(delegate(StatsOf.Card k) { return k.Sum != null && !k.Full; }) ? "~" : ""; Three(g, p, ref y, "Team DPS", about + StatsOf.Whole(total), "Duration", StatsOf.Clock(m.Seconds), "Team damage", about + StatsOf.Whole(SumOf(cards))); }
        string when = tab != 3 && m.At != DateTime.MinValue && (r.At - m.At).TotalMinutes > 2 ? "Read at " + Say.Clock(m.At, now) + ", earlier than the others" : m.Since;
        if (when != "") { Ink.Write(g, when, small, new Rectangle(p.X, y, p.Width, S(18)), Theme.Gold, -1); y += S(20); }

        var body = new Rectangle(p.X, y, p.Width, Math.Max(1, p.Bottom - y)); g.SetClip(body); int top = y - scroll, begin = top; var inner = new Rectangle(body.X, body.Y, body.Width - S(14), body.Height);
        if (tab == 0) Bars(g, inner, ref top, m.Dealt, m.Total, m.Seconds, c.Color, true);
        else if (tab == 1)
        {
            Head(g, inner, ref top, "By monster"); Bars(g, inner, ref top, m.Monsters, m.Taken, m.Seconds, Ink.Warn, false);
            Head(g, inner, ref top, "By kind of damage"); Bars(g, inner, ref top, m.Kinds, m.Taken, m.Seconds, Ink.Warn, false);
        }
        else if (tab == 2)
        {
            int half = (inner.Width - S(32)) / 2, left = top, right = top;
            Counts(g, new Rectangle(inner.X, 0, half, 0), ref left, "Monsters defeated", m.Killed, of); Counts(g, new Rectangle(inner.X + half + S(32), 0, half, 0), ref right, "Spent this hunt", m.Spent, of); top = Math.Max(left, right);
        }
        else Table(g, inner, ref top, cards);
        g.ResetClip(); tall = top - begin; room = body.Height; if (scroll > Math.Max(0, tall - room)) { scroll = Math.Max(0, tall - room); Invalidate(); }
        if (tall > room) { int high = Math.Max(S(30), (int)((long)room * room / tall)); Ink.Fill(g, Ink.Grip, new Rectangle(body.Right - S(6), body.Y + (int)((long)scroll * (room - high) / Math.Max(1, tall - room)), S(5), high)); }
    }

    static double SumOf(List<StatsOf.Card> cards) { double d = 0; foreach (var k in cards) if (k.Sum != null) d += k.Sum.Dealt; return d; }

    void Empty(Graphics g, Rectangle box, DamageReport r, StatsOf.Card c)
    {
        string head = r == null ? "No hunt stats loaded yet" : c.Sum != null ? "Only seen through its team" : "Not read", more = r == null ? "Open the games of a team that is hunting, and press \"" + LoadText + "\"."
            : (c.Trouble == "" ? "" : c.Trouble + " ") + (c.Sum != null ? "Open its game and load again for its spells." : "Load again when its game is open and hunting.");
        int y = box.Y + Math.Min(S(120), box.Height / 3); Ink.Write(g, head, strong, new Rectangle(box.X, y, box.Width, S(22)), Theme.Text, 0); Ink.Write(g, more, normal, new Rectangle(box.X, y + S(24), box.Width, S(20)), Theme.Dim, 0);
    }

    void Three(Graphics g, Rectangle p, ref int y, params string[] s)
    {
        var box = new Rectangle(p.X, y, p.Width, S(72)); Ink.Fill(g, Theme.Bar, box); int w = p.Width / 3;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) Ink.Fill(g, Ink.Line, new Rectangle(p.X + i * w, y + S(12), 1, S(48)));
            Ink.Write(g, s[i * 2], small, new Rectangle(p.X + i * w, y + S(10), w, S(18)), Theme.Dim, 0); Ink.Write(g, s[i * 2 + 1], big, new Rectangle(p.X + i * w, y + S(28), w, S(34)), i == 0 ? Theme.Gold : Theme.Text, 0);
        }
        y += S(84);
    }

    void Head(Graphics g, Rectangle b, ref int y, string text) { Ink.Write(g, text, strong, new Rectangle(b.X, y, b.Width, S(24)), Theme.Gold, -1); y += S(28); }

    void Bars(Graphics g, Rectangle b, ref int y, List<DamageLine> lines, double total, int seconds, Color color, bool attack)
    {
        foreach (var l in lines)
        {
            double part = total > 0 ? l.Amount / total : 0; string right = StatsOf.Whole(l.Amount) + "  \u00B7  " + StatsOf.Percent(part), rate = Say.Format(seconds > 0 ? l.Amount / seconds : 0, "#,0.#") + (attack ? " DPS" : " per second");
            int far = Ink.Wide(right, strong);
            Ink.Write(g, l.Name, strong, new Rectangle(b.X, y, b.Width - far - S(20), S(20)), Theme.Text, -1); Ink.Write(g, right, strong, new Rectangle(b.Right - far - S(2), y, far + S(2), S(20)), Theme.Text, 1);
            Ink.Fill(g, Ink.Line, new Rectangle(b.X, y + S(24), b.Width, S(5))); Ink.Fill(g, color, new Rectangle(b.X, y + S(24), (int)Math.Round(b.Width * Math.Min(1, part)), S(5)));
            string below = (l.Words == "" ? "" : l.Words + " \u00B7 ") + (l.Detail == "" ? "" : l.Detail + " \u00B7 ") + rate;
            Ink.Write(g, below, small, new Rectangle(b.X, y + S(32), b.Width, S(18)), Theme.Dim, -1); y += S(60);
        }
    }

    void Counts(Graphics g, Rectangle b, ref int y, string head, List<DamageCount> all, double hours)
    {
        Head(g, b, ref y, head);
        foreach (var n in all)
        {
            Ink.Write(g, n.Name, normal, new Rectangle(b.X, y, b.Width - S(190), S(26)), Theme.Text, -1); Ink.Write(g, StatsOf.Whole(n.Count), strong, new Rectangle(b.Right - S(190), y, S(80), S(26)), Theme.Text, 1);
            Ink.Write(g, StatsOf.Whole(n.Count / hours) + " / h", small, new Rectangle(b.Right - S(100), y, S(100), S(26)), Theme.Dim, 1); Ink.Fill(g, Ink.Line, new Rectangle(b.X, y + S(27), b.Width, 1)); y += S(29);
        }
    }

    void Table(Graphics g, Rectangle b, ref int y, List<StatsOf.Card> cards)
    {
        string[] heads = { "DPS", "Share", "Damage", "Taken", "Healed" }; int col = Math.Min(S(150), b.Width / 8), first = b.Right - heads.Length * col;
        for (int i = 0; i < heads.Length; i++) Ink.Write(g, heads[i], small, new Rectangle(first + i * col, y, col, S(20)), Theme.Dim, 1);
        y += S(24);
        foreach (var c in cards)
        {
            Ink.Fill(g, Theme.Bar, new Rectangle(b.X, y, b.Width, S(62))); Ink.Fill(g, c.Color, new Rectangle(b.X, y, S(4), S(62)));
            Ink.Write(g, c.Name, strong, new Rectangle(b.X + S(16), y + S(8), first - b.X - S(16), S(22)), Theme.Text, -1);
            string[] v = c.Sum == null ? new[] { Say.Nothing, Say.Nothing, Say.Nothing, Say.Nothing, Say.Nothing }
                : new[] { (c.Full ? "" : "~") + StatsOf.Whole(c.Dps), StatsOf.Percent(c.Share), Say.Short(c.Sum.Dealt, false), Say.Short(c.Sum.Taken, false), Say.Short(c.Sum.Healed, false) };
            for (int i = 0; i < v.Length; i++) Ink.Write(g, v[i], strong, new Rectangle(first + i * col, y + S(8), col - (i == v.Length - 1 ? S(10) : 0), S(22)), i == 0 && c.Sum != null ? Theme.Gold : Theme.Text, 1);
            Ink.Write(g, c.Sum == null ? (c.Trouble == "" ? "Not read" : c.Trouble) : string.Join("  \u00B7  ", c.Sum.Notes.ToArray()), small, new Rectangle(b.X + S(16), y + S(34), b.Width - S(28), S(18)), Theme.Dim, -1); y += S(68);
        }
    }

    // ---- Mouse ----

    void Heat(Point at)
    {
        int now = spots.FindIndex(delegate(Spot s) { return s.Box.Contains(at); }); if (now == hot) return;
        hot = now; Cursor = hot < 0 ? Cursors.Default : Cursors.Hand; Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Heat(e.Location); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(new Point(-1, -1)); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (!Focused && CanFocus) Focus(); } // for the wheel
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); scroll = Math.Max(0, Math.Min(Math.Max(0, tall - room), scroll - Math.Sign(e.Delta) * S(72))); Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e); if (e.Button != MouseButtons.Left) return;
        Spot s = spots.Find(delegate(Spot x) { return x.Box.Contains(e.Location); }); if (s != null) s.Click();
    }
}

// The same numbers in a small window on top of the games. A click on a character shows its best attacks.
public class HuntStatsWidget : QuietWindow
{
    const int Most = 6;                          // attacks shown under a character
    const string Title = "Hunt stats";
    class Spot { public Rectangle Box; public Action Click; }
    readonly DamageBook book; readonly Func<Account[]> accounts; readonly List<Spot> spots = new List<Spot>();
    string[] names = { "Team 1" }; string last = "", said = ""; DateTime saidAt; int team, opened = -1, hot = -1; bool down, dragging, loading; Point grabbed, start; Rectangle? saved;

    public event Action OpenPage; public event Action<int> LoadPressed;
    public Rectangle? SavedPlace { get { return saved; } set { saved = value; Settle(); } }
    public bool Loading { set { loading = value; if (value) said = ""; last = ""; Invalidate(); } }
    public void Tell(string text) { said = text; saidAt = DateTime.Now; Invalidate(); }
    public void Choose(int which) { if (team == which) return; team = which; opened = -1; last = ""; }

    public HuntStatsWidget(DamageBook book, Func<Account[]> accounts, Func<int, int> scale) : base(scale)
    {
        this.book = book; this.accounts = accounts; Text = "Harmonia hunt stats"; AccessibleName = Text; Cursor = Cursors.SizeAll; Size = new Size(S(290), S(230));
    }

    public void Present(string[] teamNames)
    {
        names = teamNames; if (team >= names.Length) team = 0; if (said != "" && (Clock() - saidAt).TotalSeconds > 12) { said = ""; last = ""; }
        var what = new StringBuilder(string.Join("|", names)).Append(team).Append(opened).Append(book.Version).Append(Clock().ToString("HHmm")).Append(loading); foreach (var a in accounts()) what.Append('|').Append(a.Name).Append(a.Color);
        // Paint only when something changed: this lies beside the games all day.
        if (what.ToString() != last) { last = what.ToString(); Fit(); }
        Settle();
    }

    List<StatsOf.Card> Cards { get { return StatsOf.Cards(book.Of(team), team, accounts()); } }
    int Lines(StatsOf.Card c) { return c.Index != opened ? 0 : c.Full ? Math.Min(Most, c.Own.Dealt.Count) : 1; }

    void Fit()
    {
        int h = S(31) + (names.Length > 1 ? S(27) : 0) + S(24); foreach (var c in Cards) h += S(38) + Lines(c) * S(19) + (c.Index == opened ? S(5) : 0);
        Size = new Size(S(290), h + S(34)); Invalidate();
    }

    void Settle()
    {
        if (dragging) return; Rectangle[] screens = Areas(); if (screens.Length == 0) return; // for a moment while screens are being switched
        Rectangle first = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : screens[0];
        Rectangle at = WidgetWindow.Inside(saved ?? new Rectangle(first.Left + S(12), first.Bottom - S(58) - Height, Width, Height), Size, screens); if (Location != at.Location) Location = at.Location;
    }

#if PREVIEW
    static Rectangle[] Areas() { return new[] { new Rectangle(-5000, 0, 1920, 1040) }; }
#else
    static Rectangle[] Areas() { return Array.ConvertAll(Screen.AllScreens, delegate(Screen s) { return s.WorkingArea; }); }
#endif

    protected override void WndProc(ref Message m) { base.WndProc(ref m); if (m.Msg == 0x7E && IsHandleCreated) BeginInvoke((Action)Settle); } // the screens changed

    bool Hot(Rectangle box, Action click) { spots.Add(new Spot { Box = box, Click = click }); return hot == spots.Count - 1; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; spots.Clear(); PaintFrame(g); int w = Width, pad = S(10), y = S(4); DamageReport r = book.Of(team); List<StatsOf.Card> cards = Cards;
        var close = new Rectangle(w - S(27), y, S(23), S(23)); PaintClose(g, close, Hot(close, Hide));
        var open = new Rectangle(close.X - S(82), y, S(78), S(23)); bool over = Hot(open, delegate { if (OpenPage != null) OpenPage(); });
        Fill(g, over ? Theme.Gold : Theme.Btn, open); Ink.Write(g, "Open page", Small, open, over ? Color.Black : Theme.Text, 0);
        Ink.Write(g, Title, Strong, new Rectangle(pad, y, open.X - pad, S(23)), Theme.Gold, -1); y = S(31);
        if (names.Length > 1)
        {
            int room = w - S(16) + S(4);
            for (int i = 0; i < names.Length; i++)
            {
                int pick = i; var box = new Rectangle(S(8) + i * room / names.Length, y, room / names.Length - S(4), S(23)); over = Hot(box, delegate { Choose(pick); Present(names); });
                Fill(g, i == team ? Theme.Btn : over ? Ink.Hover : Theme.Back, box); Fill(g, OverviewPage.TeamColor(i), new Rectangle(box.X, box.Bottom - S(2), box.Width, S(2)));
                Ink.Write(g, names[i], i == team ? Strong : Normal, box, i == team ? Theme.Text : Theme.Dim, 0);
            }
            y += S(27);
        }
        double sum = 0, most = 0; foreach (var c in cards) { sum += c.Dps; most = Math.Max(most, c.Dps); }
        string total = sum > 0 ? StatsOf.Whole(sum) + " DPS" : ""; int far = Ink.Wide(total, Strong);
        Ink.Write(g, r == null ? "Nothing loaded yet" : r.Place == "" ? "Last hunt" : r.Place, Strong, new Rectangle(pad, y, w - 2 * pad - far - S(8), S(22)), Theme.Text, -1); Ink.Write(g, total, Strong, new Rectangle(w - pad - far - S(2), y, far + S(2), S(22)), Theme.Gold, 1); y += S(24);
        foreach (var c in cards)
        {
            int index = c.Index; var box = new Rectangle(1, y, w - 2, S(36)); over = Hot(box, delegate { opened = opened == index ? -1 : index; last = ""; Present(names); });
            if (over || index == opened) Fill(g, over ? Ink.Hover : Theme.Btn, box); Fill(g, c.Color, new Rectangle(1, y, S(4), S(36)));
            string dps = StatsOf.Dps(c), share = c.Share > 0 ? StatsOf.Percent(c.Share) : ""; int right = w - pad;
            Ink.Write(g, share, Small, new Rectangle(right - S(36), y + S(3), S(36), S(20)), Theme.Dim, 1); int d = Ink.Wide(dps, Strong) + S(2);
            Ink.Write(g, dps, Strong, new Rectangle(right - S(42) - d, y + S(3), d, S(20)), c.Sum == null ? Theme.Dim : Theme.Text, 1);
            Ink.Write(g, c.Name, Normal, new Rectangle(pad + S(4), y + S(3), right - S(50) - d - pad - S(4), S(20)), Theme.Text, -1);
            int bar = w - 2 * pad - S(4); Fill(g, Ink.Line, new Rectangle(pad + S(4), y + S(27), bar, S(4))); if (most > 0) Fill(g, c.Color, new Rectangle(pad + S(4), y + S(27), (int)(bar * c.Dps / most), S(4))); y += S(38);
            if (index != opened) continue;
            if (!c.Full) { Ink.Write(g, c.Sum != null ? "Open its game and load again" : c.Trouble != "" ? c.Trouble : "Not read", Small, new Rectangle(pad + S(4), y, bar, S(19)), Theme.Dim, -1); y += S(19); }
            else for (int i = 0; i < Lines(c); i++)
            {
                DamageLine l = c.Own.Dealt[i]; Ink.Write(g, l.Name, Small, new Rectangle(pad + S(12), y, bar - S(104), S(19)), Theme.Text, -1);
                Ink.Write(g, Say.Format(c.Own.PerSecond(l.Amount), "#,0"), Small, new Rectangle(right - S(96), y, S(50), S(19)), Theme.Text, 1); Ink.Write(g, StatsOf.Percent(l.Amount / Math.Max(1, c.Own.Total)), Small, new Rectangle(right - S(42), y, S(42), S(19)), Theme.Dim, 1); y += S(19);
            }
            y += S(5);
        }
        Fill(g, Ink.Line, new Rectangle(pad, y, w - 2 * pad, 1)); var go = new Rectangle(w - pad - S(62), y + S(6), S(62), S(22)); over = Hot(go, delegate { if (!loading && LoadPressed != null) LoadPressed(team); });
        Fill(g, loading ? Theme.Btn : over ? Theme.Text : Theme.Gold, go); Ink.Write(g, loading ? "Reading" : "Load", Small, go, loading ? Theme.Dim : Color.Black, 0);
        DamageMember from = r == null ? null : r.Witness() ?? r.Members.Find(delegate(DamageMember m) { return m.Read; });
        Ink.Write(g, said != "" ? said : r == null ? "For a team that is hunting" : "Loaded " + Say.Clock(r.At, Clock()) + (from == null ? "" : ", " + Say.Length(TimeSpan.FromSeconds(from.Seconds)) + " of hunt"), Small, new Rectangle(pad, y + S(6), go.X - pad - S(6), S(22)), said != "" ? Theme.Gold : Theme.Dim, -1);
    }

    // ---- Mouse ----

    int At(Point p) { return spots.FindIndex(delegate(Spot s) { return s.Box.Contains(p); }); }
    void Heat(int now) { if (hot == now) return; hot = now; Cursor = hot < 0 ? Cursors.SizeAll : Cursors.Hand; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; down = true; dragging = false; grabbed = Mouse(); start = Location; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); if (!down) { Heat(At(e.Location)); return; }
        Point at = Mouse(); Size slack = SystemInformation.DragSize;
        // A small tremble of the hand is still a click.
        if (!dragging && Math.Abs(at.X - grabbed.X) <= slack.Width && Math.Abs(at.Y - grabbed.Y) <= slack.Height) return;
        dragging = true; Rectangle[] screens = Areas(); if (screens.Length > 0) Location = WidgetWindow.Inside(new Rectangle(start.X + at.X - grabbed.X, start.Y + at.Y - grabbed.Y, Width, Height), Size, screens).Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e); if (e.Button != MouseButtons.Left || !down) return;
        bool moved = dragging; down = dragging = false; if (moved) { saved = Bounds; return; }
        int i = At(e.Location); if (i >= 0) spots[i].Click();
    }

    // Another window can take the mouse away in the middle of a drag.
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!down || Capture) return; if (dragging) saved = Bounds; down = dragging = false; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!down) Heat(-1); }
}
