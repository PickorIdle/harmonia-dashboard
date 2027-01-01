// The shopping list: what each character has to buy before its next 8 hour hunt, and about what that costs.
// All of it is estimated from the supplies used in the last hunt that was loaded twice; see Supplies.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

public class ShoppingPage : Panel
{
    public event Action<int> CharacterClicked, TeamClicked;  // update this one, or its whole team
    public Func<int, string> Doing = delegate { return null; }; // what is happening to a character right now, or null

    // One supply on a card.
    internal class Item { public byte[] Look; public string Name; public int Buy; public double? Cost; public bool AtLeast, Unseen; }

    // One character.
    internal class Card
    {
        public int Index; public double Hours; public DateTime Loaded; public bool? Blessed; public DateTime? SeenAt; public string Name; public Color Color; public bool Known, Short;
        public string Says = "";             // instead of a list
        public readonly List<Item> Items = new List<Item>();
        public int Enough;                   // kinds that last without buying
        public bool More; public double? Buy, Hunt;            // what the list costs, and what a whole hunt costs
        public double? Gold;
        public Rectangle Place;
    }

    internal class TeamPart { public int Team; public bool Home; public double? Own; public string Least; public string Name, When, Where, Before, Time; public double Hours; public bool Chosen; public Rectangle Pick; public double Buy, Hunt; public int BuyKnown, HuntKnown, Size; public bool More;
        public string BuyText { get { return BuyKnown == 0 ? "" : Buy <= 0 ? (BuyKnown == Size && !More ? "nothing to buy" : "") : "about " + Say.Short(Buy, false) + (More ? "+" : "") + (BuyKnown == Size ? "" : " (" + BuyKnown + " of " + Size + ")"); } }
        public readonly List<Card> Cards = new List<Card>(); public Rectangle Head; }

    readonly SupplyLog supplies; readonly HuntLog log;
    readonly Dictionary<int, string> chosen = new Dictionary<int, string>(); // the place a team goes to next, when the user picked one
    readonly Dictionary<string, Good> goods = new Dictionary<string, Good>();
    ContextMenuStrip menu;
    public event Action PlaceChanged;        // another place, or the other number of hours
    public bool OwnTime;                     // for the hunting time a team has now, instead of the whole 8 hours
    internal void UseOwnTime(bool on) { if (OwnTime == on) return; OwnTime = on; if (PlaceChanged != null) PlaceChanged(); }

    // How long a team at home can hunt now: as long as the member with the least hunting time, with the rest since it was last seen,
    // as in the planner. In whole ten minutes, upwards. Null while they hunt, or when it is not known.
    static double? HoursNow(Party party, CharacterView[] kept, PlannerSettings planner, DateTime now, out int known, out string who)
    {
        known = 0; who = null; if (!party.Over(now)) return null;
        double? least = null;
        foreach (var c in kept)
        {
            if (c.Index / Limits.TeamSize != party.Team) continue;
            double? has = party.HasNow(c, planner.Bed(c.Index), now); if (has == null) continue; known++;
            if (least == null || has < least) { least = has; who = c.Name; }
        }
        return least == null ? (double?)null : Math.Min(SupplyLog.Hours, Math.Max(1, Math.Ceiling(least.Value / 10 - 0.01)) / 6);
    }
    readonly Func<int, int> S;
    readonly Font small, normal, strong, title;
    readonly ToolTip tips = new ToolTip();
    readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();
    List<TeamPart> parts = new List<TeamPart>();
    internal List<TeamPart> Parts { get { return parts; } }
    public event Action PinClicked;          // show the list in its small window, or hide that
    public Func<bool> Pinned = delegate { return false; };
    const int Pin = -60; Rectangle pin;

    // What a character needs only changes with a new load, or when a hunt gets another place.
    class Known { public SupplyNeed Need; public string Place; public int Loads, Hunts; }
    readonly Dictionary<int, Known> needs = new Dictionary<int, Known>();
    SupplyNeed NeedOf(int index, string place)
    {
        Known k;
        if (!needs.TryGetValue(index, out k) || k.Place != place || k.Loads != supplies.Version || place != null && k.Hunts != log.Version)
            needs[index] = k = new Known { Need = supplies.Need(index, place), Place = place, Loads = supplies.Version, Hunts = log.Version };
        return k.Need;
    }
    string shown = ""; int hot = -1;         // the character the mouse is on, or -1 - team, or -100

