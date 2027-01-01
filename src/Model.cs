// Shared definitions: what every part of the dashboard knows about a character's hunt.
using System;
using System.Collections.Generic;
using System.Drawing;

// How often the games are read. Hourly: they stay closed, and each one is opened once an hour to read it. Otherwise a game
// is read every few seconds to ten minutes. Up to FreshMinutes old, a reading still counts as the present.
static class Reading { public static bool Hourly; public static int FreshMinutes { get { return Hourly ? 80 : 30; } } }

// How many characters there can be. Games are numbered through: the first team has 0 to 3, the second 4 to 7, the third 8 to 11.
static class Limits { public const int TeamSize = 4, Teams = 3, Games = 12; }

// One supply in the card on the left: how many there are, and its little picture (20 x 20 pixels, blue, green, red, row by row).
public class SupplyItem { public int Count; public byte[] Look; internal byte[] Seen; } // Seen: what the game drew, when Look was worked out instead

// Puts a finished file in the place of the old one in a single step, so a crash halfway leaves one of the two whole.
static class SafeFile
{
    public static void Swap(string finished, string file)
    {
        // Another program, such as a virus scanner, can be reading the file just now: then once more, a moment later.
        for (int again = 0; ; again++)
            try { if (System.IO.File.Exists(file)) System.IO.File.Replace(finished, file, null); else System.IO.File.Move(finished, file); return; }
            catch (System.IO.IOException) { if (again >= 5) throw; System.Threading.Thread.Sleep(40); }
    }
}

// One reading of a game window. A value is null when it could not be read with certainty.
public class HuntSnapshot
{
    public DateTime At = DateTime.Now;
    public double? XpHour, ProfitHour, TotalXp, Loot;
    public int? MinutesLeft;                 // hunting time left, in minutes
    public int? SupplyMinutes;               // how long the supply that runs out first will last, in minutes
    public bool SupplyLong;                  // supplies show "6h+" and none shows a shorter time
    // Every supply in the card, in the order of the game, or null when not all of them are certain.
    [System.Xml.Serialization.XmlIgnore] public List<SupplyItem> Items;
    public bool Report;                      // the "Hunt report" window is open: the hunt has ended
    public bool InTown;                      // the game shows its town view: certainly not hunting
    public int? TownMinutes;                 // hunting time in hand, as shown in town
    public double? HandPart;                 // the Character window is open: how far its hunting time bar is filled, 0 to 1
    public int? HandMinutes;                 // and the time written above it, when it could be read and fits the bar
    public int? Level, LevelPercent;         // the character's level while hunting, and how much of it is done
    public int? LevelMinutes;                // time to the next level while hunting, in minutes
    public int? NextLevel;                   // and which level that is
    public double? Gold;                     // all the gold the character owns; above a million the game shows only one decimal
    public bool? Blessed;                    // whether the character has a blessing, or null when that was not read with certainty
    public string Place;                     // the name of the hunting place, or null when it was not read with certainty
    public bool About;                       // the statistics were reset during the hunt: its totals hold what was earned before that
    public bool Hunting { get { return XpHour != null || TotalXp != null; } }
    public HuntSnapshot Clone() { return (HuntSnapshot)MemberwiseClone(); }
}

// What the panels need to show about one character right now.
public class CharacterView
{
    public int Index;                        // 0 to 3 is the first team, 4 to 7 the second, 8 to 11 the third
    public string Name = "";
    [System.Xml.Serialization.XmlIgnore] public Color Color = Color.Gold;
    public bool Open, Minimized;             // game window open; not drawing
    public HuntSnapshot Hunt;                // last good reading, or null
    public DateTime? EndsAt;                 // when the hunting time runs out, counted down between readings
    public bool HuntLost;                    // there was a hunt, but the last looks did not show one: it may have ended
    public int? Level, LevelPercent;         // as last read, and when that was
    public DateTime? LevelReadAt;
    public bool Report;                      // the "Hunt report" window is open: the hunt has ended
    public bool InTown;                      // seen in town at the last look; EndsAt is null then
    public int? StoredMinutes;               // hunting time in hand when last seen in town; it grows while resting
    public DateTime? StoredAt;               // when that was
    public bool? Blessed;                    // as seen in the last load, or null when it was not read then
    public double? Gold;                     // all the gold it owns, as last read
    // The same worked out from what it uses in an hour, for when the game only says "6h+". Null when that is not known.
    [System.Xml.Serialization.XmlIgnore] public DateTime? SuppliesOwnEnd;
    public DateTime? SuppliesEndAt;          // when the first supply runs out at this pace; null when all last over 6 hours
}
