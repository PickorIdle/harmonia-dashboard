// Remembers the numbers read from the games: readings for the graphs and a list of hunts, kept in one small file.
// Everything here is called from the dashboard's own thread.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

// One hunt of one character. Rates and totals are the last ones the game showed during the hunt.
public class HuntRun
{
    public int Index;
    public string Name;
    public DateTime Start, End;              // first and last reading of this hunt; with hourly readings the start is worked out
    public double? TotalXp, Loot, XpHour, ProfitHour;
    public int? FirstLevel, Level;           // the first and the last level that was read during this hunt
    public string Place;                     // the name of the hunting place, or null when it was never read
    public bool Fixed;                       // the user said which place it was: what is read later does not change that
    public bool Event;                       // during a double XP event: its XP says nothing about the place
    internal double? Zero;                   // all XP the character had when this hunt began, by its level bar: good to half a percent of a level
    internal Carried Before;                 // the statistics of the game were reset during this hunt: what it had earned until then
}

// What a hunt had earned when its statistics in the game were reset, so that later readings can be counted on.
class Carried
{
    public DateTime At;                      // when the game began to count again
    public double Xp, Minutes;               // earned until then, and how long the hunt went on by then
    public double? Loot, Profit;
    public double Raw; public DateTime RawAt; // the last total XP as the game showed it, and when
}

public class HuntLog
{
    const long Minute = 60, Hour = 3600, Day = 86400;
    const long KeepReadings = 30 * Day, KeepRuns = 730 * Day;

    // A reading with its moment in seconds, because working that out from a DateTime again and again is slow.
    class Entry { public long T; public HuntSnapshot S; }

    readonly string folder;
    readonly SortedDictionary<int, List<Entry>> readings = new SortedDictionary<int, List<Entry>>(); // oldest first
    readonly List<HuntRun> runs = new List<HuntRun>();                                               // oldest first
    readonly Dictionary<int, long> thinned = new Dictionary<int, long>();
    readonly Stopwatch sinceSave = Stopwatch.StartNew();
    IList<HuntRun> newestFirst;
    bool unsaved;
    long fileSize;
    bool rescue;                             // the old file could not be read or copied: set it aside when saving

    HuntLog(string folder) { this.folder = folder; }

    string FilePath { get { return Path.Combine(folder, "history.xml"); } }
    string BadPath { get { return Path.Combine(folder, "history.bad"); } }

    // Goes up with every new reading, so the overview knows when to draw again.
    internal int Version { get; private set; }
    // Why the last save failed, or null. A failed save is tried again a minute later.
    public string SaveProblem { get; private set; }

    public static HuntLog Load(string folder)
    {
        var log = new HuntLog(folder);
        if (!File.Exists(log.FilePath)) return log;
        try { log.Read(); }
        catch (Exception)
        {
            // Keep the unreadable file for inspection and start empty. If it cannot even be copied (still held by
            // another program, for example), the first save moves it aside instead of overwriting it.
            log = new HuntLog(folder);
            try { File.Copy(log.FilePath, log.BadPath, true); } catch (Exception) { log.rescue = true; }
        }
        return log;
    }

    public void Add(int index, string name, HuntSnapshot s)
    {
        if (s == null || !s.Hunting) return;
        HuntSnapshot whole = Whole(index, s), now = Copy(whole); long t = Seconds(s.At);
        List<Entry> all;
        if (!readings.TryGetValue(index, out all)) readings[index] = all = new List<Entry>();
        HuntRun run = RunFor(index, now, t, all);
        if (whole != s && run.Before != null) { run.Before.Raw = s.TotalXp.Value; run.Before.RawAt = s.At; }

        int at = all.Count;
        while (at > 0 && all[at - 1].T > t) at--; // only after the PC's clock was put back
        all.Insert(at, new Entry { T = t, S = now });

        run.Name = name ?? "";
        if (t > Seconds(run.End)) run.End = now.At;
        run.TotalXp = now.TotalXp ?? run.TotalXp; run.Loot = now.Loot ?? run.Loot;
        run.XpHour = now.XpHour ?? run.XpHour; run.ProfitHour = now.ProfitHour ?? run.ProfitHour; if (!run.Fixed) run.Place = now.Place ?? run.Place;
        if (s.Level != null) { run.FirstLevel = run.FirstLevel ?? s.Level; run.Level = s.Level; }
        if (s.Level != null && s.LevelPercent != null && whole.TotalXp != null) run.Zero = Levels.Total(s.Level.Value) + Levels.Needed(s.Level.Value) * s.LevelPercent.Value / 100 - whole.TotalXp.Value;

        long last;
        if (!thinned.TryGetValue(index, out last) || Math.Abs(t - last) >= 10 * Minute) { Thin(all, t); thinned[index] = t; }
        newestFirst = null; unsaved = true; Version++;
    }

