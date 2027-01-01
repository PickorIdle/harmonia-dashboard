// Levels and the experience they need. The game uses Tibia's formula: level 100 takes 485,200 XP, level 132 takes 851,600.
using System;
using System.Collections.Generic;

static class Levels
{
    // All experience a character has when it just reached this level.
    public static double Total(int level)
    {
        double n = level;
        return 50.0 / 3 * (n * n * n - 6 * n * n + 17 * n - 12);
    }

    // What it takes to get from this level to the next.
    public static double Needed(int level) { return Total(level + 1) - Total(level); }

    // The level a character has with this much experience, and how far it is into it (0 to 1).
    public static int At(double xp, out double part)
    {
        int low = 1, high = 5000;            // no character gets near that
        while (low < high) { int mid = (low + high + 1) / 2; if (Total(mid) <= xp) low = mid; else high = mid - 1; }
        part = Math.Max(0, Math.Min(1, (xp - Total(low)) / Needed(low)));
        return low;
    }

    // How fast a character really gains: the growth of its total over up to the last hour of this hunt. That is more exact
    // than the XP/hour the game shows, which is rounded ("1.2m"). Until there are ten minutes of it, that one is used.
    // With hourly readings it looks back far enough to find two of them.
    public static double? Rate(HuntLog log, CharacterView c)
    {
        if (c.Hunt == null) return null;
        HuntRun run = log.Latest(c.Index);
        HuntSnapshot first = null, last = null;
        if (run != null)
            foreach (HuntSnapshot s in log.Recent(c.Index, TimeSpan.FromMinutes(Reading.Hourly ? 2 * Reading.FreshMinutes : 60)))
                if (s.At >= run.Start.AddSeconds(-1) && s.TotalXp != null)
                {
                    if (first == null || !HuntLog.Steady(last, s)) first = s; // start again after a gap or a new hunt
                    last = s;
                }
        if (first != null && (last.At - first.At).TotalMinutes >= 10 && last.TotalXp >= first.TotalXp)
            return (last.TotalXp - first.TotalXp) / (last.At - first.At).TotalHours;
        return c.Hunt.XpHour;
    }

    // The level at the end of the hunt when it goes on like this, or null when something needed for it is not known.
    public static int? AtEnd(CharacterView c, double? rate, DateTime? end)
    {
        if (c.Level == null || c.LevelPercent == null || c.LevelReadAt == null || rate == null || end == null) return null;
        double xp = Total(c.Level.Value) + Needed(c.Level.Value) * c.LevelPercent.Value / 100.0;
        xp += Math.Max(0, (end.Value - c.LevelReadAt.Value).TotalHours) * Math.Max(0, rate.Value);
        double part;
        return At(xp, out part);
    }
}