    public ShoppingPage(SupplyLog supplies, HuntLog log, Func<int, int> scale)
    {
        this.supplies = supplies; this.log = log; S = scale; hot = -100;
        BackColor = Theme.Back; DoubleBuffered = true; ResizeRedraw = true;
        small = Ink.Make(S, 11, false); normal = Ink.Make(S, 13, false); strong = Ink.Make(S, 14, true); title = Ink.Make(S, 13, true);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { tips.Dispose(); if (menu != null) menu.Dispose(); small.Dispose(); normal.Dispose(); strong.Dispose(); title.Dispose(); foreach (var b in pictures.Values) b.Dispose(); }
    }

    // ---- Where to ----

    // The list for this place from now on; null for the hunt they are in, or had last.
    public void Choose(int team, string place) { if (string.IsNullOrEmpty(place)) chosen.Remove(team); else chosen[team] = place; }

    // Where a team hunted, the newest first, in the spelling that was seen last.
    internal List<string> PlacesOf(int team)
    {
        var found = new List<string>();
        foreach (var r in log.Runs)
            if (r.Index / Limits.TeamSize == team && !string.IsNullOrEmpty(r.Place) && !found.Exists(delegate(string p) { return string.Equals(p, r.Place, StringComparison.OrdinalIgnoreCase); })) found.Add(r.Place);
        return found;
    }

    void ShowPlaces(TeamPart part)
    {
        if (menu != null) menu.Dispose();
        menu = new ContextMenuStrip(); int team = part.Team; string now; chosen.TryGetValue(team, out now);
        ((ToolStripMenuItem)menu.Items.Add("The latest hunt", null, delegate { Pick(team, null); })).Checked = now == null;
        List<string> places = PlacesOf(team); if (places.Count > 0) menu.Items.Add(new ToolStripSeparator());
        foreach (string place in places) { string to = place; ((ToolStripMenuItem)menu.Items.Add(to.Replace("&", "&&"), null, delegate { Pick(team, to); })).Checked = string.Equals(to, now, StringComparison.OrdinalIgnoreCase); }
        menu.Show(this, new Point(part.Pick.X, part.Pick.Bottom));
    }

    // The place of the latest hunt of a team, or null when that is not known.
    internal string LatestPlace(int team)
    {
        foreach (var r in log.Runs) if (r.Index / Limits.TeamSize == team) return log.PlaceFor(r);
        return null;
    }

    // What 8 hours at a place cost the whole team, also when not all four are known there.
    internal double? TeamCost(int team, string place, double hours)
    {
        double sum = 0; int n = 0;
        for (int i = team * Limits.TeamSize; i < (team + 1) * Limits.TeamSize; i++) { double? v = CostAt(i, place); if (v != null) { sum += v.Value; n++; } }
        return n == 0 ? (double?)null : sum / n * Limits.TeamSize * hours;
    }

    internal void Pick(int team, string place) { Choose(team, place); if (PlaceChanged != null) PlaceChanged(); }

    // What an hour at this place cost this character, on average.
    double? CostAt(int index, string place)
    {
        double sum = 0, hours = 0;
        foreach (var r in log.Runs)
        {
            if (r.Index != index || !string.Equals(log.PlaceFor(r), place, StringComparison.OrdinalIgnoreCase)) continue;
            double? cost = SupplyLog.CostPerHour(r); if (cost == null) continue;
            double h = r.TotalXp.Value / r.XpHour.Value; sum += cost.Value * h; hours += h;
        }
        return hours > 0 ? sum / hours : (double?)null;
    }

    // Looking a picture up takes a moment, so each is looked up once.
    Good GoodOf(byte[] look)
    {
        string key = Convert.ToBase64String(look); Good g;
        if (!goods.TryGetValue(key, out g)) goods[key] = g = Goods.Of(look);
        return g;
    }