    // ---- Statistics that were reset ----
    // "Reset" in the game begins to count XP, loot and time again, while the hunt goes on. By itself that looks just like a new hunt.
    // But a hunt ends for the whole team when one member leaves. So when another member was hunting all the time, by its own
    // statistics, this one was too, and its two halves are one hunt.

    // The same reading with what was earned before the reset, or the reading itself.
    public HuntSnapshot Whole(int index, HuntSnapshot s)
    {
        HuntRun run = Latest(index); Carried b = run == null ? null : run.Before;
        if (b == null || s == null || s.About || s.TotalXp == null || !(s.XpHour > 0)) return s;
        double age = Age(s).Value / 60, began = (s.At.AddMinutes(-age) - b.At).TotalMinutes;
        // From before the reset, from the next hunt, or reset once more.
        if (Math.Abs(began) > Math.Max(10, age * 0.05) || s.At < b.At || s.At >= b.RawAt && s.TotalXp < b.Raw * 0.98) return s;
        HuntSnapshot w = s.Clone(); double hours = (b.Minutes + age) / 60; w.About = true;
        w.TotalXp = Math.Round(b.Xp + s.TotalXp.Value); w.XpHour = Math.Round(w.TotalXp.Value / hours);
        w.Loot = b.Loot == null || s.Loot == null ? null : Math.Round(b.Loot.Value + s.Loot.Value) as double?;
        w.ProfitHour = b.Profit == null || s.ProfitHour == null ? s.ProfitHour : Math.Round((b.Profit.Value + s.ProfitHour.Value * age / 60) / hours);
        return w;
    }

    // Looks for such hunts in one team, after a load. Returns who it was.
    public List<int> FindResets(int team)
    {
        var found = new List<int>();
        for (int i = team * Limits.TeamSize; i < (team + 1) * Limits.TeamSize; i++)
        {
            HuntRun late = Latest(i), early = null;
            for (int k = runs.Count - 1; k >= 0 && early == null; k--) if (runs[k].Index == i && runs[k] != late) early = runs[k];
            if (early == null || late.Before != null || !(early.XpHour > 0) || early.TotalXp == null || late.TotalXp == null || late.Start < early.End || (late.Start - early.End).TotalHours > 8) continue;
            if (!string.IsNullOrEmpty(early.Place) && !string.IsNullOrEmpty(late.Place) && !string.Equals(early.Place, late.Place, StringComparison.OrdinalIgnoreCase)) continue;
            HuntRun other = runs.Find(delegate(HuntRun r)
            {
                return r.Index != i && r.Index / Limits.TeamSize == team && r.End >= late.Start.AddMinutes(1) && r.Start < early.End && SameHunt(r, early) && !SameHunt(r, late);
            });
            if (other != null) { Join(early, late, other); found.Add(i); }
        }
        if (found.Count > 0) { newestFirst = null; unsaved = true; Version++; }
        return found;
    }

    static bool SameHunt(HuntRun a, HuntRun b) { return HuntNow.SameStart(0, (a.End - a.Start).TotalMinutes, (b.Start - a.Start).TotalMinutes, (b.End - b.Start).TotalMinutes); }

