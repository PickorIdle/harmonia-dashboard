// The shopping list as a small window that stays on top of the games. It shows one team at a time, takes its list from the
// Shopping page, and a click on a line crosses it off as bought.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

public class ShopWidget : QuietWindow
{
    class Row { public bool IsPlace; public string Place; public Rectangle Box; public string Key; public ShoppingPage.Card Card; public ShoppingPage.Item Item; } // without Item: the name of a character

    // One line of "Ready to go?": fine, not fine, or not known (null).
    class Check { public bool? Fine; public string Says; }

    const int Nothing = -1, CloseButton = -2, OpenButton = -3, PlaceButton = -4, FullButton = -5, OwnButton = -6, Tab = -10; // Tab - team
    const string Title = "Shopping", Open = "Open list";

    readonly ShoppingPage list;
    readonly List<Row> rows = new List<Row>();
    readonly HashSet<string> bought = new HashSet<string>();
    List<ShoppingPage.TeamPart> parts = new List<ShoppingPage.TeamPart>();
    Rectangle[] tabs = new Rectangle[0];
    Rectangle close, open, info, full, own, foot, ready;
    List<Check> checks = new List<Check>(); string age = "";
    string last = "";
    int team = -1, hot = Nothing, pressed = Nothing;
    Point grabbed, start;
    bool down, dragging, picking;            // picking: the places are on show instead of the list
    Rectangle? saved;

    public event Action OpenList;

    // Where the user put the window; null while it was never moved.
    public Rectangle? SavedPlace { get { return saved; } set { saved = value; Settle(); } }

    public ShopWidget(ShoppingPage list, Func<int, int> scale) : base(scale)
    {
        this.list = list; Text = "Harmonia shopping"; AccessibleName = Text; Cursor = Cursors.SizeAll;
        Arrange();
    }

    // Begins with this team. After that only a click on another team changes it.
    public void Choose(int which) { team = which; picking = false; last = ""; }

    public void Present()
    {
        parts = list.Parts; if (parts.Count == 0) return;
        if (team < 0 || team >= parts.Count) team = 0;
        ShoppingPage.TeamPart p = parts[team]; var what = new StringBuilder();
        foreach (var t in parts) what.Append(t.Name).Append('|');
        what.Append(team).Append(list.OwnTime).Append(p.Time).Append(p.Hours).Append(p.Home).Append(p.Least).Append(p.When).Append(p.Where).Append(p.BuyKnown).Append(Say.Short(p.Buy, false));
        foreach (var c in p.Cards)
        {
            what.Append('\n').Append(c.Name).Append(c.Blessed).Append(c.SeenAt).Append(c.Color.ToArgb()).Append(c.Says).Append(c.Short).Append(Say.Short(c.Gold, false)).Append(Say.Short(c.Buy, false));
            foreach (var i in c.Items) what.Append('|').Append(i.Name).Append(i.Buy).Append(Say.Short(i.Cost, false));
        }
        // Paint only when something changed: this lies beside the games all day.
        if (what.ToString() != last) { last = what.ToString(); Arrange(); }
        Settle();
    }

    static string Names(List<string> who) { return who.Count == Limits.TeamSize ? "all four" : who.Count == 1 ? who[0] : string.Join(", ", who.GetRange(0, who.Count - 1).ToArray()) + " and " + who[who.Count - 1]; }

    string KeyOf(ShoppingPage.Card c, ShoppingPage.Item i) { return c.Index + "|" + c.Loaded.Ticks + "|" + list.OwnTime + "|" + (parts[team].Chosen ? parts[team].Where : "") + "|" + Convert.ToBase64String(i.Look); }

