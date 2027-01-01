// Remembers the supplies of each character at every load, and works out from two of them how much an 8 hour hunt needs.
// Supplies have no names in the game, only a little picture, so that is kept too, once for each kind.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

// What one character needs.
public class SupplyNeed
{
    public class Line { public byte[] Look; public int? Now; public double PerHour; public int Need, Missing; public bool RanOut; public double Using; internal int Last; } // RanOut: none was left, so it is at least this much
    public readonly List<Line> Lines = new List<Line>();   // what is used, the most needed first
    public int Unused;                       // kinds it carries and did not use
    public int Unsure;                       // kinds that could not be found again for certain
    public DateTime From, To;                // the two loads it was worked out from
    public DateTime Loaded;                  // when "Now" was counted
    public bool Earlier;                     // they are from a hunt before the present one
    public DateTime? First;                  // nothing to compare yet: when the first load of this hunt was, or null without any
}

public class SupplyLog
{
    public const int Hours = 8;              // the longest hunt
    const int Least = 10;                    // minutes between two loads before they tell anything
    const int Most = 80, Days = 14;          // readings kept for each character

    class Reading { public DateTime At; public DateTime? Start; public List<SupplyItem> Items = new List<SupplyItem>(); } // Start: of the hunt, or null at home

    readonly string path;
    readonly List<Reading>[] all = new List<Reading>[Limits.Games];
    public int Version { get; private set; }

    // Where a character hunted at that moment, or null when that is not known.
    public Func<int, DateTime, string> PlaceOf = delegate { return null; };
    // Which hunt of the log was going on at that moment, or null.
    public Func<int, DateTime, HuntRun> HuntOf = delegate { return null; };

    SupplyLog(string folder) { path = Path.Combine(folder, "supplies.xml"); for (int i = 0; i < all.Length; i++) all[i] = new List<Reading>(); }

    // Takes over what was read in a load. Reading again within the same load replaces the one before.
    public void Add(int index, HuntSnapshot s)
    {
        if (s.Items == null || s.Items.Count == 0 || index < 0 || index >= all.Length) return;
        var r = new Reading { At = s.At, Items = s.Items };
        if (!s.InTown) { if (s.XpHour == null || s.TotalXp == null || s.XpHour <= 0) return; r.Start = s.At.AddMinutes(-HuntNow.Age(s)); }
        List<Reading> list = all[index];
        if (list.Count > 0 && (r.At - list[list.Count - 1].At).TotalSeconds < 60) list.RemoveAt(list.Count - 1);
        list.Add(r); Repair(list);
        Tidy(index, r.At);
        Version++; Save();
    }

    // Some games never draw the pictures of a few supplies during a hunt, but in town they do. So they are taken from the load in town
    // that is nearest: those of about the same number belong together, and when just one is left over on both sides, those two do.
    static void Repair(List<Reading> list)
    {
        foreach (Reading r in list)
        {
            if (r.Start == null) continue;
            // An earlier guess is made again: a later load in town can know better.
            for (int i = 0; i < r.Items.Count; i++) if (r.Items[i].Seen != null) r.Items[i] = new SupplyItem { Look = r.Items[i].Seen, Count = r.Items[i].Count };
            var blank = new List<int>(); for (int i = 0; i < r.Items.Count; i++) if (r.Items[i].Count > 0 && Empty(r.Items[i].Look)) blank.Add(i);
            if (blank.Count == 0) continue;
            Reading home = null;
            foreach (Reading h in list)
                if (h.Start == null && !h.Items.Exists(delegate(SupplyItem x) { return Empty(x.Look); }) && (home == null || Math.Abs((h.At - r.At).TotalMinutes) < Math.Abs((home.At - r.At).TotalMinutes))) home = h;
            if (home == null) continue;
            var left = home.Items.FindAll(delegate(SupplyItem x) { return HuntReader.FindLook(x.Look, r.Items) < 0; });
            if (left.Count != blank.Count) continue;
            var pairs = new Dictionary<int, SupplyItem>();
            foreach (int i in blank)
            {
                int count = r.Items[i].Count; Predicate<SupplyItem> near = delegate(SupplyItem x) { return Math.Abs(x.Count - count) <= Math.Max(3, count * 0.03); };
                var same = left.FindAll(near); if (same.Count != 1) continue;
                int others = 0; foreach (int k in blank) if (Math.Abs(same[0].Count - r.Items[k].Count) <= Math.Max(3, r.Items[k].Count * 0.03)) others++;
                if (others == 1) pairs[i] = same[0];
            }
            foreach (var x in pairs.Values) left.Remove(x);
            blank.RemoveAll(delegate(int i) { return pairs.ContainsKey(i); });
            // More than there was at home before the hunt: then it was bought after that load, and could be anything.
            if (blank.Count == 1 && left.Count == 1 && (home.At > r.At || r.Items[blank[0]].Count <= left[0].Count * 1.1 + 5)) pairs[blank[0]] = left[0];
            foreach (var p in pairs) r.Items[p.Key] = new SupplyItem { Look = p.Value.Look, Seen = r.Items[p.Key].Look, Count = r.Items[p.Key].Count };
        }
    }