    void Join(HuntRun early, HuntRun late, HuntRun other)
    {
        List<Entry> all = readings[early.Index]; long from = Seconds(late.Start);
        double age = early.TotalXp.Value / early.XpHour.Value * 60, gap = Math.Max(0, (late.Start - early.End).TotalMinutes), hours = (age + gap) / 60;
        var b = new Carried { At = late.Start, Minutes = age + gap, Xp = early.XpHour.Value * hours, Profit = early.ProfitHour * hours, Loot = early.Loot * (age + gap) / age };
        // Nobody read what it earned between the last load and the reset. A team shares its XP and loot, so the other one tells it better
        // than the pace from before. Its own level bar tells the XP best of all: a boost can have ended.
        List<Entry> theirs; Entry first = all.Find(delegate(Entry e) { return e.T >= from && e.S.TotalXp != null; });
        if (first != null && readings.TryGetValue(other.Index, out theirs))
        {
            HuntSnapshot then = Near(theirs, Seconds(early.End)), later = Near(theirs, first.T);
            if (then != null && later != null && then != later && then.TotalXp > 0)
            {
                double xp = early.TotalXp.Value * later.TotalXp.Value / then.TotalXp.Value - first.S.TotalXp.Value; if (xp >= early.TotalXp && xp > b.Xp * 0.67 && xp < b.Xp * 1.5) b.Xp = xp;
                double? loot = early.Loot * later.Loot / then.Loot - first.S.Loot; if (loot >= early.Loot && loot > b.Loot * 0.5 && loot < b.Loot * 2) b.Loot = loot;
            }
        }
        double? own = late.Zero - early.Zero; if (own >= early.TotalXp * 0.97 && own < b.Xp * 3) b.Xp = own.Value;
        runs.Remove(late); early.Before = b; b.RawAt = b.At; HuntSnapshot last = null;
        foreach (Entry e in all)
        {
            if (e.T < from) continue;
            double raw = e.S.TotalXp ?? 0; HuntSnapshot w = Whole(early.Index, e.S); if (w == e.S) continue;
            b.Raw = raw; b.RawAt = e.S.At; e.S = last = w;
        }
        early.End = late.End; early.Level = late.Level ?? early.Level; early.FirstLevel = early.FirstLevel ?? late.FirstLevel; early.Name = late.Name;
        if (!early.Fixed) early.Place = early.Place ?? late.Place;
        if (last != null) { early.TotalXp = last.TotalXp; early.XpHour = last.XpHour; early.Loot = last.Loot ?? early.Loot; early.ProfitHour = last.ProfitHour ?? early.ProfitHour; }
    }

    // Their reading of the same moment, give or take two minutes, or null.
    static HuntSnapshot Near(List<Entry> all, long t)
    {
        Entry best = null;
        foreach (Entry e in all) if (e.S.TotalXp != null && Math.Abs(e.T - t) <= 2 * Minute && (best == null || Math.Abs(e.T - t) < Math.Abs(best.T - t))) best = e;
        return best == null ? null : best.S;
    }

    // Readings from the last part of time, oldest first.
    public IList<HuntSnapshot> Recent(int index, TimeSpan span)
    {
        var found = new List<HuntSnapshot>();
        List<Entry> all;
        if (!readings.TryGetValue(index, out all)) return found;
        long from = Seconds(DateTime.Now) - (long)span.TotalSeconds;
        int first = all.Count;
        while (first > 0 && all[first - 1].T >= from) first--;
        for (int i = first; i < all.Count; i++) found.Add(all[i].S);
        return found;
    }

    // What the user says about hunts: the place, when it was not read, and whether there was a double XP event.
    public void Mark(IEnumerable<HuntRun> which, string place, bool xpEvent)
    {
        foreach (var r in which) { if (r.Place != (string.IsNullOrEmpty(place) ? null : place)) r.Fixed = !string.IsNullOrEmpty(place); r.Place = string.IsNullOrEmpty(place) ? null : place; r.Event = xpEvent; }
        unsaved = true; Version++;
    }