    // ---- What to buy ----

    // Cheap to call often: it only draws when something a person can see is different.
    public void Present(CharacterView[] kept, CharacterView[] live, string[] teamNames, PlannerSettings planner)
    {
        DateTime now = DateTime.Now; var all = new List<TeamPart>(); var key = new StringBuilder();
        for (int team = 0; team * Limits.TeamSize < kept.Length; team++)
        {
            var party = new Party(team, kept, live, planner, now); bool hunting = !party.InTown && party.End != null && party.End > now;
            var part = new TeamPart { Team = team, Name = team < teamNames.Length ? teamNames[team] : "Team " + (team + 1) };
            part.When = party.InTown ? "in town now" : hunting ? "home at " + Say.Clock(party.End.Value, now) : party.End != null ? "home since " + Say.Clock(party.End.Value, now) : "";
            string place; part.Chosen = chosen.TryGetValue(team, out place); part.Where = place ?? "The latest hunt";
            int timed; double? own = HoursNow(party, kept, planner, now, out timed, out part.Least); part.Own = own; part.Home = party.Over(now);
            part.Time = own != null ? HoursText(own.Value) + (timed == Limits.TeamSize ? "" : " (" + timed + " of " + Limits.TeamSize + ")") : party.Over(now) ? "not known" : "still hunting"; part.Hours = OwnTime && own != null ? own.Value : SupplyLog.Hours;
            for (int i = team * Limits.TeamSize; i < Math.Min(kept.Length, (team + 1) * Limits.TeamSize); i++)
            {
                Card c = One(kept[i], party, now, place, part); part.Cards.Add(c); part.Size++;
                if (c.Buy != null) { part.Buy += c.Buy.Value; part.BuyKnown++; part.More |= c.More; }
                if (c.Hunt != null) { part.Hunt += c.Hunt.Value; part.HuntKnown++; }
                key.Append(c.Name).Append(c.Blessed).Append(c.SeenAt).Append(c.Color.ToArgb()).Append(c.Says).Append(c.Enough).Append(Say.Short(c.Buy, false)).Append(Say.Short(c.Hunt, false)).Append(Say.Short(c.Gold, false));
                foreach (var one in c.Items) key.Append('|').Append(one.Name).Append(one.Buy).Append(Say.Short(one.Cost, false));
            }
            if (!part.Chosen && part.Before != null) part.Where = part.Before;
            key.Append(part.Name).Append(part.When).Append(part.Where).Append(part.Time).Append(part.Home).Append(part.Least).Append(part.Hours).Append(OwnTime).Append('\n'); all.Add(part);
        }
        // The same as before: then the old ones stay, because they know where they were drawn, for the mouse.
        if (key.ToString() == shown) return;
        parts = all; shown = key.ToString(); Invalidate();
    }

    internal static string HoursText(double hours)
    {
        int minutes = (int)Math.Round(hours * 60);
        return minutes % 60 != 0 ? Say.Length(TimeSpan.FromMinutes(minutes)) : minutes == 60 ? "1 hour" : minutes / 60 + " hours";
    }

