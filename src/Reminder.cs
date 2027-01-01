// Reminds the user to send characters out: when one is fully rested.
// It only tells. Starting a hunt is always up to the user.
using System;
using System.Collections.Generic;

class Reminder
{
    readonly bool[] fullTold = new bool[Limits.Games];
    readonly int?[] stored = new int?[Limits.Games];    // hunting time when last seen in town

    // What to tell now; empty most of the time.
    public List<AlertNews> Check(CharacterView[] all, PlannerSettings p, DateTime utcNow, TimeZoneInfo zone)
    {
        var news = new List<AlertNews>();
        for (int i = 0; i < all.Length && i < Limits.Games; i++)
        {
            CharacterView c = all[i];
            if (c == null || !c.Open) continue;
            HuntPlan.Standing s = HuntPlan.Look(c, p.Bed(i), utcNow, zone);
            if (s.State == HuntPlan.State.Hunting) { fullTold[i] = false; continue; }
            if (s.State != HuntPlan.State.Resting || s.Left == null) continue;
            if (Reading.Hourly && c.StoredMinutes != null)
            {
                // A short hunt between two hourly readings is never seen, but it leaves less time in hand: a new rest.
                if (c.StoredMinutes < stored[i] - 10) fullTold[i] = false;
                stored[i] = c.StoredMinutes;
            }
            string text = null;
            bool full = HuntPlan.MinutesToFull(s.Left.Value, p.Bed(i)) <= 0;
            if (full && !fullTold[i]) text = "Fully rested. More rest gives nothing, so send it out.";
            if (full || text != null) fullTold[i] = true; // one reminder for each rest is enough
            // The user may have sent it out since the last hourly reading, so say how old the news is.
            if (text != null && Reading.Hourly && s.InTown && (utcNow - s.ReadAt.Value).TotalMinutes > 5) text += " It was last seen in town at " + Say.Time(HuntPlan.ToLocal(s.ReadAt.Value, zone)) + ".";
            if (text != null) news.Add(new AlertNews { Index = c.Index, Name = c.Name, Color = c.Color, Text = text, TimeUp = true });
        }
        return news;
    }
}