    // All hunts, newest first, including the ones still going on.
    public IList<HuntRun> Runs
    {
        get
        {
            if (newestFirst == null)
            {
                var list = new List<HuntRun>(runs);
                list.Sort(delegate(HuntRun a, HuntRun b)
                {
                    int by = Seconds(b.Start).CompareTo(Seconds(a.Start));
                    return by != 0 ? by : a.Index.CompareTo(b.Index);
                });
                newestFirst = list.AsReadOnly();
            }
            return newestFirst;
        }
    }

    // The hunt of a character that was going on at that moment, or null.
    internal HuntRun RunAt(int index, DateTime at)
    {
        HuntRun best = null; double nearest = 2;
        foreach (HuntRun r in runs)
        {
            if (r.Index != index) continue;
            double off = at < r.Start ? (r.Start - at).TotalMinutes : at > r.End ? (at - r.End).TotalMinutes : 0;
            if (off < nearest || off == nearest && best != null && r.Start > best.Start) { nearest = off; best = r; }
        }
        return best;
    }

    // Where a hunt was. When the name was not read for this character, one of its team in the same hunt tells it.
    internal string PlaceFor(HuntRun run)
    {
        if (run == null) return null;
        if (!string.IsNullOrEmpty(run.Place)) return run.Place;
        foreach (HuntRun r in runs)
            if (r.Index != run.Index && r.Index / Limits.TeamSize == run.Index / Limits.TeamSize && !string.IsNullOrEmpty(r.Place) && r.Start < run.End && r.End > run.Start
                && HuntNow.SameStart(0, (run.End - run.Start).TotalMinutes, (r.Start - run.Start).TotalMinutes, (r.End - r.Start).TotalMinutes)) return r.Place;
        return null;
    }

    internal HuntRun Latest(int index)
    {
        for (int i = runs.Count - 1; i >= 0; i--) if (runs[i].Index == index) return runs[i];
        return null;
    }

    // The hunt a new reading belongs to: the latest one, or a new one.
    HuntRun RunFor(int index, HuntSnapshot now, long t, List<Entry> all)
    {
        HuntRun run = Latest(index);
        long gap = run == null ? 0 : t - Seconds(run.End);
        if (run == null || gap < -Hour) return NewRun(index, now);
        // The game counts its totals from the start of a hunt, so total XP and XP/hour tell how long this one goes on.
        // One that began after the last reading is new, also when it has more XP by now than that last reading.
        double? age = Age(now);
        if (age != null && gap > age * 1.15 + Minute) return NewRun(index, now);
        // After a long time without readings, only a hunt that is known to go on is the same one.
        if (gap > LongGap && (age == null || !(now.TotalXp >= run.TotalXp))) return NewRun(index, now);

        // The newest readings with a total: "last", and "before" it.
        HuntSnapshot last = null, before = null;
        for (int i = all.Count - 1; i >= 0 && before == null; i--)
        {
            if (all[i].S.TotalXp == null) continue;
            if (last == null) last = all[i].S; else before = all[i].S;
        }
        if (now.TotalXp == null || last == null || run.TotalXp == null) return run;

        // Total XP only grows during a hunt, so a clear fall means a new hunt began. The exception is a number that
        // was read wrong once: that shows as a jump no character can make at its own XP/hour.
        if (now.TotalXp < run.TotalXp * 0.98)
        {
            bool lastWasWrong = before != null && Seconds(before.At) >= Seconds(run.Start)
                && now.TotalXp >= before.TotalXp && (TooFast(before, last) || WasGoingAt(before, now));
            if (!lastWasWrong) return NewRun(index, now);
            last.TotalXp = null;
            return run;
        }
        // The other way round: one reading was far too low and started a "new hunt" that never was.
        bool single = Reading.Hourly ? before != null && Seconds(before.At) < Seconds(run.Start) : Seconds(run.Start) == Seconds(run.End);
        if (single && before != null && now.TotalXp >= before.TotalXp && (TooFast(last, now) || WasGoingAt(before, now)))
        {
            runs.Remove(run);
            HuntRun earlier = Latest(index);
            if (earlier != null && t - Seconds(earlier.End) <= (Reading.Hourly ? 2 * LongGap : Hour)) { last.TotalXp = null; return earlier; }
            runs.Add(run);
        }
        // In an hour a new hunt can overtake the XP of a short one before it.
        return Reading.Hourly && Another(last, now) ? NewRun(index, now) : run;
    }