    Card One(CharacterView c, Party party, DateTime now, string place, TeamPart part)
    {
        double hours = part.Hours; var card = new Card { Index = c.Index, Hours = hours, Name = c.Name, Color = c.Color, Gold = c.Gold, Blessed = c.Blessed, SeenAt = c.InTown && c.StoredAt != null ? c.StoredAt : c.Hunt == null ? (DateTime?)null : c.Hunt.At };
        HuntRun latest = log.Latest(c.Index); // after a load in town the numbers of the hunt are only in the log
        double? hourly = place != null ? CostAt(c.Index, place) : c.Hunt != null || latest == null ? SupplyLog.CostPerHour(c.Hunt) : SupplyLog.CostPerHour(latest);
        SupplyNeed need = NeedOf(c.Index, place);
        if (place == null && need.Earlier)
        {
            // The present hunt was loaded only once, so the amounts are those of the hunt before. Then its cost and its place count.
            HuntRun before = log.RunAt(c.Index, need.To); hourly = before == null ? null : SupplyLog.CostPerHour(before);
            string there = log.PlaceFor(before); if (part.Before == null && !string.Equals(there, LatestPlace(part.Team), StringComparison.OrdinalIgnoreCase)) part.Before = there ?? "The hunt before";
        }
        if (hourly != null) card.Hunt = hourly * hours; string doing = Doing(c.Index);
        if (need.Lines.Count == 0)
        {
            card.Says = doing != null ? "" : place != null && need.Unused == 0 ? "Supplies were not loaded twice in a hunt there." : need.First == null ? "No supplies saved yet. Click to load them." : need.Unused > 0 ? "Nothing was used." : "First load " + Say.Clock(need.First.Value, now) + ". Load again after 10 minutes.";
        }
        else
        {
            card.Known = true; card.Loaded = need.Loaded;
            // The hunt goes on after the last load, and uses more until they are home.
            DateTime? home = party.TownAt == null || party.End < party.TownAt ? party.End : party.TownAt;
            double more = home == null || home <= need.Loaded ? 0 : (home.Value - need.Loaded).TotalHours;
            // Where a price is not known, the unknown supplies share what the hunt cost beyond the known ones.
            double known = 0, units = 0;
            foreach (var l in need.Lines) { Good g = GoodOf(l.Look); if (g != null && g.Price > 0) known += l.PerHour * g.Price; else units += l.PerHour; }
            double? rest = hourly == null || units <= 0 || hourly <= known ? (double?)null : Math.Max(0, hourly.Value - known) / units;
            bool complete = true; double sum = 0;
            foreach (var l in need.Lines)
            {
                Good g = GoodOf(l.Look); int buy = SupplyLog.Round(l.PerHour * hours);
                if (l.Now != null) buy = SupplyLog.Round(Math.Max(0, l.PerHour * hours - Math.Max(0, l.Now.Value - l.Using * more)));
                if (buy <= 0) { card.Enough++; continue; }
                double? price = g != null && g.Price > 0 ? g.Price : rest, cost = price * buy;
                if (l.Now != null) { if (cost == null) complete = false; else sum += cost.Value; }
                card.Items.Add(new Item { Look = l.Look, Name = g == null ? null : g.Name, Buy = buy, Cost = cost, AtLeast = l.RanOut, Unseen = l.Now == null }); // Unseen: not in the last load, so nobody knows how many it has
            }
            card.Buy = sum; card.More = !complete; // a supply without a known price is left out of the sum, and a plus says so
            card.Items.Sort(delegate(Item x, Item y) { int by = (y.Cost ?? 0).CompareTo(x.Cost ?? 0); return by != 0 ? by : y.Buy.CompareTo(x.Buy); });
            if (card.Items.Count == 0) card.Says = "Has enough of everything for " + HoursText(hours) + ".";
        }
        card.Short = card.Buy != null && card.Gold != null && card.Gold < card.Buy;
        if (doing != null) card.Says = doing;
        return card;
    }

    // ---- Drawing ----