    // What the user looks at before sending a team out, from the last load. Only for a team that is at home.
    void FindReady()
    {
        checks.Clear(); age = ""; if (team < 0 || team >= parts.Count || !parts[team].Home) return;
        ShoppingPage.TeamPart p = parts[team]; DateTime? oldest = null;
        List<string> buy = new List<string>(), poor = new List<string>(), unknown = new List<string>(), bare = new List<string>(), unread = new List<string>();
        foreach (var c in p.Cards)
        {
            if (c.SeenAt == null) { unknown.Add(c.Name); unread.Add(c.Name); continue; }
            if (oldest == null || c.SeenAt < oldest) oldest = c.SeenAt;
            if (!c.Known) unknown.Add(c.Name); else if (c.Items.Exists(delegate(ShoppingPage.Item i) { return !i.Unseen && !bought.Contains(KeyOf(c, i)); })) { buy.Add(c.Name); if (c.Short) poor.Add(c.Name); }
            if (c.Blessed == null) unread.Add(c.Name); else if (c.Blessed == false) bare.Add(c.Name);
        }
        if (oldest == null) return;
        age = "loaded " + Say.Clock(oldest.Value, Clock());
        string hours = ShoppingPage.HoursText(p.Hours);
        checks.Add(p.Own == null ? new Check { Says = "Hunting time not known" } : new Check { Fine = p.Own >= 1, Says = "They can hunt " + ShoppingPage.HoursText(p.Own.Value) + (p.Own < SupplyLog.Hours && p.Least != null ? ", " + p.Least + " has the least" : "") });
        if (buy.Count > 0) checks.Add(new Check { Fine = false, Says = "Must buy for " + hours + ": " + Names(buy) });
        if (unknown.Count > 0) checks.Add(new Check { Says = "Supplies not known: " + Names(unknown) });
        if (buy.Count == 0 && unknown.Count == 0) checks.Add(new Check { Fine = true, Says = "Supplies for " + hours });
        if (poor.Count > 0) checks.Add(new Check { Fine = false, Says = "Too little gold: " + Names(poor) });
        if (bare.Count > 0) checks.Add(new Check { Fine = false, Says = "Not blessed: " + Names(bare) });
        if (unread.Count > 0) checks.Add(new Check { Says = "Blessing not read: " + Names(unread) });
        if (bare.Count == 0 && unread.Count == 0) checks.Add(new Check { Fine = true, Says = "All four are blessed" });
    }

    void Arrange()
    {
        FindReady();
        int w = S(290), pad = S(8), button = Wide(Open, Small) + S(16), y = S(31);
        close = new Rectangle(w - S(27), S(4), S(23), S(23)); open = new Rectangle(close.X - S(4) - button, S(4), button, S(23));
        tabs = new Rectangle[parts.Count > 1 ? parts.Count : 0];
        for (int i = 0; i < tabs.Length; i++) { int left = pad + i * (w - 2 * pad + S(4)) / tabs.Length; tabs[i] = new Rectangle(left, y, (w - 2 * pad + S(4)) / tabs.Length - S(4), S(23)); }
        if (tabs.Length > 0) y += S(26);
        info = new Rectangle(pad, y, w - 2 * pad, S(24)); y += S(28);
        // For how long: 8 hours, or the hunting time they have now.
        full = new Rectangle(pad, y, S(74), S(22)); own = new Rectangle(full.Right + S(4), y, w - pad - full.Right - S(4), S(22)); y += S(28);
        rows.Clear();
        if (picking && team >= 0 && team < parts.Count)
        {
            // First the latest hunt, whatever place that was, and then every place where this team hunted.
            rows.Add(new Row { IsPlace = true, Box = new Rectangle(1, y, w - 2, S(27)) }); y += S(27);
            foreach (string place in list.PlacesOf(parts[team].Team)) { rows.Add(new Row { IsPlace = true, Place = place, Box = new Rectangle(1, y, w - 2, S(27)) }); y += S(27); }
            y += S(4);
        }
        else if (team >= 0 && team < parts.Count)
            foreach (var c in parts[team].Cards)
            {
                rows.Add(new Row { Card = c, Box = new Rectangle(1, y, w - 2, S(23)) }); y += S(23);
                if (c.Items.Count == 0 || c.Says != "") { rows.Add(new Row { Card = c, Key = "", Box = new Rectangle(1, y, w - 2, S(20)) }); y += S(20); }
                else foreach (var i in c.Items) { rows.Add(new Row { Card = c, Item = i, Key = KeyOf(c, i), Box = new Rectangle(1, y, w - 2, S(21)) }); y += S(21); }
                y += S(4);
            }
        foot = new Rectangle(pad + S(2), y + S(1), w - 2 * pad - S(4), S(26));
        // "Ready to go?" below the sum. A line can be long with many names: then it takes two.
        int below = foot.Bottom; ready = Rectangle.Empty;
        if (!picking && checks.Count > 0)
        {
            int high = S(24); foreach (var c in checks) high += CheckHigh(c, w);
            ready = new Rectangle(1, below + S(2), w - 2, high + S(6)); below = ready.Bottom;
        }
        Size = new Size(w, below + S(3)); Invalidate();
    }