    HuntRun NewRun(int index, HuntSnapshot now)
    {
        var run = new HuntRun { Index = index, Start = now.At, End = now.At };
        long t = Seconds(now.At);
        double? age = Age(now);
        if (Reading.Hourly && age != null)
        {
            // The first reading can come an hour after the start, so go back as far as the game's own numbers say, but
            // not into the hunt before.
            HuntRun before = Latest(index);
            long start = t - (long)Math.Min(age.Value, Day);
            if (before != null) start = Math.Max(start, Seconds(before.End) + Minute);
            if (start < t) run.Start = Time(start);
        }
        runs.Add(run);
        runs.RemoveAll(delegate(HuntRun r) { return t - Seconds(r.End) > KeepRuns; });
        return run;
    }

    // How long without readings makes it doubtful that a hunt still goes on.
    static long LongGap { get { return Reading.Hourly ? Reading.FreshMinutes * Minute : Hour; } }

    // For hourly readings: whether two of them show different hunts. The XP fell, or by the game's own numbers the hunt is
    // too young to be the one from before. In real hunts read an hour apart those numbers were never more than 6% off.
    internal static bool Another(HuntSnapshot before, HuntSnapshot now)
    {
        double? age = Age(now), old = Age(before); double gap = (now.At - before.At).TotalSeconds;
        if (now.TotalXp < before.TotalXp * 0.98) return true;
        return age != null && (gap > age * 1.15 + Minute || gap > 10 * Minute && age < (old + gap) * 0.85);
    }

    // For hourly readings: by the game's own numbers this hunt was already going on at that earlier reading.
    static bool WasGoingAt(HuntSnapshot before, HuntSnapshot now)
    {
        return Reading.Hourly && Age(now) * 0.9 > (now.At - before.At).TotalSeconds;
    }

    // How long the hunt goes on according to the game's own numbers, in seconds.
    static double? Age(HuntSnapshot s) { return s.TotalXp == null || !(s.XpHour > 0) ? null : s.TotalXp / s.XpHour * Hour; }

    // Whether the total grew between two readings about as the XP/hour says. If not, the character was away for a while,
    // a new hunt began, or a number was read wrong: then the two say nothing about how fast it gains.
    internal static bool Steady(HuntSnapshot from, HuntSnapshot to)
    {
        double? rate = to.XpHour ?? from.XpHour, grown = to.TotalXp - from.TotalXp;
        if (grown == null || grown < 0 || !(rate > 0)) return false;
        double hours = (to.At - from.At).TotalHours, spare = 3 / 60.0; // monsters do not come evenly
        return grown >= rate * (hours * 0.5 - spare) && grown <= rate * (hours * 2 + spare);
    }

    // Generous on purpose: three times the XP/hour, plus the size of a step in a rounded number like "1.2m".
    static bool TooFast(HuntSnapshot from, HuntSnapshot to)
    {
        double? rate = to.XpHour ?? from.XpHour;
        if (rate == null) return false;
        double hours = Math.Max(0, Seconds(to.At) - Seconds(from.At)) / (double)Hour;
        return to.TotalXp - from.TotalXp > 3 * Math.Abs(rate.Value) * hours + 0.2 * to.TotalXp;
    }