    internal Bitmap Picture(byte[] look)
    {
        string key = Convert.ToBase64String(look); Bitmap b;
        if (!pictures.TryGetValue(key, out b)) pictures[key] = b = SupplyLog.Picture(look);
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < S(500) || Height < S(250) || parts.Count == 0) return; // while the window is being minimized
        Graphics g = e.Graphics; int gap = S(4), pad = S(12), top = S(34);
        Ink.Write(g, "What to buy for " + (OwnTime ? "the time they have" : SupplyLog.Hours + " hours of hunting"), title, new Rectangle(pad, 0, S(330), top), Theme.Text, -1);
        Ink.Write(g, "Estimated for the moment they come home. Pick a place to see what it takes there. Click a character or a team to load it again.", small, new Rectangle(pad + S(290), S(1), Width - pad * 2 - S(290) - S(210), top), Theme.Dim, -1);
        string keep = Pinned() ? "Hide the small window" : "Keep on top of the games"; int wideKeep = Ink.Wide(keep, normal) + S(24);
        pin = new Rectangle(Width - gap / 2 - wideKeep, S(5), wideKeep, S(24)); Ink.Fill(g, hot == Pin ? Ink.Grip : Theme.Btn, pin); Ink.Write(g, keep, normal, pin, Theme.Text, 0);
        int high = (Height - top) / parts.Count, head = S(32);
        for (int t = 0; t < parts.Count; t++)
        {
            TeamPart p = parts[t]; int y = top + t * high;
            p.Head = new Rectangle(gap / 2, y, Width - gap, head - S(2)); Color ink = OverviewPage.TeamColor(p.Team);
            Ink.Fill(g, hot == -1 - p.Team ? Ink.Grip : Theme.Btn, p.Head); if (parts.Count > 1) Ink.Fill(g, ink, new Rectangle(p.Head.X, p.Head.Y, S(5), p.Head.Height));
            int x = p.Head.X + S(16), w = Ink.Wide(p.Name, strong);
            Ink.Write(g, p.Name, strong, new Rectangle(x, p.Head.Y, w, p.Head.Height), Theme.Text, -1);
            Ink.Write(g, p.When, small, new Rectangle(x + w + S(12), p.Head.Y + S(1), S(150), p.Head.Height), Theme.Dim, -1);
            string where = p.Where + "  ▾";
            p.Pick = new Rectangle(Math.Max(p.Head.X + S(250), x + w + S(170)), p.Head.Y + S(3), Ink.Wide(where, normal) + S(24), p.Head.Height - S(6));
            Ink.Fill(g, hot == -50 - p.Team ? Ink.Grip : Theme.Bar, p.Pick); Ink.Write(g, where, normal, p.Pick, p.Chosen ? Theme.Gold : Theme.Text, 0);
            string buy = p.BuyText.StartsWith("about") ? "Resupply " + p.BuyText : p.BuyText == "" ? "" : "Nothing to buy", hunt = p.HuntKnown == 0 ? "" : HoursText(p.Hours) + " cost about " + Say.Short(p.Hunt, false) + Of(p.HuntKnown, p.Size);
            int right = p.Head.Right - pad, wide = Ink.Wide(buy, strong);
            Ink.Write(g, buy, strong, new Rectangle(right - wide, p.Head.Y, wide, p.Head.Height), Theme.Gold, 1);
            Ink.Write(g, hunt, normal, new Rectangle(p.Pick.Right + S(8), p.Head.Y, right - wide - S(28) - p.Pick.Right - S(8), p.Head.Height), Theme.Dim, 1);
            for (int i = 0; i < p.Cards.Count; i++)
            {
                int left = i * Width / p.Cards.Count + gap / 2, r = (i + 1) * Width / p.Cards.Count - gap / 2;
                p.Cards[i].Place = Rectangle.FromLTRB(left, y + head, r, y + high - gap);
                DrawCard(g, p.Cards[i]);
            }
        }
    }

    static string Of(int known, int size) { return known == size ? "" : " (" + known + " of " + size + ")"; }

    void DrawCard(Graphics g, Card c)
    {
        Rectangle r = c.Place; int pad = S(12), foot = S(28), line = S(23), y = r.Y + S(30);
        Ink.Fill(g, hot == c.Index ? Ink.Hover : Theme.Bar, r); Ink.Fill(g, c.Color, new Rectangle(r.X, r.Y, S(4), r.Height));
        string gold = c.Gold == null ? "" : "has " + Say.Short(c.Gold, false) + " gold"; int beside = Ink.Wide(gold, small);
        Ink.Write(g, c.Name, strong, new Rectangle(r.X + pad, r.Y + S(3), r.Width - 2 * pad - beside - S(8), S(24)), Theme.Text, -1);
        Ink.Write(g, gold, small, new Rectangle(r.Right - pad - beside, r.Y + S(4), beside, S(24)), c.Short ? Ink.Warn : Theme.Dim, 1);

        int bottom = r.Bottom - foot, fits = Math.Max(0, (bottom - y) / line);
        if (c.Says != "" || c.Items.Count == 0)
            Ink.Write(g, c.Says, normal, new Rectangle(r.X + pad, y, r.Width - 2 * pad, Math.Max(line, Math.Min(line * 2, bottom - y))), Doing(c.Index) != null ? Theme.Gold : Theme.Dim, -1);
        else
        {
            // When not everything fits, the last line says how much more there is.
            int show = c.Items.Count <= fits ? c.Items.Count : Math.Max(0, fits - 1); double rest = 0;
            for (int i = show; i < c.Items.Count; i++) rest += c.Items[i].Cost ?? 0;
            for (int i = 0; i < show; i++, y += line)
            {
                Item one = c.Items[i]; string cost = one.Cost == null ? Say.Nothing : Say.Short(one.Cost, false), buy = one.Buy.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture) + (one.AtLeast ? "+" : "");
                Ink.Fill(g, Ink.Line, new Rectangle(r.X + pad, y, r.Width - 2 * pad, 1));
                g.DrawImage(Picture(one.Look), new Rectangle(r.X + pad, y + S(2), S(20), S(20)));
                int costs = S(62), count = S(66), at = r.X + pad + S(28);
                Ink.Write(g, buy, title, new Rectangle(at, y, count, line), Theme.Text, 1);
                Ink.Write(g, (one.Name ?? "") + (one.Unseen ? " (not seen in town)" : ""), small, new Rectangle(at + count + S(10), y, r.Right - pad - costs - at - count - S(14), line), Theme.Dim, -1);
                Ink.Write(g, cost, normal, new Rectangle(r.Right - pad - costs, y, costs, line), Theme.Dim, 1);
            }
            if (show < c.Items.Count)
            {
                Ink.Write(g, "and " + (c.Items.Count - show) + " more", small, new Rectangle(r.X + pad + S(28), y, S(120), line), Theme.Dim, -1);
                Ink.Write(g, Say.Short(rest, false), normal, new Rectangle(r.Right - pad - S(62), y, S(62), line), Theme.Dim, 1);
            }
        }
        // Below: what the list costs. In the warning colour when there is less gold than that.
        Ink.Fill(g, Ink.Line, new Rectangle(r.X + pad, bottom, r.Width - 2 * pad, 1));
        string sum = !(c.Buy > 0) ? "" : "about " + Say.Short(c.Buy, false) + (c.More ? "+" : ""), hunt = c.Hunt == null ? "" : HoursText(c.Hours) + ": about " + Say.Short(c.Hunt, false);
        Ink.Write(g, hunt, small, new Rectangle(r.X + pad, bottom, r.Width / 2, foot), Theme.Dim, -1);
        Ink.Write(g, sum, strong, new Rectangle(r.X + r.Width / 2, bottom, r.Width / 2 - pad, foot), c.Short ? Ink.Warn : Theme.Gold, 1);
    }

    // ---- Mouse ----

    int At(Point at)
    {
        if (pin.Contains(at)) return Pin;
        foreach (var p in parts) { if (p.Pick.Contains(at)) return -50 - p.Team; if (p.Head.Contains(at)) return -1 - p.Team; foreach (var c in p.Cards) if (c.Place.Contains(at)) return c.Index; }
        return -100;
    }

    void Heat(int now)
    {
        if (now == hot) return;
        hot = now; Cursor = hot > -100 ? Cursors.Hand : Cursors.Default; Invalidate();
        tips.SetToolTip(this, hot == -100 ? null : hot == Pin ? "A small window with this list that stays on top, also when the dashboard is minimized" : hot <= -50 ? "Pick where this team goes next" : hot < 0 ? "Click to load all four of this team again" : "Click to load this character again");
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Heat(At(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(-100); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int at = e.Button == MouseButtons.Left ? At(e.Location) : -100;
        if (at == Pin) { if (PinClicked != null) PinClicked(); Invalidate(); return; }
        if (at <= -50 && at > -100) { ShowPlaces(parts.Find(delegate(TeamPart p) { return p.Team == -50 - at; })); return; }
        if (at >= 0 && CharacterClicked != null) CharacterClicked(at); else if (at < 0 && at > -100 && TeamClicked != null) TeamClicked(-1 - at);
    }
}