    int CheckHigh(Check c, int w) { return Math.Max(S(19), Measure(c.Says, Normal, w - S(38)).Height + S(4)); }

    // Where the user left it, or in the lower right corner above the numbers of a full-size window.
    void Settle()
    {
        if (dragging) return;
        Rectangle[] screens = Areas(); if (screens.Length == 0) return; // for a moment while screens are being switched
        Rectangle first = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : screens[0];
        Rectangle at = WidgetWindow.Inside(saved ?? new Rectangle(first.Right - S(12) - Width, first.Bottom - S(58) - Height, Width, Height), Size, screens);
        if (Location != at.Location) Location = at.Location;
    }

#if PREVIEW
    static Rectangle[] Areas() { return new[] { new Rectangle(-5000, 0, 1920, 1040) }; }
#else
    static Rectangle[] Areas() { return Array.ConvertAll(Screen.AllScreens, delegate(Screen s) { return s.WorkingArea; }); }
#endif

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int displayChange = 0x7E;
        if (m.Msg == displayChange && IsHandleCreated) BeginInvoke((Action)Settle);
    }

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; int pad = S(10); const TextFormatFlags middle = Plain | TextFormatFlags.VerticalCenter, right = middle | TextFormatFlags.Right, cut = middle | TextFormatFlags.EndEllipsis;
        PaintFrame(g);
        TextRenderer.DrawText(g, Title, Strong, new Rectangle(pad, open.Y, open.X - pad, open.Height), Theme.Gold, middle);
        Fill(g, hot == OpenButton ? Theme.Gold : Theme.Btn, open);
        TextRenderer.DrawText(g, Open, Small, open, hot == OpenButton ? Color.Black : Theme.Text, middle | TextFormatFlags.HorizontalCenter);
        PaintClose(g, close, hot == CloseButton);
        for (int i = 0; i < tabs.Length; i++)
        {
            Fill(g, i == team ? Theme.Btn : hot == Tab - i ? Ink.Hover : Theme.Back, tabs[i]);
            Fill(g, OverviewPage.TeamColor(parts[i].Team), new Rectangle(tabs[i].X, tabs[i].Bottom - S(2), tabs[i].Width, S(2)));
            TextRenderer.DrawText(g, parts[i].Name, i == team ? Strong : Normal, tabs[i], i == team ? Theme.Text : Theme.Dim, cut | TextFormatFlags.HorizontalCenter);
        }
        if (team < 0 || team >= parts.Count) return;
        ShoppingPage.TeamPart p = parts[team];
        // The place the list is for. A click shows the others.
        Fill(g, hot == PlaceButton || picking ? Theme.Btn : Theme.Back, info);
        int time = Wide(p.When, Small); string known = list.LatestPlace(p.Team);
        TextRenderer.DrawText(g, (p.Chosen ? p.Where : p.Before ?? known ?? "The latest hunt") + (picking ? "  ▴" : "  ▾"), Strong, new Rectangle(info.X + S(6), info.Y, info.Width - time - S(22), info.Height), p.Chosen ? Theme.Gold : Theme.Text, cut);
        TextRenderer.DrawText(g, p.When, Small, new Rectangle(info.Right - time - S(6), info.Y, time, info.Height), Theme.Dim, right);

        for (int i = 0; i < 2; i++)
        {
            bool on = i == 1 == list.OwnTime; Rectangle b = i == 0 ? full : own;
            Fill(g, on ? Theme.Gold : hot == (i == 0 ? FullButton : OwnButton) ? Ink.Hover : Theme.Btn, b);
            TextRenderer.DrawText(g, i == 0 ? SupplyLog.Hours + " hours" : "They have: " + p.Time, Small, b, on ? Color.Black : Theme.Text, cut | TextFormatFlags.HorizontalCenter);
        }

        for (int n = 0; n < rows.Count; n++)
        {
            Row r = rows[n]; Rectangle b = r.Box; ShoppingPage.Card c = r.Card;
            if (r.IsPlace)
            {
                bool now = r.Place == null ? !p.Chosen : p.Chosen && string.Equals(r.Place, p.Where, StringComparison.OrdinalIgnoreCase);
                double? hours = r.Place == null ? null : list.TeamCost(p.Team, r.Place, p.Hours); string price = hours == null ? "" : (p.Hours == SupplyLog.Hours ? "8 h" : ShoppingPage.HoursText(p.Hours)) + ": about " + Say.Short(hours, false); int far = Wide(price, Small);
                if (hot == n) Fill(g, Ink.Hover, b);
                if (now) Fill(g, Theme.Gold, new Rectangle(b.X, b.Y + S(4), S(4), b.Height - S(8)));
                TextRenderer.DrawText(g, r.Place ?? "The latest hunt", now ? Strong : Normal, new Rectangle(pad + S(4), b.Y, b.Right - S(8) - far - S(8) - pad, b.Height), Theme.Text, cut);
                TextRenderer.DrawText(g, price, Small, new Rectangle(b.Right - S(8) - far, b.Y, far, b.Height), Theme.Dim, right);
                continue;
            }
            if (r.Key == null)
            {
                Fill(g, Theme.Btn, b); Fill(g, c.Color, new Rectangle(b.X, b.Y, S(4), b.Height));
                string money = c.Buy > 0 ? Say.Short(c.Buy, false) + (c.More ? "+" : "") + (c.Gold == null ? "" : " of " + Say.Short(c.Gold, false)) : c.Gold == null ? "" : "has " + Say.Short(c.Gold, false);
                int wide = Wide(money, Small);
                TextRenderer.DrawText(g, c.Name, Strong, new Rectangle(pad + S(2), b.Y, b.Right - S(8) - wide - S(8) - pad, b.Height), Theme.Text, cut);
                TextRenderer.DrawText(g, money, Small, new Rectangle(b.Right - S(8) - wide, b.Y, wide, b.Height), c.Short ? Ink.Warn : Theme.Text, right);
                continue;
            }
            if (r.Item == null) { TextRenderer.DrawText(g, c.Says, Small, new Rectangle(pad + S(2), b.Y, b.Width - 2 * pad, b.Height), Theme.Dim, cut); continue; }
            bool done = bought.Contains(r.Key); Color ink = done ? Ink.Grip : Theme.Text;
            if (hot == n) Fill(g, Ink.Hover, b);
            g.DrawImage(list.Picture(r.Item.Look), new Rectangle(pad + S(2), b.Y + S(2), S(17), S(17)));
            int amount = S(50), cost = S(52), x = pad + S(24);
            string count = r.Item.Buy.ToString("#,0", CultureInfo.InvariantCulture) + (r.Item.AtLeast ? "+" : "");
            TextRenderer.DrawText(g, count, Strong, new Rectangle(x, b.Y, amount, b.Height), ink, right);
            TextRenderer.DrawText(g, (r.Item.Name ?? "") + (r.Item.Unseen ? " (not seen)" : ""), Normal, new Rectangle(x + amount + S(8), b.Y, b.Right - S(8) - cost - x - amount - S(10), b.Height), ink, cut);
            TextRenderer.DrawText(g, r.Item.Cost == null ? Say.Nothing : Say.Short(r.Item.Cost, false), Normal, new Rectangle(b.Right - S(8) - cost, b.Y, cost, b.Height), done ? Ink.Grip : Theme.Dim, right);
            if (done) Fill(g, Theme.Dim, new Rectangle(x, b.Y + b.Height / 2, b.Right - S(8) - x, 1));
        }
        Fill(g, Ink.Line, new Rectangle(foot.X, foot.Y, foot.Width, 1));
        TextRenderer.DrawText(g, picking ? "Where do they hunt next?" : list.OwnTime && (p.Time == "still hunting" || p.Time == "not known") ? "Shown for 8 hours" : "Click a line when bought", Small, foot, Theme.Dim, middle);
        DrawReady(g);
        if (!picking) TextRenderer.DrawText(g, p.BuyText, Strong, foot, Theme.Gold, right);
    }

    void DrawReady(Graphics g)
    {
        if (ready.IsEmpty) return;
        int pad = S(10), y = ready.Y; bool all = checks.TrueForAll(delegate(Check c) { return c.Fine == true; }), wrong = checks.Exists(delegate(Check c) { return c.Fine == false; });
        Fill(g, Theme.Back, ready);
        const TextFormatFlags middle = Plain | TextFormatFlags.VerticalCenter; string word = "Ready to go? " + (all ? "Yes" : wrong ? "Not yet" : "Not sure");
        TextRenderer.DrawText(g, word, Strong, new Rectangle(pad, y, ready.Width - pad, S(24)), all ? Good : wrong ? Ink.Warn : Theme.Gold, middle);
        TextRenderer.DrawText(g, age, Small, new Rectangle(pad, y, ready.Width - 2 * pad, S(24)), Theme.Dim, middle | TextFormatFlags.Right);
        y += S(24); SmoothingMode old = g.SmoothingMode;
        foreach (var c in checks)
        {
            int high = CheckHigh(c, Width), x = pad + S(4), m = y + S(9);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // A tick, a cross or a question mark, so it is clear without the colours.
            if (c.Fine == true) using (var p = new Pen(Good, S(2))) g.DrawLines(p, new[] { new Point(x - S(4), m), new Point(x - S(1), m + S(3)), new Point(x + S(5), m - S(4)) });
            else if (c.Fine == false) using (var p = new Pen(Ink.Warn, S(2))) { g.DrawLine(p, x - S(3), m - S(3), x + S(4), m + S(4)); g.DrawLine(p, x - S(3), m + S(4), x + S(4), m - S(3)); }
            else TextRenderer.DrawText(g, "?", Strong, new Rectangle(x - S(4), y, S(12), S(19)), Theme.Gold, middle);
            g.SmoothingMode = old;
            TextRenderer.DrawText(g, c.Says, Normal, new Rectangle(pad + S(16), y + S(1), Width - S(38), high), c.Fine == true ? Theme.Dim : Theme.Text, Wrap);
            y += high;
        }
    }

    static readonly Color Good = Color.FromArgb(0x33, 0xC4, 0x9E);

    // ---- Mouse ----

    int At(Point p)
    {
        if (close.Contains(p)) return CloseButton;
        if (open.Contains(p)) return OpenButton;
        if (info.Contains(p) && parts.Count > 0) return PlaceButton;
        if (full.Contains(p)) return FullButton;
        if (own.Contains(p)) return OwnButton;
        for (int i = 0; i < tabs.Length; i++) if (tabs[i].Contains(p)) return Tab - i;
        for (int i = 0; i < rows.Count; i++) if ((rows[i].Item != null || rows[i].IsPlace) && rows[i].Box.Contains(p)) return i;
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
        dragging = true; Rectangle[] screens = Areas();
        if (screens.Length > 0) Location = WidgetWindow.Inside(new Rectangle(start.X + at.X - grabbed.X, start.Y + at.Y - grabbed.Y, Width, Height), Size, screens).Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !down) return;
        bool moved = dragging; int target = pressed;
        down = dragging = false; pressed = Nothing;
        if (moved) { saved = Bounds; return; }
        if (target == Nothing || target != At(e.Location)) return;
        if (target == CloseButton) Hide(); // the dashboard can show the same window again
        else if (target == OpenButton) { if (OpenList != null) OpenList(); }
        else if (target == PlaceButton) { picking = !picking; Arrange(); Settle(); }
        else if (target == FullButton || target == OwnButton) list.UseOwnTime(target == OwnButton);
        else if (target <= Tab) { Choose(Tab - target); Present(); }
        else if (rows[target].IsPlace) { string place = rows[target].Place; picking = false; last = ""; list.Pick(parts[team].Team, place); }
        else { if (!bought.Remove(rows[target].Key)) bought.Add(rows[target].Key); Arrange(); Settle(); }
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
}