    // Keeps the last reading of every minute once an hour old, and of every ten minutes once a day old.
    static void Thin(List<Entry> all, long now)
    {
        var keep = new List<Entry>(all.Count);
        long taken = -1;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            long t = all[i].T, age = now - t;
            if (age > KeepReadings) break;
            if (age > Hour)
            {
                long size = age > Day ? 10 * Minute : Minute, slot = t / size * size;
                if (slot == taken) continue;
                taken = slot;
            }
            keep.Add(all[i]);
        }
        if (keep.Count == all.Count) return;
        keep.Reverse(); all.Clear(); all.AddRange(keep);
    }

    // Saves at most once a minute. The whole file is written each time, so after some weeks, when it has grown,
    // every five minutes is enough: a crash then costs a few points of a graph, and saving stays unnoticeable.
    public void SaveIfDue()
    {
        if (unsaved && sinceSave.Elapsed.TotalSeconds >= (fileSize < 200000 ? 60 : 300)) Save();
    }

    // Never throws: a full disk or a locked file must not stop the dashboard.
    public void Save()
    {
        if (!unsaved) return;
        sinceSave.Restart();
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var all in readings.Values) if (all.Count > 0) Thin(all, all[all.Count - 1].T);
            // Write everything to a second file and swap the two, so a crash halfway leaves the old file whole.
            string tmp = FilePath + ".tmp";
            using (var s = File.Create(tmp)) { Write(s); s.Flush(true); fileSize = s.Length; }
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, rescue ? BadPath : null);
            else File.Move(tmp, FilePath);
            unsaved = false; rescue = false; SaveProblem = null;
        }
        catch (Exception ex) { SaveProblem = ex.Message; }
    }

    // Readings are plain lines, which takes a fifth of the space of one XML element each:
    // seconds since the line before (since 1970 for the first), XP/hour, profit/hour, total XP, loot, minutes left.
    // "?" stands for a number that could not be read.
    void Write(Stream to)
    {
        using (var w = XmlWriter.Create(to, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" }))
        {
            w.WriteStartElement("history"); w.WriteAttributeString("version", "1");
            foreach (var kv in readings)
            {
                w.WriteStartElement("readings"); w.WriteAttributeString("index", Text(kv.Key));
                var lines = new StringBuilder("\n");
                long before = 0;
                foreach (var one in kv.Value)
                {
                    HuntSnapshot r = one.S;
                    lines.Append(Text(one.T - before)).Append(' ').Append(Text(r.XpHour)).Append(' ').Append(Text(r.ProfitHour)).Append(' ')
                        .Append(Text(r.TotalXp)).Append(' ').Append(Text(r.Loot)).Append(' ').Append(Text(r.MinutesLeft)).Append('\n');
                    before = one.T;
                }
                w.WriteString(lines.ToString()); w.WriteEndElement();
            }
            foreach (var r in runs)
            {
                w.WriteStartElement("hunt");
                w.WriteAttributeString("index", Text(r.Index)); w.WriteAttributeString("name", CleanName(r.Name));
                w.WriteAttributeString("start", Text(Seconds(r.Start))); w.WriteAttributeString("end", Text(Seconds(r.End)));
                w.WriteAttributeString("xp", Text(r.TotalXp)); w.WriteAttributeString("loot", Text(r.Loot));
                w.WriteAttributeString("xpHour", Text(r.XpHour)); w.WriteAttributeString("profitHour", Text(r.ProfitHour));
                if (r.Place != null) w.WriteAttributeString("place", CleanName(r.Place));
                if (r.Fixed) w.WriteAttributeString("fixed", "1");
                if (r.Level != null) { w.WriteAttributeString("firstLevel", Text(r.FirstLevel)); w.WriteAttributeString("level", Text(r.Level)); }
                if (r.Event) w.WriteAttributeString("event", "1");
                if (r.Zero != null) w.WriteAttributeString("zero", Text(Math.Round(r.Zero.Value)));
                if (r.Before != null) w.WriteAttributeString("before", Text(Seconds(r.Before.At)) + " " + Text(r.Before.Minutes) + " " + Text(r.Before.Xp) + " " + Text(r.Before.Loot) + " " + Text(r.Before.Profit) + " " + Text(r.Before.Raw) + " " + Text(Seconds(r.Before.RawAt)));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
    }

    void Read()
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var s = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { doc.Load(s); fileSize = s.Length; }
        if (doc.DocumentElement.Name != "history") throw new InvalidDataException("Not a hunt history.");
        foreach (XmlElement e in doc.DocumentElement.SelectNodes("readings"))
        {
            var all = new List<Entry>();
            long t = 0;
            foreach (string line in e.InnerText.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = line.Trim().Split(' ');
                if (p.Length == 1 && p[0] == "") continue;
                if (p.Length != 6) throw new InvalidDataException("Damaged line: " + line);
                t += long.Parse(p[0], CultureInfo.InvariantCulture);
                double? left = Number(p[5]);
                var r = new HuntSnapshot
                {
                    At = Time(t), XpHour = Number(p[1]), ProfitHour = Number(p[2]), TotalXp = Number(p[3]), Loot = Number(p[4]),
                    MinutesLeft = left == null ? (int?)null : (int)left.Value
                };
                all.Add(new Entry { T = t, S = r });
            }
            readings[int.Parse(e.GetAttribute("index"), CultureInfo.InvariantCulture)] = all;
        }
        foreach (XmlElement e in doc.DocumentElement.SelectNodes("hunt"))
            runs.Add(new HuntRun
            {
                Index = int.Parse(e.GetAttribute("index"), CultureInfo.InvariantCulture), Name = e.GetAttribute("name"),
                Start = Time(long.Parse(e.GetAttribute("start"), CultureInfo.InvariantCulture)),
                End = Time(long.Parse(e.GetAttribute("end"), CultureInfo.InvariantCulture)),
                TotalXp = Number(e.GetAttribute("xp")), Loot = Number(e.GetAttribute("loot")),
                XpHour = Number(e.GetAttribute("xpHour")), ProfitHour = Number(e.GetAttribute("profitHour")),
                Place = e.GetAttribute("place") == "" ? null : e.GetAttribute("place"), Fixed = e.GetAttribute("fixed") == "1", FirstLevel = Whole(e.GetAttribute("firstLevel")), Level = Whole(e.GetAttribute("level")), Event = e.GetAttribute("event") == "1", Before = Carry(e.GetAttribute("before")), Zero = e.GetAttribute("zero") == "" ? null : Number(e.GetAttribute("zero"))
            });
    }

    static Carried Carry(string s)
    {
        string[] p = s.Split(' '); if (p.Length != 7) return null;
        return new Carried { At = Time((long)Number(p[0]).Value), Minutes = Number(p[1]).Value, Xp = Number(p[2]).Value, Loot = Number(p[3]), Profit = Number(p[4]), Raw = Number(p[5]).Value, RawAt = Time((long)Number(p[6]).Value) };
    }

    // The log keeps its own copy, because it may clear a number that turns out to be wrong.
    static HuntSnapshot Copy(HuntSnapshot s)
    {
        return new HuntSnapshot
        {
            At = s.At, XpHour = Real(s.XpHour), ProfitHour = Real(s.ProfitHour), TotalXp = Real(s.TotalXp), Loot = Real(s.Loot), MinutesLeft = s.MinutesLeft, Place = s.Place
        };
    }

    static double? Real(double? v) { return v == null || double.IsNaN(v.Value) || double.IsInfinity(v.Value) ? null : v; }

    // Seconds since 1970 in world time, so changing to and from summer time does not make gaps or overlaps.
    static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    internal static long Seconds(DateTime t) { return (long)Math.Floor((t.ToUniversalTime() - Epoch).TotalSeconds); }
    static DateTime Time(long seconds) { return Epoch.AddSeconds(seconds).ToLocalTime(); }

    static string Text(double? v)
    {
        if (v == null) return "?";
        long whole = (long)v.Value;          // nearly always a whole number, and those are written five times faster
        return whole == v.Value ? whole.ToString(CultureInfo.InvariantCulture) : v.Value.ToString("0.##", CultureInfo.InvariantCulture);
    }
    static int? Whole(string s) { int v; return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : (int?)null; }
    static double? Number(string s) { return s == "?" ? (double?)null : double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture); }

    // A file with a character XML does not allow could not be read back.
    static string CleanName(string name)
    {
        var ok = new StringBuilder();
        name = name ?? "";
        for (int i = 0; i < name.Length; i++)
        {
            if (i + 1 < name.Length && char.IsSurrogatePair(name[i], name[i + 1])) { ok.Append(name[i]).Append(name[i + 1]); i++; }
            else if (XmlConvert.IsXmlChar(name[i])) ok.Append(name[i]);
        }
        return ok.ToString();
    }
}