    // Old loads go, except the first and the last of the two newest hunts at each place: they tell what 8 hours there need.
    void Tidy(int index, DateTime now)
    {
        List<Reading> list = all[index]; var keep = new HashSet<Reading>(); var hunts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int end = list.Count - 1; end >= 0; )
        {
            if (list[end].Start == null) { end--; continue; }
            int first = end; while (first > 0 && SameHunt(index, list[first - 1], list[end])) first--;
            string place = (list[end].At - list[first].At).TotalMinutes < Least ? null : PlaceOf(index, list[end].At);
            if (!string.IsNullOrEmpty(place)) { int n; hunts.TryGetValue(place, out n); if (n < 2) { hunts[place] = n + 1; keep.Add(list[first]); keep.Add(list[end]); } }
            end = first - 1;
        }
        int recent = 0;
        for (int i = list.Count - 1; i >= 0; i--) if (++recent > Most || (now - list[i].At).TotalDays > Days) if (!keep.Contains(list[i])) list.RemoveAt(i);
    }

    // Which supply of b is which of a: for each of a its place in b, or -1 when that is not certain. The game moves the supplies in use
    // to the front, so the place says nothing. The pictures say it, when both find each other. Some games show a few empty pictures;
    // what is left over then is told by its number, but only when as many are left over on both sides.
    // hunt: a and b are from the same hunt, where a number hardly ever goes up.
    static int[] Match(List<SupplyItem> a, List<SupplyItem> b, bool hunt)
    {
        var to = new int[a.Count]; var taken = new bool[b.Count];
        for (int i = 0; i < to.Length; i++)
        {
            to[i] = -1; if (Empty(a[i].Look)) continue;
            int j = HuntReader.FindLook(a[i].Look, b);
            if (j < 0 || taken[j] || Empty(b[j].Look) || HuntReader.FindLook(b[j].Look, a) != i || hunt && b[j].Count > a[i].Count * 1.1 + 5) continue;
            to[i] = j; taken[j] = true;
        }
        // The same number and nobody else has it: not used in between.
        for (int i = 0; i < to.Length; i++)
        {
            if (to[i] >= 0) continue;
            int found = -1, many = 0; for (int j = 0; j < b.Count; j++) if (!taken[j] && b[j].Count == a[i].Count) { found = j; many++; }
            for (int k = 0; k < to.Length; k++) if (k != i && to[k] < 0 && a[k].Count == a[i].Count) many++;
            if (many == 1) { to[i] = found; taken[found] = true; }
        }
        if (!hunt) return to;
        var restA = new List<int>(); var restB = new List<int>();
        for (int i = 0; i < to.Length; i++) if (to[i] < 0) restA.Add(i);
        for (int j = 0; j < b.Count; j++) if (!taken[j]) restB.Add(j);
        if (restA.Count != restB.Count || restA.Count > 3) return to;
        restA.Sort(delegate(int x, int y) { return a[y].Count.CompareTo(a[x].Count); }); restB.Sort(delegate(int x, int y) { return b[y].Count.CompareTo(b[x].Count); });
        for (int k = 0; k < restA.Count; k++) if (b[restB[k]].Count > a[restA[k]].Count) return to;
        for (int k = 0; k < restA.Count; k++) to[restA[k]] = restB[k];
        return to;
    }

    // Nothing but background inside the frame of its tile. Each colour has its own background, so they are looked at apart.
    static bool Empty(byte[] look)
    {
        for (int c = 0; c < 3; c++)
        {
            int low = 255, high = 0;
            for (int y = 4; y < Side - 4; y++) for (int x = 4; x < Side - 4; x++) { int v = look[(y * Side + x) * 3 + c]; low = Math.Min(low, v); high = Math.Max(high, v); }
            if (high - low > 24) return false;
        }
        return true;
    }

    bool SameHunt(int index, Reading a, Reading b)
    {
        if (a.Start == null || b.Start == null) return false;
        // The log follows a hunt from reading to reading, so it knows better than the start worked out from a rounded XP/hour.
        HuntRun one = HuntOf(index, a.At), two = HuntOf(index, b.At); if (one != null && two != null) return one == two;
        return HuntNow.SameStart(0, (a.At - a.Start.Value).TotalMinutes, (b.Start.Value - a.Start.Value).TotalMinutes, (b.At - b.Start.Value).TotalMinutes);
    }

    // From the first and the last load of its present hunt, or else of the last hunt that was loaded twice. What was found in the
    // hunt counts as well: only what really goes down has to be brought along.
    public SupplyNeed Need(int index)
    {
        List<Reading> list = all[index]; var need = new SupplyNeed(); bool newest = true;
        for (int end = list.Count - 1; end >= 0; )
        {
            if (list[end].Start == null) { end--; continue; }
            int first = end; while (first > 0 && SameHunt(index, list[first - 1], list[end])) first--;
            Reading a = list[first], b = list[end];
            if (newest) need.First = a.At;
            if ((b.At - a.At).TotalMinutes < Least) a = AtStart(index, list, first, b) ?? a;
            if ((b.At - a.At).TotalMinutes >= Least) { Fill(index, need, a, b, list[list.Count - 1]); need.Earlier = !newest; NewKinds(index, need, a, b, null); return need; }
            newest = false; end = first - 1;
        }
        return need;
    }

    // One load in a hunt can be enough: what they had in town before it is what they began with. But something may have been bought,
    // sold or collected after that load. So it only counts when nothing went up, and when what was used, times its price, is what the
    // game says the hunt cost. first: the first load of the hunt. The result is as if it had been loaded at the start, or null.
    Reading AtStart(int index, List<Reading> list, int first, Reading b)
    {
        if (first == 0 || list[first - 1].Start != null || list[first].Start == null) return null;
        Reading home = list[first - 1]; DateTime start = list[first].Start.Value; double hours = (b.At - start).TotalHours;
        if (home.At > start.AddMinutes(1) || hours * 60 < Least) return null;
        HuntRun run = HuntOf(index, b.At); double? cost = run == null ? null : CostPerHour(run); if (cost == null) return null;
        int[] then = Match(home.Items, b.Items, false); double used = 0;
        for (int i = 0; i < home.Items.Count; i++)
        {
            if (then[i] < 0) { if (home.Items[i].Count > 0) return null; continue; }
            int gone = home.Items[i].Count - b.Items[then[i]].Count; if (gone < 0) return null;
            if (gone == 0) continue;
            Good g = Goods.Of(home.Items[i].Look); if (g == null || g.Price <= 0) return null;
            used += gone * (double)g.Price;
        }
        double off = used / hours / cost.Value; if (off < 0.8 || off > 1.25) return null;
        return new Reading { At = start, Start = start, Items = home.Items };
    }

    // When the first supply runs out at the pace of the present hunt, counted from the last load. When that was loaded only once, the
    // pace of the hunt before counts, if that was at the same place. Null when it is not known.
    public DateTime? Until(int index)
    {
        List<Reading> list = all[index]; if (list.Count == 0 || list[list.Count - 1].Start == null) return null;
        SupplyNeed need = Need(index); if (need.Lines.Count == 0) return null;
        if (need.Earlier) { string here = PlaceOf(index, need.Loaded); if (string.IsNullOrEmpty(here) || !string.Equals(here, PlaceOf(index, need.To), StringComparison.OrdinalIgnoreCase)) return null; }
        double? least = null;
        foreach (var l in need.Lines)
        {
            if (l.Now == null) return null; // it could be this one
            double hours = l.Now.Value / l.PerHour; if (least == null || hours < least) least = hours;
        }
        return least == null ? (DateTime?)null : need.Loaded.AddHours(least.Value);
    }

    // The same for one place: the newest hunt there that was followed for half an hour, or else the longest one. What is left at
    // home still comes from the last load, and Using says how fast the present hunt takes from it.
    public SupplyNeed Need(int index, string place)
    {
        SupplyNeed present = Need(index); if (string.IsNullOrEmpty(place)) return present;
        List<Reading> list = all[index]; var need = new SupplyNeed(); Reading a = null, b = null;
        for (int end = list.Count - 1; end >= 0; )
        {
            if (list[end].Start == null) { end--; continue; }
            int first = end; while (first > 0 && SameHunt(index, list[first - 1], list[end])) first--;
            if (string.Equals(PlaceOf(index, list[end].At), place, StringComparison.OrdinalIgnoreCase))
            {
                if (need.First == null) need.First = list[first].At;
                double minutes = (list[end].At - list[first].At).TotalMinutes;
                Reading begin = list[first];
                if (minutes < Least) { Reading town = AtStart(index, list, first, list[end]); if (town != null) { begin = town; minutes = (list[end].At - town.At).TotalMinutes; } }
                if (minutes >= Least && (a == null || minutes > (b.At - a.At).TotalMinutes)) { a = begin; b = list[end]; }
                if (minutes >= 30) break;
            }
            end = first - 1;
        }
        if (a == null) return need;
        Fill(index, need, a, b, list[list.Count - 1]);
        // Loaded only once so far, the present hunt does not tell how fast it uses them: then as fast as in the hunt found here.
        if (present.Lines.Count > 0 && !present.Earlier) foreach (var l in need.Lines) { l.Using = 0; if (l.Last >= 0) foreach (var p in present.Lines) if (p.Last == l.Last) l.Using = p.PerHour; }
        NewKinds(index, need, a, b, present);
        return need;
    }

    // ---- Another kind of ammunition or mana potion ----
    // Arrows and bolts take turns: when one kind is used up or put away, the next one goes at the same pace. So only the kind that is in
    // use now has to be bought, and as much of it as was used of all kinds together.

    static int CountOf(Reading r, Good kind) { int n = 0; foreach (var x in r.Items) if (Goods.Of(x.Look) == kind) n += x.Count; return n; }
    static List<Good> KindsIn(Reading r, bool mana) { var all = new List<Good>(); foreach (var x in r.Items) { Good g = Goods.Of(x.Look); if (g != null && (mana ? g.Mana : g.Ammo) && !all.Contains(g)) all.Add(g); } return all; }

    // The one kind it shoots now, by the newest two loads of a hunt between which any was used. Null when that is not certain.
    Good Shooting(int index)
    {
        List<Reading> list = all[index]; List<Good> newer = null;
        for (int i = list.Count - 1; i > 0; i--)
        {
            Reading a = list[i - 1], b = list[i]; if (!SameHunt(index, a, b)) { if (newer != null) break; continue; }
            List<Good> used = KindsIn(a, false).FindAll(delegate(Good g) { return CountOf(b, g) < CountOf(a, g); }); if (used.Count == 0) continue;
            if (newer != null) { newer.RemoveAll(delegate(Good g) { return used.Contains(g); }); return newer.Count == 1 ? newer[0] : null; } // both went down: the one that did not before is the new one
            if (used.Count == 1) return used[0];
            used.RemoveAll(delegate(Good g) { return CountOf(b, g) == 0; }); if (used.Count == 1) return used[0];
            newer = used;
        }
        return null;
    }

    // The mana potion it drinks now: the only one that went down in the newest hunt that tells, or one that was bought after that. Null when
    // that is not certain. few: with less than this, a potion was only found along the way and is no change.
    Good Drinking(int index, double few)
    {
        List<Reading> list = all[index];
        for (int i = list.Count - 1; i > 0; i--)
        {
            Reading a = list[i - 1], b = list[i];
            if (SameHunt(index, a, b))
            {
                List<Good> used = KindsIn(a, true).FindAll(delegate(Good g) { return CountOf(b, g) < CountOf(a, g); });
                if (used.Count > 0) return used.Count == 1 ? used[0] : null;
                continue;
            }
            if (a.Items.Exists(delegate(SupplyItem x) { return x.Count > 0 && Empty(x.Look); })) continue; // it could have been there already, without a picture
            List<Good> bought = KindsIn(b, true).FindAll(delegate(Good g) { return CountOf(a, g) == 0 && CountOf(b, g) >= few; });
            if (bought.Count > 0) return bought.Count == 1 ? bought[0] : null;
        }
        return null;
    }

    // Mana potions change at once, also before the first hunt with the new kind. Until that was loaded twice, it counts as many as of the old kind.
    void NewKinds(int index, SupplyNeed need, Reading a, Reading b, SupplyNeed present)
    {
        NewKind(index, need, a, b, present, Shooting(index), false);
        double hour = 0; foreach (Good g in KindsIn(a, true)) hour += Math.Max(0, CountOf(a, g) - CountOf(b, g)) / (b.At - a.At).TotalHours;
        if (hour > 0) NewKind(index, need, a, b, present, Drinking(index, hour), true);
        Spare(index, need);
    }

    // Another kind for the same weapon that lies ready takes over when the one in use is gone, so it counts as well. Less than an hour's
    // worth is only a rest of something from before.
    void Spare(int index, SupplyNeed need)
    {
        Reading last = all[index][all[index].Count - 1]; bool any = false;
        foreach (var l in need.Lines)
        {
            Good kind = Goods.Of(l.Look); if (kind == null || !kind.Ammo || l.Now == null) continue;
            foreach (Good g in KindsIn(last, false)) { int n = CountOf(last, g); if (g != kind && g.Bolt == kind.Bolt && n >= l.PerHour && !need.Lines.Exists(delegate(SupplyNeed.Line o) { return Goods.Of(o.Look) == g; })) { l.Now += n; any = true; } }
            l.Missing = Math.Max(0, l.Need - l.Now.Value);
        }
        if (any) Order(need);
    }

    void NewKind(int index, SupplyNeed need, Reading a, Reading b, SupplyNeed present, Good kind, bool mana)
    {
        if (kind == null) return;
        List<Good> old = KindsIn(a, mana).FindAll(delegate(Good g) { return g != kind && CountOf(b, g) < CountOf(a, g); }); if (old.Count == 0) return;
        double hours = (b.At - a.At).TotalHours, rate = Math.Max(0, CountOf(a, kind) - CountOf(b, kind)) / hours;
        foreach (Good g in old)
        {
            rate += (CountOf(a, g) - CountOf(b, g)) / hours;
            if (need.Lines.RemoveAll(delegate(SupplyNeed.Line l) { return Goods.Of(l.Look) == g; }) == 0 && need.Unsure > 0) need.Unsure--; // used up, so it could not be found again
        }
        List<Reading> list = all[index]; Reading last = list[list.Count - 1]; int k = last.Items.FindIndex(delegate(SupplyItem x) { return Goods.Of(x.Look) == kind; });
        SupplyNeed.Line line = need.Lines.Find(delegate(SupplyNeed.Line l) { return Goods.Of(l.Look) == kind; });
        if (line == null)
        {
            byte[] look = null; for (int i = list.Count - 1; i >= 0 && look == null; i--) { SupplyItem x = list[i].Items.Find(delegate(SupplyItem q) { return Goods.Of(q.Look) == kind; }); if (x != null) look = x.Look; }
            need.Lines.Add(line = new SupplyNeed.Line { Look = look, Last = k }); if (need.Unused > 0 && CountOf(a, kind) > 0) need.Unused--;
        }
        line.Now = k < 0 ? (int?)null : last.Items[k].Count; line.PerHour = line.Using = rate; line.Need = Round(rate * Hours); line.RanOut = false;
        line.Missing = line.Now == null ? 0 : Math.Max(0, line.Need - line.Now.Value);
        if (present != null && present.Lines.Count > 0 && !present.Earlier) { line.Using = 0; foreach (var p in present.Lines) if (Goods.Of(p.Look) == kind) line.Using = p.PerHour; }
        Order(need);
    }

    void Fill(int index, SupplyNeed need, Reading a, Reading b, Reading last)
    {
        need.From = a.At; need.To = b.At; need.Loaded = last.At; double hours = (b.At - a.At).TotalHours;
        int[] then = Match(a.Items, b.Items, true), now = b == last ? null : Match(b.Items, last.Items, SameHunt(index, b, last));
        for (int i = 0; i < a.Items.Count; i++)
        {
            int j = then[i], had = a.Items[i].Count;
            if (j < 0) { need.Unsure++; continue; }
            int left = b.Items[j].Count, k = now == null ? j : now[j];
            if (left >= had) { need.Unused++; continue; }
            double rate = (had - left) / hours; int whole = Round(rate * Hours); int? has = k < 0 ? (int?)null : last.Items[k].Count;
            byte[] look = !Empty(a.Items[i].Look) ? a.Items[i].Look : !Empty(b.Items[j].Look) ? b.Items[j].Look : k >= 0 ? last.Items[k].Look : a.Items[i].Look;
            need.Lines.Add(new SupplyNeed.Line { Look = look, Now = has, PerHour = rate, Need = whole, Missing = has == null ? 0 : Math.Max(0, whole - has.Value), RanOut = left == 0, Using = rate, Last = k });
        }
        Order(need);
    }
    static void Order(SupplyNeed need) { need.Lines.Sort(delegate(SupplyNeed.Line x, SupplyNeed.Line y) { int by = (y.Missing > 0).CompareTo(x.Missing > 0); return by != 0 ? by : y.Need.CompareTo(x.Need); }); }
    // Always up, and to a round number, because nobody buys 4,387 potions.
    public static int Round(double v)
    {
        double step = v < 50 ? 1 : v < 500 ? 5 : v < 5000 ? 10 : 100;
        return (int)(Math.Ceiling(v / step - 1e-9) * step);
    }

    // What the supplies of a hunt cost in an hour: the game shows the loot, and the profit with the supplies taken off.
    public static double? CostPerHour(HuntSnapshot h)
    {
        double age = h == null ? 0 : HuntNow.Age(h);
        if (age < 5 || h.Loot == null || h.ProfitHour == null) return null;
        double cost = h.Loot.Value / age * 60 - h.ProfitHour.Value; return cost > 0 ? cost : (double?)null;
    }

    // The same from the list of hunts, which remembers the last numbers of each.
    public static double? CostPerHour(HuntRun r)
    {
        if (r.Loot == null || r.ProfitHour == null || !(r.XpHour > 0) || r.TotalXp == null) return null;
        double hours = r.TotalXp.Value / r.XpHour.Value; if (hours < 1 / 6.0) return null;
        double cost = r.Loot.Value / hours - r.ProfitHour.Value; return cost > 0 ? cost : (double?)null;
    }

    // ---- The little pictures ----

    public const int Side = 20;

    public static Bitmap Picture(byte[] look)
    {
        var b = new Bitmap(Side, Side, PixelFormat.Format24bppRgb);
        BitmapData d = b.LockBits(new Rectangle(0, 0, Side, Side), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try { for (int y = 0; y < Side; y++) System.Runtime.InteropServices.Marshal.Copy(look, y * Side * 3, IntPtr.Add(d.Scan0, y * d.Stride), Side * 3); }
        finally { b.UnlockBits(d); }
        return b;
    }

    // ---- File ----

    static readonly CultureInfo En = CultureInfo.InvariantCulture;
    static readonly DateTime Zero = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static string Seconds(DateTime t) { return ((long)(t.ToUniversalTime() - Zero).TotalSeconds).ToString(En); }
    static DateTime Time(string s) { return Zero.AddSeconds(long.Parse(s, En)).ToLocalTime(); }

    void Save()
    {
        try
        {
            string tmp = path + ".tmp";
            using (var w = XmlWriter.Create(tmp, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
            {
                w.WriteStartElement("supplies"); w.WriteAttributeString("version", "1");
                var kinds = new Dictionary<string, int>();
                foreach (var list in all) foreach (Reading r in list) foreach (var item in r.Items)
                {
                    string look = Convert.ToBase64String(item.Seen ?? item.Look); if (kinds.ContainsKey(look)) continue;
                    kinds[look] = kinds.Count; w.WriteElementString("kind", look);
                }
                for (int i = 0; i < all.Length; i++)
                    foreach (Reading r in all[i])
                    {
                        // "kind:count kind:count", in the order of the game
                        var s = new StringBuilder(); foreach (var item in r.Items) s.Append(s.Length == 0 ? "" : " ").Append(kinds[Convert.ToBase64String(item.Seen ?? item.Look)].ToString(En)).Append(':').Append(item.Count.ToString(En));
                        w.WriteStartElement("load"); w.WriteAttributeString("index", i.ToString(En)); w.WriteAttributeString("at", Seconds(r.At));
                        if (r.Start != null) w.WriteAttributeString("start", Seconds(r.Start.Value));
                        w.WriteString(s.ToString()); w.WriteEndElement();
                    }
                w.WriteEndElement();
            }
            SafeFile.Swap(tmp, path);
        }
        catch (Exception ex) { Diary.Note("the supplies could not be saved: " + ex.Message); }
    }

    public static SupplyLog Load(string folder)
    {
        var log = new SupplyLog(folder);
        if (!File.Exists(log.path)) return log;
        try
        {
            var doc = new XmlDocument(); doc.Load(log.path);
            var kinds = new List<byte[]>();
            foreach (XmlElement e in doc.DocumentElement.SelectNodes("kind")) { byte[] look = Convert.FromBase64String(e.InnerText); if (look.Length != Side * Side * 3) throw new FormatException("a picture has another size"); kinds.Add(look); }
            foreach (XmlElement e in doc.DocumentElement.SelectNodes("load"))
            {
                int index = int.Parse(e.GetAttribute("index"), En); string start = e.GetAttribute("start");
                var r = new Reading { At = Time(e.GetAttribute("at")), Start = start == "" ? (DateTime?)null : Time(start) };
                foreach (string part in e.InnerText.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] two = part.Split(':'); int kind = int.Parse(two[0], En);
                    if (kind < 0 || kind >= kinds.Count) throw new FormatException("an unknown kind");
                    r.Items.Add(new SupplyItem { Look = kinds[kind], Count = int.Parse(two[1], En) });
                }
                if (index >= 0 && index < log.all.Length) log.all[index].Add(r);
            }
        }
        catch (Exception ex)
        {
            // Kept for inspection; the next loads start a new file.
            Diary.Note("the saved supplies could not be read: " + ex.Message);
            try { File.Copy(log.path, log.path + ".bad", true); } catch (Exception) { }
            log = new SupplyLog(folder);
        }
        foreach (var list in log.all) Repair(list);
        return log;
    }
}
