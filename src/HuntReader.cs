// Turns a picture of a game window into hunt numbers. Works only on a picture of the window; it never touches the game page.
//
// Chrome draws the same letter with the same pixels every time, so the numbers are read by comparing them with stored drawings of
// each digit. That is fast and either fits closely or not at all. Only where a drawing is missing (another game size, for instance)
// does the hunt panel fall back to the text recognition built into Windows, which is slow and needs two readings that agree.
// A wrong number is much worse than none: whatever is not certain stays null.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

public static class HuntReader
{
    // Comparing drawings needs nothing from Windows, so reading works even where its text recognition is missing.
    public static bool Available { get { return true; } }

    // One decimal always follows in amounts shortened to k or m. Insisting on it rejects a "1.4m" misread as "14m".
    static readonly Regex Rate = new Regex(@"^(\d{1,3}\.\d[km]|\d{1,3})$");
    static readonly Regex Signed = new Regex(@"^[+-](\d{1,3}\.\d[km]|\d{1,3}(,\d{3})*)$");
    static readonly Regex Loss = new Regex(@"^-(\d{1,3}\.\d[km]|\d{1,3}(,\d{3})*)$");
    static readonly Regex Xp = new Regex(@"^\+\d{1,3}(,\d{3})*$");
    static readonly Regex Gold = new Regex(@"^[+-]?\d{1,3}(,\d{3})*$");

    // window: the whole game window. zoom: 1.0 when the game size setting is 70%. border: width of the invisible window border on the left.
    // Safe to call from several threads at once, as long as each has its own picture.
    public static HuntSnapshot Read(Bitmap window, double zoom, int border)
    {
        var found = new HuntSnapshot();
        if (window == null || zoom <= 0) return found;
        var shot = new Shot(window);
        var page = shot.H < 650 * zoom ? (NoBars(shot, border) ? LowFree : Low) : High;
        // The stored drawings were made at 70%. At any other size Chrome draws different pixels.
        bool drawn = Math.Abs(zoom - 1) < 0.001;
        if (drawn)
        {
            // The Character window lies over the dimmed page, so nothing else can be read then.
            if (ReadHand(shot, window, found)) return found;
            // After a hunt the game shows its report over the dimmed town page, in the middle of the window.
            int start;
            found.Report = FindText(shot, shot.W / 2 - 273, IsLow(page) ? 28 : 40, IsLow(page) ? 110 : 80, 'R', TitleColour, out start) >= 0;
            if (found.Report) return found;
            if (page == High) found.Items = ReadItems(shot, window, border, page);
            found.Blessed = ReadBlessed(window, border, page);
            ReadTown(shot, window, border, page, found);
            if (found.InTown) return found; // the numbers in town belong to the last hunt, not to a running one
            found.MinutesLeft = ReadTime(shot, border + 39);
            found.SupplyMinutes = ReadSupplies(shot, border, page, out found.SupplyLong);
            ReadLevel(shot, border, page, found);
            found.Gold = HeadGold(shot, window, border, page);
        }
        ReadPanel(shot, window, zoom, border, page, drawn, found);
        return found;
    }

    // The game page comes in two shapes: in a low window the side panels are wider and the map between them is narrower.
    // All places are pixels at 70% game size.
    class Page
    {
        public int PanelInset, PanelWidth;   // the hunt panel, counted from the right edge of the page
        public int Column, LineEnd;          // where its second column starts, and how far its lines reach
        public int TileWidth, TileStep;      // the supplies, in two columns
        public int BarLeft, BarInset;        // the level bar, counted from the left and the right edge
        public int CardEnd;                  // where values in the card on the left end
    }
    static readonly Page High = new Page { PanelInset = 203, PanelWidth = 196, Column = 95, LineEnd = 178, TileWidth = 64, TileStep = 70, BarLeft = 180, BarInset = 220, CardEnd = 157 };
    static readonly Page Low = new Page { PanelInset = 260, PanelWidth = 253, Column = 119, LineEnd = 235, TileWidth = 112, TileStep = 118, BarLeft = 281, BarInset = 285, CardEnd = 254 };
    // The same without scroll bars, which took 6 pixels from the card on the left and 4 from the panel on the right.
    static readonly Page LowFree = new Page { PanelInset = 258, PanelWidth = 255, Column = 119, LineEnd = 237, TileWidth = 115, TileStep = 121, BarLeft = 283, BarInset = 283, CardEnd = 260 };
    static bool IsLow(Page page) { return page == Low || page == LowFree; }

    // Where the first card on the left ends tells it: its frame runs straight down there.
    static bool NoBars(Shot shot, int border)
    {
        int free = 0, bars = 0;
        for (int y = 50; y < 170; y++) { if (Near(shot, border + 264, y, 0x3C, 0x5F, 0x90)) free++; if (Near(shot, border + 258, y, 0x3C, 0x5F, 0x90)) bars++; }
        return free > 60 && free > bars;
    }

    // The total XP of the hunt panel, in whatever shape the window has. Only good for seeing whether it still rises: in a narrow
    // window the page is laid out differently and nothing else is looked for. Null when it is not on show or not certain.
    public static double? TotalXp(Bitmap window, double zoom)
    {
        if (window == null || zoom <= 0) return null;
        var shot = new Shot(window);
        // Narrow and tall: the panel lies below the game and the total begins at its left side, in letters of the usual size.
        if (Math.Abs(zoom - 1) < 0.001 && shot.W < shot.H)
            foreach (var line in TallLines(shot, new Rectangle(14, shot.H / 2, shot.W / 2 - 24, shot.H / 2 - 10), zoom))
            {
                var words = Words(shot, line, zoom);
                string s = words.Count == 0 ? null : ReadLetters(shot, words[0], Totals);
                if (s != null && s.Contains(",") && Xp.IsMatch(s)) return Number(s.Substring(1));
            }
        // Wide enough for the usual page: the reader for that knows where to look.
        if (shot.W > shot.H) { double? usual = Read(window, zoom, Native.Frame).TotalXp; if (usual != null) return usual; }
        double? found = null;
        try
        {
            foreach (string s in WindowsText.Words(window, 2f))
            {
                if (!s.StartsWith("+") || !s.Contains(",") || !Xp.IsMatch(s)) continue;
                if (found != null) return null; // two of them: which one is it?
                found = Number(s.Substring(1));
            }
        }
        catch (Exception) { } // not available on this PC
        return found;
    }

    // Names of hunting places that were read before: they keep their spelling. To be called once at the start.
    public static void KnowPlaces(IEnumerable<string> names) { Title.Know(names); }

    public static double? Number(string s)
    {
        if (s == null) return null;
        double scale = s.EndsWith("k") ? 1e3 : s.EndsWith("m") ? 1e6 : 1;
        double v;
        return double.TryParse(s.TrimEnd('k', 'm').Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? Math.Round(v * scale) : (double?)null;
    }

    // The picture as plain bytes (blue, green, red, unused), because GetPixel is far too slow for this.
    internal class Shot
    {
        public readonly int W, H;
        public readonly byte[] P;
        public Shot(Bitmap b)
        {
            W = b.Width; H = b.Height; P = new byte[W * H * 4];
            var data = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < H; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), P, y * W * 4, W * 4); }
            finally { b.UnlockBits(data); }
        }
        public bool Lit(int x, int y) { int i = (y * W + x) * 4; return P[i + 2] > 165 && P[i + 1] > 125; } // white and gold text; labels are dimmer
    }

    // ---- The hunt panel on the right ----

    static void ReadPanel(Shot shot, Bitmap window, double zoom, int border, Page page, bool drawn, HuntSnapshot found)
    {
        // The panel keeps its distance to the right edge, however wide the window is.
        var panel = Rectangle.Intersect(new Rectangle(shot.W - border - (int)(page.PanelInset * zoom), (int)(28 * zoom), (int)(page.PanelWidth * zoom), (int)(470 * zoom)),
                                        new Rectangle(0, 0, shot.W, shot.H));
        if (panel.Width < (int)((page.PanelWidth - 6) * zoom) || panel.Height < 100 * zoom) return;

        // The first line that reads as "951.1k" is XP / hour, with profit / hour to its right. The totals follow below it, side by
        // side or under each other: white is XP, gold is loot. How far down all this starts depends on the team list above.
        int ratesAt = -1;
        foreach (var line in TallLines(shot, panel, zoom))
        {
            if (ratesAt >= 0 && line.Y > ratesAt + 125 * zoom) break;
            var words = Words(shot, line, zoom);
            if (words.Count == 0) continue;
            if (ratesAt < 0 && !IsGold(shot, words[0]) && Whole(shot, words, 0, panel, page, zoom))
            {
                string xp = drawn ? ReadLetters(shot, words[0], Rates) : null;
                if (xp == null || !Rate.IsMatch(xp))
                    // Only this line has white on the left and an amount in gp on the right, so nothing else is sent to the slow text recognition.
                    xp = words.Count == 2 && line.Height >= 10 * zoom && Whole(shot, words, 1, panel, page, zoom) ? Agree(window, shot, words[0], Rate, zoom, 14) : null;
                if (xp != null)
                {
                    ratesAt = line.Y; found.XpHour = Number(xp);
                    // A profit is gold and a loss is white, so a white amount only counts with a minus sign in front.
                    if (words.Count > 1 && Whole(shot, words, 1, panel, page, zoom)) found.ProfitHour = Number(ReadWord(shot, window, words[1], Rates, IsGold(shot, words[1]) ? Signed : Loss, zoom, drawn, true));
                    continue;
                }
            }
            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i];
                // The totals are the only text of this size, so they count even when the lines above are scrolled out of sight.
                if (w.Height < 11 * zoom || !Whole(shot, words, i, panel, page, zoom)) continue;
                bool gold = IsGold(shot, w), sure = ratesAt >= 0 && line.Height >= 12 * zoom;
                int gap;
                NumberEnd(shot, w, zoom, out gap);
                if (gold || gap > 0) { if (found.Loot == null) found.Loot = Number(ReadWord(shot, window, w, Totals, gold ? Gold : Loss, zoom, drawn, sure)); }
                else if (found.TotalXp == null) found.TotalXp = Number(ReadWord(shot, window, w, Totals, Xp, zoom, drawn, sure));
            }
            if (found.TotalXp != null && found.Loot != null) break;
        }
        if (drawn && ratesAt >= 0) found.Place = Title.Read(shot, window, panel, ratesAt);
    }

    // Something lying over the panel, such as a hint box, could hide part of a number and leave a shorter one that looks fine.
    // So a number has to start where the panel's two columns start, stand on plain background up to the next one, and an amount
    // of gold needs its "gp" at the usual distance.
    static bool Whole(Shot shot, List<Rectangle> words, int i, Rectangle panel, Page page, double zoom)
    {
        var w = words[i];
        double column = (w.X - panel.X) / zoom;
        bool left = column >= 2 && column <= 11.5, right = column >= page.Column && column <= page.Column + 11.5;
        if (!left && !right) return false;
        bool gold = IsGold(shot, w);
        if (gold || right)
        {
            int gap; // the "gp" behind a white loss is smaller and stands closer
            NumberEnd(shot, w, zoom, out gap);
            if (gap < (gold ? 5 : 3) * zoom || gap > (gold ? 12.5 : 9) * zoom) return false;
        }
        int end = i + 1 < words.Count ? words[i + 1].X : panel.X + (int)(page.LineEnd * zoom), side = (int)Math.Ceiling(3 * zoom);
        return Plain(shot, w, w.X - 2 * side, w.X - side + 1) && Plain(shot, w, w.Right + side, end - side);
    }

    // Is there nothing but the panel's own background between two columns, next to a word?
    static bool Plain(Shot shot, Rectangle word, int from, int to)
    {
        int above = Math.Max(0, word.Y - 2);
        for (int c = 0; c < 3; c++)
        {
            var row = new List<int>();
            for (int x = word.Left; x < word.Right; x++) row.Add(shot.P[(above * shot.W + x) * 4 + c]);
            row.Sort();
            int back = row[row.Count / 2];
            for (int y = above; y < Math.Min(shot.H, word.Bottom + 1); y++)
                for (int x = Math.Max(0, from); x < Math.Min(shot.W, to); x++)
                    if (Math.Abs(shot.P[(y * shot.W + x) * 4 + c] - back) > 14) return false;
        }
        return true;
    }

    static string ReadWord(Shot shot, Bitmap window, Rectangle word, Letters size, Regex shape, double zoom, bool drawn, bool askWindows)
    {
        string s = drawn ? ReadLetters(shot, word, size) : null;
        if (s != null && shape.IsMatch(s)) return s;
        return askWindows ? Agree(window, shot, word, shape, zoom, size.Em) : null;
    }

    internal static List<Rectangle> TallLines(Shot shot, Rectangle r, double zoom)
    {
        var lines = new List<Rectangle>();
        int start = -1;
        for (int y = r.Top; y <= r.Bottom; y++)
        {
            int lit = 0;
            if (y < r.Bottom) for (int x = r.Left; x < r.Right; x++) if (shot.Lit(x, y)) lit++;
            if (lit >= 2) { if (start < 0) start = y; }
            else if (start >= 0)
            {
                if (y - start >= 8 * zoom && y - start <= 24 * zoom) lines.Add(new Rectangle(r.X, start, r.Width, y - start));
                start = -1;
            }
        }
        return lines;
    }

    // Splits a line where there is a wide gap. The small "gp" behind gold amounts stays with its number.
    internal static List<Rectangle> Words(Shot shot, Rectangle line, double zoom)
    {
        var words = new List<Rectangle>();
        int start = -1, last = -1, gap = (int)Math.Round(14 * zoom);
        for (int x = line.Left; x <= line.Right + gap + 2; x++)
        {
            bool lit = false;
            if (x < line.Right) for (int y = line.Top; y < line.Bottom && !lit; y++) lit = shot.Lit(x, y);
            if (lit) { if (start < 0) start = x; last = x; }
            else if (start >= 0 && x - last > gap)
            {
                if (last - start >= 5 * zoom) words.Add(new Rectangle(start, line.Y, last - start + 1, line.Height));
                start = -1;
            }
        }
        return words;
    }

    static bool IsGold(Shot shot, Rectangle w)
    {
        int gold = 0, white = 0;
        for (int y = w.Top; y < w.Bottom; y++)
            for (int x = w.Left; x < w.Right; x++)
            {
                if (!shot.Lit(x, y)) continue;
                int i = (y * shot.W + x) * 4;
                if (shot.P[i + 2] - shot.P[i] > 50) gold++; else white++;
            }
        return gold > white;
    }

    // ---- Comparing letters with stored drawings ----

    // One drawing of one letter. Chrome places letters on quarter pixels and smooths them in colour or grey, so there are several of each.
    internal class Drawing
    {
        public char Letter;
        public int Next;          // where the next letter's square starts, counted from this one's
        public int W;
        public float[] Shade;     // 0 = background, 1 = full text colour; row by row
    }

    internal class Letters
    {
        public double Em;         // letter size in pixels at 70%
        public int H;             // height of a square; starts one row above the digits and reaches below a comma
        public bool Unit;         // a "gp" may follow closely behind the k or m
        public bool Spaced;       // spaces may stand anywhere, as in "2 h 5"
        public List<Drawing> All = new List<Drawing>();
    }

    // Widths in letter heights, from the font the game uses (Trebuchet MS bold).
    internal static double Advance(char c)
    {
        return c == '.' || c == ',' || c == '-' ? 0.3672 : c == 'k' ? 0.5479 : c == 'm' ? 0.8594 : 0.5859;
    }

    const double Close = 0.12;   // largest average difference that still counts as the same letter
    const double Clear = 1.6;    // and any other letter must differ at least this many times more

    // Reads the number at the start of a word, or gives null when any part of it does not clearly fit a stored drawing.
    internal static string ReadLetters(Shot shot, Rectangle word, Letters size)
    {
        int top = word.Bottom;
        for (int y = word.Top; y < word.Bottom && top == word.Bottom; y++)
            for (int x = word.Left; x < word.Right; x++) if (shot.Lit(x, y)) { top = y; break; }
        var area = new Rectangle(word.X - 4, top - 2, word.Width + 24, size.H + 2);
        if (area.X < 0 || area.Y < 1 || area.Right > shot.W || area.Bottom > shot.H) return null;
        if (!Plain(shot, word, word.X - 4, word.X - 2)) return null;
        float[] shade = Shades(shot, area, new Rectangle(word.X, top, word.Width, Math.Min(word.Height, size.H)));
        if (shade == null) return null;
        int minus = MinusEnd(shade, area.Width, area.Height), gap, stop = NumberEnd(shot, word, 1, out gap) - area.X;
        for (int down = 1; down >= 0; down--) // round digits may reach a row higher than flat ones
            foreach (int at in new[] { 2, minus - 2 }) // the word starts at column 4; its first square begins a little before it
            {
                if (at < 0) continue;
                int end;
                string s = FollowLetters(shade, area.Width, area.Height, at, down, size, out end);
                // The letters must reach exactly as far as the number does.
                if (s != null && end >= stop - 1 && end <= stop + 4) return at == 2 ? s : "-" + s;
            }
        return null;
    }

    // Turns a piece of the picture into shades between the background colour and the text colour, so white and gold compare alike.
    // The three colour channels are averaged: Chrome smooths text either in colour or in grey, and the average is nearly the same.
    internal static float[] Shades(Shot shot, Rectangle area, Rectangle text)
    {
        var back = new double[3]; var full = new double[3];
        for (int c = 0; c < 3; c++)
        {
            for (int x = area.Left; x < area.Right; x++) back[c] += shot.P[(area.Y * shot.W + x) * 4 + c];
            back[c] /= area.Width;
            for (int y = text.Top; y < text.Bottom; y++)
                for (int x = text.Left; x < text.Right; x++) full[c] = Math.Max(full[c], shot.P[(y * shot.W + x) * 4 + c]);
            if (full[c] - back[c] < 25) return null; // no contrast: not a number on the panel
        }
        var shade = new float[area.Width * area.Height];
        for (int y = 0, k = 0; y < area.Height; y++)
            for (int x = 0; x < area.Width; x++, k++)
            {
                double sum = 0; int i = ((area.Y + y) * shot.W + area.X + x) * 4;
                for (int c = 0; c < 3; c++) sum += Math.Max(0, Math.Min(1, (shot.P[i + c] - back[c]) / (full[c] - back[c])));
                shade[k] = (float)(sum / 3);
            }
        return shade;
    }

    // Reads letter after letter, starting near column "at", until plain background follows. end: the column after the last letter.
    static string FollowLetters(float[] shade, int w, int h, int at, int down, Letters size, out int end)
    {
        var s = new StringBuilder();
        int from = -1, to = 3;
        while (s.Length < 14)
        {
            end = at;
            if (s.Length > 0 && Blank(shade, w, h, at)) return s.ToString();
            Drawing best = null; double bestOff = double.MaxValue, otherOff = double.MaxValue; int bestAt = 0;
            foreach (var d in size.All)
            {
                // A sign only stands in front, and a number never starts with a point or a comma.
                if (d.Letter == '-' ? s.Length > 0 : s.Length == 0 && (d.Letter == '.' || d.Letter == ',')) continue;
                for (int x = at + from; x <= at + to; x++)
                {
                    double off = Difference(shade, w, h, x, down, d, size.H);
                    if (best != null && d.Letter == best.Letter) { if (off < bestOff) { best = d; bestOff = off; bestAt = x; } }
                    else if (off < bestOff) { otherOff = bestOff; best = d; bestOff = off; bestAt = x; }
                    else if (off < otherOff) otherOff = off;
                }
            }
            if (best == null || bestOff > Close || otherOff < bestOff * Clear || otherOff < bestOff + 0.05) return null;
            s.Append(best.Letter);
            at = bestAt + best.Next;
            if (size.Unit && (best.Letter == 'k' || best.Letter == 'm')) { end = at; return s.ToString(); }
            // A space may follow in "2h 20m". Elsewhere the next letter is only looked for further on when nothing is drawn right here:
            // otherwise the last 0 of "100" could be taken for the middle one.
            bool space = best.Letter == 'h' || size.Spaced && at + 1 < w && !Drawn(shade, w, h, at) && !Drawn(shade, w, h, at + 1);
            to = space ? (int)Math.Round(0.3 * size.Em) + 1 : 1;
        }
        end = at;
        return null;
    }

    static double Difference(float[] shade, int w, int h, int x, int y, Drawing d, int rows, double hopeless = 0.6)
    {
        if (x < 0 || x + d.W > w || y + rows > h) return double.MaxValue;
        double sum = 0, limit = hopeless * hopeless * d.W * rows; int k = 0; // stops early once it is hopeless
        for (int j = 0; j < rows && sum < limit; j++)
            for (int i = 0, p = (y + j) * w + x; i < d.W; i++, k++) { double e = shade[p + i] - d.Shade[k]; sum += e * e; }
        return Math.Sqrt(sum / (d.W * rows));
    }

    // A number ends where nothing is drawn for most of a digit's width.
    static bool Blank(float[] shade, int w, int h, int at)
    {
        for (int y = 1; y < h; y++)
            for (int x = at + 2; x < Math.Min(w, at + 6); x++) if (shade[y * w + x] > 0.08) return false;
        return true;
    }

    // A minus sign is a lone flat bar at half height. Gives the column where the digits after it start, or 0 when there is none.
    static int MinusEnd(float[] shade, int w, int h)
    {
        int end = 0, high = h, low = -1;
        for (int x = 2; x < w; x++)
        {
            bool lit = false;
            for (int y = 1; y < h; y++) if (shade[y * w + x] > 0.3) { lit = true; if (end == 0) { high = Math.Min(high, y); low = Math.Max(low, y); } }
            if (end == 0 && !lit && low >= 0) { end = x; if (x > 13) return 0; }
            else if (end > 0 && lit) return low - high <= 2 && high >= 5 && low <= 11 ? x : 0;
        }
        return 0;
    }

    // ---- The hunting place: the title of the hunt panel ----

    // The names are not known beforehand, so there are no stored drawings of them. The title is written in a font every Windows has.
    // Its letters are drawn here the way Chrome draws them, three steps to a pixel, and the row of letters is looked for that
    // looks like the picture. A name counts only when every letter fits by itself and every other letter fits clearly worse. When
    // that is a little less clear, a name known from before or Windows' own text recognition must agree.
    static class Title
    {
        const int Rows = 13, Above = 9;      // rows looked at, and how many of them are above the base line
        const int Size = 11, Fine = 24;      // letter size in whole rows, and columns per pixel while drawing
        const double Real = 10.5;            // the size its width goes by
        const string Signs = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'-";
        const int Blank = 10;                // a space, in thirds of a pixel

        // A letter: how much of each third of a pixel is ink, after the smoothing of ClearType. It starts Pad thirds before the letter.
        // Text is a letter, or two that stand closer together than others, such as "To".
        class Glyph { public string Text; public int Step, W; public float[][] Ink; public double[] Weight; } // Ink 0: in colour; 1 to 3: in grey, starting at the first, second or third part of a pixel
        const int Pad = 3;
        const int Thicker = 6; const float Soft = 0.05f;  // columns on each side; how much of its light a third gives to the next but one
        static List<Glyph> glyphs; static readonly object one = new object();

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int h, int w, int e, int o, int weight, uint i, uint u, uint s, uint set, uint op, uint cp, uint quality, uint pitch, string face);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr d);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr d, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr d);
        [StructLayout(LayoutKind.Sequential)] struct Header { public int Size, W, H; public short Planes, Bits; public int Comp, Image, XP, YP, Used, Important; }
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr d, ref Header b, uint u, out IntPtr bits, IntPtr s, uint o);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool TextOutW(IntPtr d, int x, int y, string s, int n);
        [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr d, uint c);
        [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr d, int m);
        [DllImport("gdi32.dll")] static extern uint SetTextAlign(IntPtr d, uint a);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int GetTextFaceW(IntPtr d, int n, StringBuilder s);
        [StructLayout(LayoutKind.Sequential)] struct Widths { public int A; public uint B; public int C; }
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetCharABCWidthsW(IntPtr d, uint a, uint b, out Widths r);

        // The letters are drawn 24 times as wide as they are high, so that the rows are the same as in the game and the columns fine.
        static List<Glyph> Draw()
        {
            var all = new List<Glyph>();
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            // Windows wants the average width, so that is worked out from the "m", which is 0.8594 of the letter size wide.
            IntPtr font = CreateFontW(-Size, 6 * Fine, 0, 0, 700, 0, 0, 0, 0, 0, 0, 3, 0, "Trebuchet MS"), old = SelectObject(dc, font);
            Widths m; if (GetCharABCWidthsW(dc, 'm', 'm', out m))
            {
                IntPtr exact = CreateFontW(-Size, (int)Math.Round(6 * Fine * (0.8594 * Real * Fine) / (m.A + m.B + m.C)), 0, 0, 700, 0, 0, 0, 0, 0, 0, 3, 0, "Trebuchet MS");
                SelectObject(dc, exact); DeleteObject(font); font = exact;
            }
            var face = new StringBuilder(64); GetTextFaceW(dc, 64, face);
            if (face.ToString() == "Trebuchet MS")
                foreach (char c in Signs)
                {
                    Widths w; if (!GetCharABCWidthsW(dc, c, c, out w)) continue;
                    int step = w.A + (int)w.B + w.C, third = Fine / 3, wide = step + 2 * (Pad + 2) * third;
                    var bi = new Header { Size = 40, W = wide, H = -Rows, Planes = 1, Bits = 32 }; IntPtr bits;
                    IntPtr bm = CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0), was = SelectObject(dc, bm);
                    SetTextColor(dc, 0xFFFFFF); SetBkMode(dc, 1); SetTextAlign(dc, 24); TextOutW(dc, (Pad + 2) * third, Above, c.ToString(), 1);
                    var raw = new int[wide * Rows]; Marshal.Copy(bits, raw, 0, raw.Length);
                    SelectObject(dc, was); DeleteObject(bm);
                    // Chrome draws the strokes a little thicker than Windows does here.
                    var thin = (int[])raw.Clone();
                    for (int y = 0; y < Rows; y++) for (int x = 0; x < wide; x++) if ((thin[y * wide + x] & 255) > 127) for (int d = -Thicker; d <= Thicker; d++) if (x + d >= 0 && x + d < wide) raw[y * wide + x + d] = 255;
                    var g = new Glyph { Text = c.ToString(), Step = (int)Math.Round(step / (double)third), Ink = new float[4][], Weight = new double[4] }; g.W = g.Step + 2 * Pad;
                    float[] tap = { Soft, 2 / 9f, 1 - 4 / 9f - 2 * Soft, 2 / 9f, Soft };
                    for (int kind = 0; kind < 4; kind++)
                    {
                        float[] ink = g.Ink[kind] = new float[g.W * Rows];
                        for (int y = 0; y < Rows; y++)
                            for (int x = 0; x < g.W; x++)
                            {
                                // In grey all three parts of a pixel have its average. Part Pad of the letter is at part "kind - 1" of a pixel.
                                int whole = x - (x - Pad + kind - 1 + 30) % 3; float sum = 0;
                                if (kind == 0) for (int t = 0; t < 5; t++) sum += tap[t] * Part(raw, wide, third, y, x + t);
                                else for (int t = 0; t < 3; t++) sum += Part(raw, wide, third, y, whole + t + 2) / 3;
                                ink[y * g.W + x] = sum; g.Weight[kind] += sum * sum;
                            }
                    }
                    all.Add(g);
                }
            foreach (Glyph g in Stored()) for (int i = 0; i < all.Count; i++) if (all[i].Text == g.Text && all[i].W == g.W) { g.Step = all[i].Step; all[i] = g; }
            Pairs(dc, all);
            SelectObject(dc, old); DeleteObject(font); DeleteDC(dc);
            return all;
        }

        // Some letters come out differently here than in Chrome: these are drawings made by Chrome. Packed as letter, width, and two
        // shades (0 to 15) in each byte.
        const string Chrome =
            "aQ8AAAAAAAAAAAADrf/aMAAAAAAAAAAAAAOt///aMAAAADrf/aMAAAADrf/aMAAAADrf/aMAAAADrf/aMAAAADrf/aMAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEkPAAAAAAAAAAAACM" +
            "//yAAAAACM//yAAAAACM//yAAAAACM//yAAAAACM//yAAAAACM//yAAAAACM//yAAAAACM//yAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABqEgAAAAAAAAAAAAAAAIz//aMAAAAAAAAA" +
            "AAAAAAADrf///aMAAAAAADrf/aMAAAAAADrf/aMAAAAAADrf/aMAAAAAADrf/aMAAAAAADrf/aMAAAAAADrf/IAAAAOt///aMAAAAAAAAAAAAAAAAAAAAAAAAAAAAGwPAAAAAAAAAAAAA63/yAAAAA" +
            "A63/yAAAAAA63/yAAAAAA63/yAAAAAA63/yAAAAAA63/yAAAAAA63/yAAAAAA63//aMAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABNHQAAAAAAAAAAAAAAAAAAAAAAB87IAAAAB8/aMAAA" +
            "AAADrf/IAAAIz//IAAAAAAOt/u3HAAOs7v2jAAAAAIz/y87IA63bvfxwAAAAOt/aOMymrdo4z9owAAAHz/yAOt3MyjCM/8gAAAOt/8gAOt/8gAOt/aMAAIz/2jAAfOyAADrf/IAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAE4bAAAAAAAAAAAAAAAAAAAAGc/ZIAAAApz/yRAAAAGc//yRAAApz/yRAAAAGc///+tgApz/yRAAAAGc/8ms/rUp" +
            "z/yRAAAAGc/8ginf7Lz/yRAAAAGc/8ggApz///yRAAAAGc/8ggAAGc//yRAAAAGc/8ggAAACnfyRAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "B0EgAAAAAAAAAAAAAAB8/8gAAAAAAAOt/8gAAAAAB8//////2jAAAAOt/8gAAAAAAAOt/8gAAAAAAAOt/8gAAAAAAAOt/8gAAAAAAAA63////IAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAFQZAAAAAAAAAAAAAAAAACnP///////////rUAAAAAAFvv61AAAAAAAAAAAAW+/rUAAAAAAAAAAABb7+tQAAAAAAAAAAAFvv61AAAAAAAAAAAAW+/rUAAAAAAAAAAABb7+tQAAAAAAAAAA" +
            "AFvv61AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFYaAAAAAAAAAAAAAAAAAAB8//xwAAAAB8//xwAACM//yAAAAIz/2jAAAAA63/yAAAjP/aMA" +
            "AAAAA63/xwB8/9owAAAAAAA63/yIz/yAAAAAAAAAA63/7v/HAAAAAAAAAAAIz//8gAAAAAAAAAAAAIz/yAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAFciAAAAAAAAAAAAAAAAAAAAAAADrf/aMAAAOt/IAAADrf/aMAA63/2jAAOt/9owADrf/aMAAAOt/9owOt///aMAfP/aMAAAADrf/IB8/bvf2jjP/aMAAAAAA63/y8/aM638vP/aMAAAAAAA" +
            "Ot///8cAOt///aMAAAAAAAADrf/8gAAIz//aMAAAAAAAAAA638gAAACM/aMAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAABYGQAAAAAAAAAAAAAAAAAIz//aMAAAfP/9owAAADrf/aMIz//IAAAAAAADrf/M3/yAAAAAAAAAAIz//9owAAAAAAAAADrf//2jAAAAAAAAAHz/273/2jAAAAAACM//yAA63/2jAAADrf/8gAAA" +
            "A63/2jAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB5FwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAOt/8gAAACM/9owAAB8/8gAAIz/" +
            "xwAAAACM/8cAfP/IAAAAAACM/8g638gAAAAAAAA638zfxwAAAAAAAAA63/2jAAAAAAAAAAOt/aMAAAAAAAB8///IAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFkZAAAAAAAAAAAAAAAAAAfP" +
            "/9owAAADrf/aMAAAjP/8gAA63/2jAAAAAAjP/aOM//yAAAAAAAADrf///8cAAAAAAAAAAIz//aMAAAAAAAAAAAOt/8gAAAAAAAAAAAA63/yAAAAAAAAAAAADrf/IAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHYWAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHz//HAAAHz//HAAA63/yAAIz/2jAAAAOt/8gIz/xwAAAAAAjP/M39ow" +
            "AAAAAAADrf/9owAAAAAAAAA638gAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB3HwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAOt/9owADrfyAAAjP/aMAAAfP/aMDrf/8cAfP/aMAAAAIz/2mrfzN/IjP/aMAAAAACM/+79owjO7v/aMAAAAAAAfP/9owAIz//aMAAAAAAAAIz9owAAB87IAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABmEgAAAAAAAAAAAAAAADrf///aMAAAB8/9owAAAAB8//////xwAAAAOt/9owAAAAAAOt/9owAAAAAAOt/9owAAAA" +
            "AAOt/9owAAAAAAOt/9owAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHITAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAOt/9zP///HAAA63//aMIu4AAADrf/aMAAAAA" +
            "AAOt/9owAAAAAAA63/2jAAAAAAADrf/aMAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==";
        static List<Glyph> Stored()
        {
            var all = new List<Glyph>(); byte[] b = Convert.FromBase64String(Chrome);
            for (int i = 0; i + 2 < b.Length; )
            {
                int w = b[i + 1], n = w * Rows; var ink = new float[n]; for (int k = 0; k < n; k++) ink[k] = (k % 2 == 0 ? b[i + 2 + k / 2] >> 4 : b[i + 2 + k / 2] & 15) / 15f;
                all.Add(Finish(((char)b[i]).ToString(), 0, w, ink)); i += 2 + (n + 1) / 2;
            }
            return all;
        }

        // From the drawing in colour also those in grey.
        static Glyph Finish(string text, int step, int w, float[] ink)
        {
            var g = new Glyph { Text = text, Step = step, W = w, Ink = new float[4][], Weight = new double[4] }; g.Ink[0] = ink;
            for (int kind = 1; kind < 4; kind++)
            {
                g.Ink[kind] = new float[ink.Length];
                for (int y = 0; y < Rows; y++) for (int x = 0; x < w; x++) { int whole = x - (x - Pad + kind - 1 + 30) % 3; float sum = 0; for (int t = 0; t < 3; t++) if (whole + t >= 0 && whole + t < w) sum += ink[y * w + whole + t] / 3; g.Ink[kind][y * w + x] = sum; }
            }
            for (int kind = 0; kind < 4; kind++) foreach (float v in g.Ink[kind]) g.Weight[kind] += v * v;
            return g;
        }

        [StructLayout(LayoutKind.Sequential)] struct Pair { public ushort First, Second; public int Amount; }
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int GetKerningPairsW(IntPtr d, int n, [Out] Pair[] p);

        // The font itself says which pairs stand closer together.
        static void Pairs(IntPtr dc, List<Glyph> all)
        {
            int n = GetKerningPairsW(dc, 0, null); if (n <= 0) return;
            var pairs = new Pair[n]; GetKerningPairsW(dc, n, pairs); var single = new Dictionary<string, Glyph>(); foreach (Glyph g in all) single[g.Text] = g;
            foreach (Pair p in pairs)
            {
                Glyph a, b; int closer = (int)Math.Round(p.Amount / (Fine / 3.0));
                if (closer > -2 || !single.TryGetValue(((char)p.First).ToString(), out a) || !single.TryGetValue(((char)p.Second).ToString(), out b) || !char.IsLetter(a.Text[0]) || !char.IsLetter(b.Text[0])) continue;
                int step = a.Step + closer + b.Step, w = step + 2 * Pad, shift = a.Step + closer; var ink = new float[w * Rows];
                for (int y = 0; y < Rows; y++)
                {
                    for (int x = 0; x < a.W && x < w; x++) ink[y * w + x] += a.Ink[0][y * a.W + x];
                    for (int x = 0; x < b.W; x++) if (x + shift < w) ink[y * w + x + shift] = Math.Min(1, ink[y * w + x + shift] + b.Ink[0][y * b.W + x]);
                }
                all.Add(Finish(a.Text + b.Text, step, w, ink));
            }
        }

        static float Part(int[] raw, int wide, int third, int y, int part)
        {
            int n = 0; for (int q = 0; q < third; q++) { int at = part * third + q; if (at >= 0 && at < wide && (raw[y * wide + at] & 255) > 127) n++; }
            return n / (float)third;
        }

        // The title between the upper edge of the panel and the thin line under it, or null.
        public static string Read(Shot s, Bitmap window, Rectangle panel, int ratesAt)
        {
            int line = Edge(s, panel, ratesAt - 27, ratesAt - 38), top = line < 0 ? -1 : Edge(s, panel, line - 24, line - 70);
            if (top < 0) return null;
            // A long name takes two lines. Each begins with a capital, which stands eight rows over the base line.
            string all = ""; bool sure = true, clear = true; Rectangle box = Rectangle.Empty; int lines = 0, rest = 0;
            for (int y = top + 4; y < line - 2; y++)
            {
                bool bright = false; for (int x = panel.X; x < panel.Right - 2 && !bright; x++) bright = s.P[(y * s.W + x) * 4 + 2] > 200;
                if (!bright) continue;
                bool good = false, plain = false; string part = ++lines > 2 ? null : ReadLine(s, panel, y + 8, ref good, ref plain, ref box);
                if (part == null) return null;
                all += (all == "" ? "" : " ") + part.Trim(); sure &= good; clear &= plain; y += 11; rest = y;
            }
            if (lines == 0 || line - rest > 14) return null;
            string name = Spell(all); if (name == null) return null;
            string same = Same(name);
            // A clear reading is right as it stands: "Warzone III" is not a badly read "Warzone IV". A number never changes either.
            if (same != null && (string.Equals(same, name, StringComparison.OrdinalIgnoreCase) || !(sure && clear) && Number(same) == Number(name))) return same;
            // A new name: every letter must be right. When one is a little less clear, Windows must see roughly the same.
            if (!sure || name.Length < 4) return null;
            if (clear) return name;
            foreach (float enlarge in new[] { 6f, 5f, 3f, 2f, 1.5f })
            {
                string seen = null; try { seen = WindowsText.Plain(window, Rectangle.Inflate(box, 6, 3), enlarge); } catch (Exception) { }
                if (seen != null && Apart(seen, name) <= name.Length * 0.4) return name;
            }
            return null;
        }

        // A horizontal line over the whole panel, looked for upwards.
        static int Edge(Shot s, Rectangle panel, int from, int to)
        {
            for (int y = from; y >= to && y > 1; y--)
            {
                int brighter = 0;
                for (int k = 0; k < 16; k++) { int x = panel.X + 24 + k * (panel.Width - 50) / 15; if (Green(s, x, y) - Green(s, x, y - 1) > 9) brighter++; }
                if (brighter >= 15) return y;
            }
            return -1;
        }
        static int Green(Shot s, int x, int y) { return s.P[(y * s.W + x) * 4 + 1]; }

        static string ReadLine(Shot s, Rectangle panel, int baseLine, ref bool sure, ref bool clear, ref Rectangle box)
        {
            lock (one) if (glyphs == null) glyphs = Draw();
            if (glyphs.Count == 0 || baseLine - Above < 0 || baseLine + Rows - Above > s.H) return null;
            // The title is brighter than "2h 59m elapsed" to the right of it. That tells where it ends.
            int left = -1, right = -1;
            for (int x = panel.X; x < panel.Right - 2; x++)
                for (int y = baseLine - 8; y < baseLine; y++) if (s.P[(y * s.W + x) * 4 + 2] > 200) { if (left < 0) left = x; right = x; break; }
            if (left < 0 || left - panel.X > 22 || right - left < 8) return null;
            // Behind the last letter must be plain background: something lying over the end would leave a shorter name that looks fine.
            for (int y = baseLine - 9; y < baseLine + 3; y++)
                for (int c = 0; c < 3; c++) if (Math.Abs(s.P[(y * s.W + right + 3) * 4 + c] - s.P[(y * s.W + left - 4) * 4 + c]) > 8 || Math.Abs(s.P[(y * s.W + right + 5) * 4 + c] - s.P[(y * s.W + left - 4) * 4 + c]) > 8) return null;
            // Letters only make the background lighter. Where it is darker, something lies over the title.
            for (int y = baseLine - 9; y < baseLine + 3; y++)
                for (int x = left - 3; x <= right + 5; x++)
                    for (int c = 0; c < 3; c++) if (s.P[(y * s.W + left - 4) * 4 + c] - s.P[(y * s.W + x) * 4 + c] > 4) return null;
            int x0 = left - 3, w = right - left + 8, wide = 3 * w;
            var here = new Rectangle(left, baseLine - 9, right - left + 1, 13); box = box.IsEmpty ? here : Rectangle.Union(box, here);
            // Shades between the background, which is plain, and the colour of the title: for each third of a pixel its own colour.
            var pic = new float[wide * Rows]; int[] full = { 240, 232, 223 }; double colour = 0, all = 0;
            for (int y = 0; y < Rows; y++)
                for (int c = 0; c < 3; c++)
                {
                    int row = baseLine - Above + y, back = s.P[(row * s.W + x0 - 1) * 4 + 2 - c];
                    for (int x = 0; x < w; x++) pic[y * wide + 3 * x + c] = Math.Max(0, Math.Min(1.05f, (s.P[(row * s.W + x0 + x) * 4 + 2 - c] - back) / (float)(full[c] - back)));
                }

            for (int i = 0; i < pic.Length; i += 3) { colour += Math.Abs(pic[i] - pic[i + 1]) + Math.Abs(pic[i + 2] - pic[i + 1]); all += pic[i] + pic[i + 1] + pic[i + 2]; }
            bool grey = colour < all * 0.1;

            // The cheapest row of letters from left to right. Letters may stand a third of a pixel off, or closer together as in "Pa".
            int n = glyphs.Count; var cost = new double[n, wide + 1]; for (int g = 0; g < n; g++) for (int x = 0; x <= wide; x++) cost[g, x] = -1;
            var best = new double[wide + 40]; var from = new int[wide + 40]; var with = new int[wide + 40]; var stands = new int[wide + 40];
            for (int i = 0; i < best.Length; i++) best[i] = double.MaxValue;
            for (int i = 0; i <= 12; i++) { best[i] = Empty(pic, wide, 0, i); from[i] = -1; }
            for (int i = 0; i < wide; i++)
            {
                if (best[i] == double.MaxValue) continue;
                for (int g = -1; g < n; g++)
                {
                    int step = g < 0 ? Blank : glyphs[g].Step;
                    for (int d = -2; d <= 1; d++)
                    {
                        int at = i + d, to = at + step; if (at < 0 || to >= best.Length) continue;
                        double c = g < 0 ? Empty(pic, wide, at, to) : cost[g, at] >= 0 ? cost[g, at] : (cost[g, at] = Cost(pic, wide, glyphs[g], at, grey));
                        c += best[i] + (d == 0 ? 0 : d == -2 ? 0.25 : 0.1) + 0.15;
                        if (c < best[to]) { best[to] = c; from[to] = i; with[to] = g; stands[to] = at; }
                    }
                }
            }
            int end = -1; double least = double.MaxValue;
            for (int i = 3 * (right - left + 1); i < best.Length; i++) if (best[i] < double.MaxValue) { double c = best[i] + Empty(pic, wide, i, wide); if (c < least) { least = c; end = i; } }
            if (end < 0) return null;
            var text = new StringBuilder(); var places = new List<int>(); var kinds = new List<int>();
            for (int i = end; from[i] >= 0; i = from[i]) { text.Insert(0, with[i] < 0 ? " " : glyphs[with[i]].Text); places.Insert(0, stands[i]); kinds.Insert(0, with[i]); }

            // Every letter by itself: how far it is from the picture, and how much further the next best one.
            double worst = Empty(pic, wide, end, wide) > 0.6 ? 1 : 0, close = 99;
            for (int i = 0; i < kinds.Count; i++)
            {
                // Ink in a space is a sign that is not known here, such as a full stop.
                if (kinds[i] < 0) { if (Empty(pic, wide, places[i] + 2, places[i] + Blank - 2) > 0.6) worst = 1; continue; }
                Glyph g = glyphs[kinds[i]]; double own = Near(pic, wide, g, places[i], grey), other = double.MaxValue;
                foreach (Glyph o in glyphs)
                {
                    if (o == g || Math.Abs(o.Step - g.Step) > 3 || Twins(o.Text, g.Text)) continue;
                    other = Math.Min(other, Near(pic, wide, o, places[i], grey));
                }
                worst = Math.Max(worst, own / g.Weight[0]); close = Math.Min(close, other / Math.Max(0.3, own));
            }
            // Nothing that fits badly, and nothing where another letter fits nearly as well.
            sure = worst <= 0.32 && close >= 1.5; clear = worst <= 0.16 && close >= 2.2;
            return text.ToString();
        }

        // ---- Spelling ----

        static readonly List<string> known = new List<string> { "Asura Palace", "Baby Roshamuul" };
        static readonly string[] Small = { "of", "the", "and", "in", "at", "to", "on", "de", "la" };

        // Names that were accepted before, for example those in the history.
        public static void Know(IEnumerable<string> names)
        {
            lock (known) foreach (string s in names) if (!string.IsNullOrEmpty(s) && !known.Contains(s)) known.Add(s);
        }

        // "l" and "I" look much the same, and so do "O" and "0": the word tells them apart. Null when it is not written like a name.
        static string Spell(string read)
        {
            var words = read.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int k = 0; k < words.Length; k++)
            {
                if (k > 0 && Regex.IsMatch(words[k], "^-?[0-9]{1,3}$")) continue;
                string w = words[k].Trim('-', '\''); if (w == "") return null;
                string one = w.Replace('l', 'I').Replace('1', 'I'), digits = w.Replace('l', '1').Replace('I', '1').Replace('O', '0');
                if (Regex.IsMatch(one, "^(I{1,3}|IV|V|VI{1,3}|IX|X|XI{1,3})$") && k > 0) { words[k] = one; continue; }
                if (Regex.IsMatch(digits, "^[0-9]{1,3}$") && Regex.IsMatch(w, "[0-9]")) { words[k] = digits; continue; }
                var s = new StringBuilder(w);
                for (int i = 0; i < s.Length; i++)
                {
                    bool start = i == 0 || s[i - 1] == '-' || s[i - 1] == '\'' && i == 2;
                    if ("Il1".IndexOf(s[i]) >= 0) s[i] = start ? 'I' : 'l'; else if (s[i] == '0') s[i] = start ? 'O' : 'o';
                }
                w = s.ToString(); string low = w.StartsWith("I") ? "l" + w.Substring(1) : w;
                if (k > 0 && Array.IndexOf(Small, low) >= 0) { words[k] = low; continue; }
                if (!Regex.IsMatch(w, "^[A-Z][a-z]*('[A-Za-z][a-z]*|-[A-Za-z][a-z]*)*$") || w.Length < 2) return null;
                words[k] = w;
            }
            return words.Length == 0 ? null : string.Join(" ", words);
        }

        // The number at the end of a name, such as "III" or "2", or nothing.
        static string Number(string name) { return Regex.Match(name, " ([IVX]+|-?[0-9]+)$").Value; }

        // How many letters differ.
        static int Apart(string a, string b)
        {
            var row = new int[b.Length + 1]; for (int j = 0; j < row.Length; j++) row[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int corner = row[0]; row[0] = i;
                for (int j = 1; j <= b.Length; j++) { int up = row[j]; row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1)); corner = up; }
            }
            return row[b.Length];
        }

        // The known name that is meant, or null.
        static string Same(string read)
        {
            string near = null; int best = 99, next = 99;
            lock (known) foreach (string s in known) { int d = Apart(read, s); if (d < best) { next = best; best = d; near = s; } else if (d < next) next = d; }
            return near != null && best <= (near.Length >= 10 ? 2 : near.Length >= 6 ? 1 : 0) && next >= best + 2 ? near : null;
        }

        // Letters that look the same at this size; the word around them tells which one it is.
        static bool Twins(string a, string b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i] && !("Il".IndexOf(a[i]) >= 0 && "Il".IndexOf(b[i]) >= 0) && !("O0".IndexOf(a[i]) >= 0 && "O0".IndexOf(b[i]) >= 0)) return false;
            return true;
        }

        static double Near(float[] pic, int wide, Glyph g, int at, bool grey) { double v = double.MaxValue; for (int d = -1; d <= 1; d++) if (at + d >= 0) v = Math.Min(v, Cost(pic, wide, g, at + d, grey)); return v; }

        static double Cost(float[] pic, int wide, Glyph g, int at, bool grey)
        {
            double sum = 0; float[] ink = g.Ink[grey ? 1 + at % 3 : 0];
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < g.Step; x++) { int p = at + x; float v = p < wide ? pic[y * wide + p] : 0, e = v - ink[y * g.W + x + Pad]; sum += e * e; }
            return sum;
        }

        static double Empty(float[] pic, int wide, int from, int to)
        {
            double sum = 0; for (int y = 0; y < Rows; y++) for (int x = Math.Max(0, from); x < Math.Min(wide, to); x++) { float v = pic[y * wide + x]; sum += v * v; }
            return sum;
        }
    }

    // ---- Windows text recognition: the slow second choice for the panel ----

    // Reads the same spot in slightly different ways and accepts a result once two readings agree and its width fits the text.
    static string Agree(Bitmap b, Shot shot, Rectangle word, Regex shape, double zoom, double em)
    {
        int gap;
        var at = new Rectangle(word.X, word.Y, NumberEnd(shot, word, zoom, out gap) - word.X, word.Height);
        var seen = new Dictionary<string, int>();
        foreach (int margin in new[] { 6, 4, 8 })
            foreach (float enlarge in new[] { 2f, 2.5f, 3f, 1.5f })
            {
                string s;
                try { s = WindowsText.Recognise(b, Rectangle.Intersect(Rectangle.Inflate(at, margin, margin), new Rectangle(0, 0, b.Width, b.Height)), enlarge); }
                catch (Exception) { return null; } // not available on this PC
                if (s == null) return null;
                if (!shape.IsMatch(s)) continue;
                // A lost or added character shows in the width. The letters' own side margins make text up to about 2 pixels narrower.
                double width = 0;
                foreach (char c in s) width += Advance(c) * em * zoom;
                if (Math.Abs(width - 1.3 * zoom - at.Width) > 2.2 * zoom) continue;
                int count; seen.TryGetValue(s, out count);
                seen[s] = ++count;
                if (count >= 2 && seen.Count == 1) return s;
                if (count >= 4) return s; // readings disagreed: ask for a clear majority
            }
        return null;
    }

    // The column where a number ends, leaving out the small "gp" behind amounts of gold. That starts lower than the digits and
    // reaches below them, which tells it from the "m" in "1.1m".
    // gap: how far the "gp" stands from the number, or 0 when there is none.
    static int NumberEnd(Shot shot, Rectangle w, double zoom, out int gap)
    {
        int blank = 0, high = w.Bottom, low = 0;
        for (int x = w.Right - 1; x > w.Left; x--)
        {
            int first = w.Bottom;
            for (int y = w.Top; y < w.Bottom && first == w.Bottom; y++) if (shot.Lit(x, y)) first = y;
            if (first < w.Bottom)
            {
                if (blank >= 3 * zoom && high >= w.Top + 3 * zoom && low >= w.Top + 10.6 * zoom) { gap = blank; return x + 1; }
                high = Math.Min(high, first); blank = 0;
                // Its lower end can be dim enough to fall outside the word, so look a little further and less strictly.
                for (int y = first; y < Math.Min(shot.H, w.Top + (int)(14 * zoom)); y++) if (shot.P[(y * shot.W + x) * 4 + 2] > 100) low = Math.Max(low, y);
            }
            else blank++;
        }
        gap = 0;
        return w.Right;
    }

    // Kept apart so that a PC without this part of Windows only loses the second choice, not the whole reader.
    static class WindowsText
    {
        static readonly OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
        static readonly object one = new object(); // one reading at a time: it uses all processor cores anyway

        // The text of a piece of the picture, with its spaces.
        public static string Plain(Bitmap src, Rectangle part, float enlarge)
        {
            if (engine == null) return null;
            using (var piece = new Bitmap(part.Width + 8, part.Height + 8, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(piece)) { g.Clear(src.GetPixel(part.X, part.Y)); g.DrawImage(src, new Rectangle(4, 4, part.Width, part.Height), part, GraphicsUnit.Pixel); }
                return string.Join(" ", Words(piece, enlarge).ToArray());
            }
        }

        // Everything that can be read in a whole picture.
        public static List<string> Words(Bitmap src, float enlarge)
        {
            var all = new List<string>();
            if (engine == null) return all;
            int w = (int)(src.Width * enlarge), h = (int)(src.Height * enlarge);
            if (w > OcrEngine.MaxImageDimension || h > OcrEngine.MaxImageDimension) return all;
            var bytes = new byte[w * h * 4];
            using (var big = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(big)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(src, new Rectangle(0, 0, w, h), new Rectangle(0, 0, src.Width, src.Height), GraphicsUnit.Pixel); }
                var data = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                big.UnlockBits(data);
            }
            foreach (string[] line in Lines(bytes, w, h)) all.AddRange(line);
            return all;
        }

        // White and gold text are both bright in the red channel: they are made dark on a light background.
        static List<string[]> Lines(byte[] bytes, int w, int h)
        {
            for (int i = 0; i < bytes.Length; i += 4)
            {
                bytes[i] = bytes[i + 1] = bytes[i + 2] = (byte)(255 - bytes[i + 2]);
                bytes[i + 3] = 255;
            }
            var writer = new DataWriter();
            writer.WriteBytes(bytes);
            var all = new List<string[]>();
            lock (one)
                using (var soft = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied))
                {
                    var work = engine.RecognizeAsync(soft);
                    while (work.Status == AsyncStatus.Started) Thread.Sleep(1);
                    foreach (var line in work.GetResults().Lines)
                    {
                        var words = new List<string>(); foreach (var word in line.Words) words.Add(word.Text.ToLowerInvariant());
                        all.Add(words.ToArray());
                    }
                }
            return all;
        }

        public static string Recognise(Bitmap src, Rectangle part, float enlarge)
        {
            if (engine == null) return null;
            const int edge = 20;
            int w = (int)(part.Width * enlarge) + 2 * edge, h = (int)(part.Height * enlarge) + 2 * edge;
            var bytes = new byte[w * h * 4];
            using (var big = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(big))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.Clear(src.GetPixel(part.X + 1, part.Y + 1));
                    g.DrawImage(src, new Rectangle(edge, edge, w - 2 * edge, h - 2 * edge), part, GraphicsUnit.Pixel);
                }
                var data = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                big.UnlockBits(data);
            }
            string text = "";
            foreach (string[] line in Lines(bytes, w, h))
                foreach (string s in line)
                {
                    if (s.StartsWith("g")) break; // a corner of the "gp" label
                    text += s;
                }
            return text.Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-');
        }
    }

    // ---- Hunting time left: "5h 58m of hunting left" in the card on the left ----

    // This text is 6 pixels high and coloured at the edges (Chrome smooths it per colour stripe), so all three colours are compared.
    // It always starts at the same place, so every digit has only a few possible positions, each with its own drawings:
    //   column   0  5   12 13   16   21      0-4 and 16-20 share one set of drawings (kind A), 12-15 is kind B, 5-8 kind C
    //            5  h       5    8   m of
    //            1  h       7m of
    //            5  9m of
    // Kinds H and T are the "h" and the "m of" behind the digits. Hours of two digits were never sampled and give null.
    internal const int TimeRows = 8;                             // one empty row above and below the digits
    internal class Mark { public char Kind, Letter; public int W; public float[] Shade; }

    const double SameTime = 0.07;   // these drawings repeat almost exactly: real matches stay below 0.04, other digits start at 0.24

    static int? ReadTime(Shot shot, int left)
    {
        // The line moves up and down with what the card shows above it.
        int bottom = Math.Min(shot.H - TimeRows - 1, 330);
        if (left < 8 || left + 60 > shot.W) return null;
        int? found = null;
        for (int y = 60; y < bottom; y++)
            for (int x = left - 2; x <= left + 2; x++)
                foreach (string form in new[] { "h1", "h2", "m2", "m1" })
                {
                    int? minutes = ReadForm(shot, x, y, form);
                    if (minutes == null) continue;
                    if (found != null && found != minutes) return null; // two different answers: trust neither
                    found = minutes;
                }
        return found;
    }

    // form: "h1" is "1h 7m", "h2" is "1h 57m", "m2" is "57m", "m1" is "7m".
    static int? ReadForm(Shot shot, int x, int y, string form)
    {
        bool hours = form[0] == 'h', two = form[1] == '2';
        int tail = (hours ? 16 : 5) + (two ? (hours ? 5 : 4) : 0);
        // "m of" after the digits proves that this is the right line and tells how many digits there are.
        if (!Fits(shot, x + tail, y, 'T', hours ? (two ? '2' : '1') : (two ? '3' : '2'))) return null;
        if (hours && !Fits(shot, x + 5, y, 'H', 'h')) return null;
        for (int j = 0; j < TimeRows; j++) for (int i = -5; i < -1; i++) if (Level(shot, x + i, y + j, 1) > 0.15) return null; // something before it, like a third digit

        int? h = 0, tens = 0, ones;
        if (hours) { h = Digit(shot, x, y, 'A'); if (two) tens = Digit(shot, x + 12, y, 'B'); ones = two ? Digit(shot, x + 16, y, 'A') : Digit(shot, x + 12, y, 'B'); }
        else { if (two) tens = Digit(shot, x, y, 'A'); ones = two ? Digit(shot, x + 5, y, 'C') : Digit(shot, x, y, 'A'); }
        if (h == null || tens == null || ones == null || tens > 5 || (hours && h == 0) || (two && tens == 0)) return null;
        return h * 60 + tens * 10 + ones;
    }

    static int? Digit(Shot shot, int x, int y, char kind)
    {
        Mark best = null; double bestOff = double.MaxValue, otherOff = double.MaxValue;
        foreach (var m in Marks)
        {
            if (m.Kind != kind) continue;
            double off = Off(shot, x, y, m, double.MaxValue);
            if (off < bestOff) { otherOff = bestOff; best = m; bestOff = off; } else if (off < otherOff) otherOff = off;
        }
        return best != null && bestOff < SameTime && otherOff > 2 * SameTime ? best.Letter - '0' : (int?)null;
    }

    static bool Fits(Shot shot, int x, int y, char kind, char letter)
    {
        foreach (var m in Marks) if (m.Kind == kind && m.Letter == letter) return Off(shot, x, y, m, SameTime) < SameTime;
        return false;
    }

    static double Off(Shot shot, int x, int y, Mark m, double limit)
    {
        double sum = 0, stop = limit == double.MaxValue ? limit : limit * limit * m.Shade.Length; int k = 0;
        for (int j = 0; j < TimeRows && sum < stop; j++)
            for (int i = 0; i < m.W; i++)
                for (int c = 0; c < 3; c++, k++) { double e = Level(shot, x + i, y + j, c) - m.Shade[k]; sum += e * e; }
        return sum >= stop ? double.MaxValue : Math.Sqrt(sum / m.Shade.Length);
    }

    // Shade of one colour (0 red, 1 green, 2 blue) between the card's blue and the text's off-white, which are always the same.
    internal static double Level(Shot shot, int x, int y, int colour)
    {
        int v = shot.P[(y * shot.W + x) * 4 + 2 - colour];
        double from = colour == 0 ? 0x12 : colour == 1 ? 0x2B : 0x46, to = colour == 0 ? 0xF0 : colour == 1 ? 0xE6 : 0xDA;
        return (v - from) / (to - from);
    }

    // ---- Supplies: "~2h 20m" under a count in the card on the left ----

    static readonly Regex SupplyTime = new Regex(@"^~(?:([1-9])h(?:([1-5])0m)?|([1-5]?)(\d)m)$"); // the game rounds to 5 minutes, above an hour to 10

    // The time of the supply that runs out first. Null when no tile shows a time, or when one that cannot be read might be the shortest.
    // plenty: at least one tile says "6h+" and all others show no time at all.
    static int? ReadSupplies(Shot shot, int border, Page page, out bool plenty)
    {
        plenty = false;
        // Tiles stand in two columns with a fixed height. All of them must be found, in one unbroken block inside the card's frame:
        // a tile that is scrolled away or covered could be the one that matters.
        // The frames of the tiles are one pixel wide, so the exact place is looked for: the border width can be a pixel or two off.
        int left = 0;
        var tops = new List<int>();
        foreach (int side in new[] { 0, -1, 1, -2, 2 })
        {
            left = border + 18 + side;
            for (int y = 200; y < shot.H - 45; y++) if (IsTile(shot, left, y, page.TileWidth)) { tops.Add(y); y += 30; }
            if (tops.Count > 0) break;
        }
        int right = left + page.TileStep, x = left + 35;
        if (tops.Count == 0) return null;
        for (int i = 1; i < tops.Count; i++) if (tops[i] - tops[i - 1] < 36 || tops[i] - tops[i - 1] > 37) return null;
        int first = tops[0], last = tops[tops.Count - 1];
        if (!Near(shot, x, first - 36, 0x57, 0x78, 0xA4) && !Near(shot, x, first - 35, 0x57, 0x78, 0xA4)) return null;
        bool closed = false;
        for (int y = last + 36; y <= last + 41 && !closed; y++) closed = Near(shot, x, y, 0x3C, 0x5F, 0x90);
        // A low window cuts the list off at the bottom of the page. The supplies in use come first, so what shows is taken as the answer.
        if (!closed && (!IsLow(page) || last + 74 < shot.H)) return null;

        int shortest = int.MaxValue, unread = int.MaxValue;
        foreach (int top in tops)
        {
            int least;
            int? minutes = ReadTile(shot, left + page.TileWidth - 38, top, out least);
            if (minutes != null) shortest = Math.Min(shortest, minutes.Value); else unread = Math.Min(unread, least);
            if (IsTile(shot, right, top, page.TileWidth))
            {
                minutes = ReadTile(shot, right + page.TileWidth - 38, top, out least);
                if (minutes != null) shortest = Math.Min(shortest, minutes.Value); else unread = Math.Min(unread, least);
            }
            else if (top != last) return null; // only the last row may be half empty
        }
        plenty = shortest == int.MaxValue && unread == SixHours;
        return shortest == int.MaxValue || unread <= shortest ? (int?)null : shortest;
    }

    static bool Near(Shot shot, int x, int y, int r, int g, int b)
    {
        int i = (y * shot.W + x) * 4;
        return x >= 0 && y >= 0 && x < shot.W && y < shot.H && Math.Abs(shot.P[i + 2] - r) < 10 && Math.Abs(shot.P[i + 1] - g) < 10 && Math.Abs(shot.P[i] - b) < 10;
    }

    // Is there a tile with its top left corner here? A "-1" floating up from the count can hide part of the frame on the right side.
    static bool IsTile(Shot shot, int x, int y, int width)
    {
        if (x + width >= shot.W || y + 31 >= shot.H) return false;
        for (int i = 8; i < 36; i += 3) if (!Near(shot, x + i, y, 0x45, 0x61, 0x7F)) return false;
        int bottom = Near(shot, x + 20, y + 30, 0x45, 0x61, 0x7F) ? y + 30 : y + 29;
        for (int i = 8; i < 36; i += 3) if (!Near(shot, x + i, bottom, 0x45, 0x61, 0x7F)) return false;
        return Near(shot, x, y + 18, 0x45, 0x61, 0x7F) && Near(shot, x + width, y + 18, 0x45, 0x61, 0x7F);
    }

    const int SixHours = 100000; // stands for "6h+", which is longer than any time shown

    // The time in one tile, or null. least: how short the time could be when it cannot be read; SixHours for "6h+" and int.MaxValue
    // when there is no time at all.
    static int? ReadTile(Shot shot, int x0, int top, out int least)
    {
        const int w = 37, h = 7;
        int y0 = top + 17; // x0 is right of the icon; the digits stand in rows 1 to 5 of this area
        var back = new double[3]; var sum = new double[3];
        for (int c = 0; c < 3; c++)
        {
            for (int x = 0; x < w; x++) back[c] += shot.P[((y0 + h) * shot.W + x0 + x) * 4 + c] / (double)w;
            for (int y = 1; y < 6; y++) for (int x = 0; x < w; x++) sum[c] += shot.P[((y0 + y) * shot.W + x0 + x) * 4 + c] - back[c];
        }
        // Without a time the count stands in the middle of the tile and ends above the last two of these rows.
        bool any = false;
        for (int y = 4; y < 7; y++) for (int x = 0; x < w; x++) for (int c = 0; c < 3; c++)
            if (Math.Abs(shot.P[((y0 + y) * shot.W + x0 + x) * 4 + c] - back[c]) > 14) any = true;
        least = int.MaxValue;
        if (!any) return null;

        // Times are gold when they are short and blue-grey when there is no hurry. For any other colour, such as a warning red,
        // the brightest value of each colour channel stands in for the text colour.
        double[] full = sum[2] > 1.5 * sum[0] ? new double[] { 0x8A, 0xD2, 0xF0 } : new double[] { 0xDB, 0xC8, 0xB9 };
        var brightest = new double[3];
        for (int c = 0; c < 3; c++) for (int y = 1; y < 6; y++) for (int x = 0; x < w; x++) brightest[c] = Math.Max(brightest[c], shot.P[((y0 + y) * shot.W + x0 + x) * 4 + c]);
        string s = null; int end = 0, first = w;
        for (int attempt = 0; attempt < 2 && s == null; attempt++)
        {
            if (attempt == 1) full = brightest;
            var shade = new float[w * h];
            int used = 0;
            for (int c = 0; c < 3; c++)
            {
                if (full[c] - back[c] < 50) continue; // too close to the background to tell anything
                used++;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                    shade[y * w + x] += (float)Math.Max(0, Math.Min(1, (shot.P[((y0 + y) * shot.W + x0 + x) * 4 + c] - back[c]) / (full[c] - back[c])));
            }
            if (used == 0) break;
            first = w;
            for (int k = 0; k < shade.Length; k++) { shade[k] /= used; if (k >= w && shade[k] > 0.3) first = Math.Min(first, k % w); }
            s = FollowLetters(shade, w, h, first - 2, 1, Supplies, out end);
        }
        bool whole = Math.Abs(end - 33.5) <= 2; // all texts end at the same place on the right
        if (whole && s == "6h+") { least = SixHours; return null; }
        if (whole && s == "<1m") return 0; // less than a minute
        Match m = SupplyTime.Match(s ?? "");
        if (whole && m.Success)
        {
            if (m.Groups[1].Success) return int.Parse(m.Groups[1].Value) * 60 + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) * 10 : 0);
            int few = (m.Groups[3].Length > 0 ? int.Parse(m.Groups[3].Value) * 10 : 0) + int.Parse(m.Groups[4].Value);
            if (few > 0) return few;
        }
        least = first <= 8 ? 60 : 0; // only a time with hours and minutes is this wide
        return null;
    }

    // ---- Every supply with its count and its little picture, in the card on the left ----

    // In a hunt the tiles have rounded frames, in town square ones. What the character can not use yet stands there with a dashed frame
    // and a lock. All of them must be found, in one unbroken block inside the card, and every count must be certain: otherwise null.
    // Such a moment passes quickly, for example when a "-1" floats over a number, so the next picture mostly has them all.
    static List<SupplyItem> ReadItems(Shot shot, Bitmap window, int border, Page page)
    {
        int left = 0, first = 0; bool town = false;
        foreach (int side in new[] { 0, -1, 1, -2, 2 })
        {
            for (int y = 200; y < shot.H - 60 && first == 0; y++)
                foreach (bool square in new[] { false, true })
                    if (first == 0 && Framed(shot, border + 18 + side, y, page.TileWidth, square)) { first = y; left = border + 18 + side; town = square; }
            if (first > 0) break;
        }
        if (first == 0) return null;
        int inside = left + 35;
        if (!Near(shot, inside, first - 36, 0x57, 0x78, 0xA4) && !Near(shot, inside, first - 35, 0x57, 0x78, 0xA4)) return null;

        var items = new List<SupplyItem>();
        for (int top = first; ; )
        {
            for (int c = 0; c < 2; c++)
            {
                int x = left + c * page.TileStep; bool dashed = town && Dashed(shot, x, top, page.TileWidth);
                if (dashed || Framed(shot, x, top, page.TileWidth, town))
                {
                    int? count = ReadCount(shot, window, x, top, dashed);
                    if (count == null) return null;
                    items.Add(new SupplyItem { Count = count.Value, Look = LookOf(shot, x, top, dashed) });
                }
                else if (c == 0 || !Even(shot, x, top - 1, page.TileWidth, 32)) return null; // only the last place may be empty
                else if (!Closed(shot, inside, top)) return null;
            }
            if (Closed(shot, inside, top)) return items;
            int next = 0;
            foreach (int step in new[] { 36, 37 })
                if (next == 0 && top + step + 40 < shot.H && (Framed(shot, left, top + step, page.TileWidth, town) || town && Dashed(shot, left, top + step, page.TileWidth))) next = top + step;
            if (next == 0) return null;
            top = next;
        }
    }

    // The lower edge of the card, below the last row of tiles.
    static bool Closed(Shot shot, int x, int top)
    {
        for (int y = top + 36; y <= top + 41; y++) if (Near(shot, x, y, 0x3C, 0x5F, 0x90)) return true;
        return false;
    }

    static bool Framed(Shot shot, int x, int y, int width, bool town)
    {
        if (!town) return IsTile(shot, x, y, width);
        if (x + width >= shot.W || y + 31 >= shot.H) return false;
        for (int i = 4; i < 36; i += 3) if (!Near(shot, x + i, y, 0x2A, 0x48, 0x68)) return false;
        int bottom = Near(shot, x + 20, y + 30, 0x2A, 0x48, 0x68) ? y + 30 : y + 29;
        for (int i = 4; i < 36; i += 3) if (!Near(shot, x + i, bottom, 0x2A, 0x48, 0x68)) return false;
        return Near(shot, x, y + 18, 0x2A, 0x48, 0x68) && Near(shot, x + width, y + 18, 0x2A, 0x48, 0x68);
    }

    // A frame of short lines: more than half of its upper and lower edge is drawn, and the rest is not.
    static bool Dashed(Shot shot, int x, int y, int width)
    {
        if (x + width >= shot.W || y + 31 >= shot.H) return false;
        Func<int, bool> edge = delegate(int row)
        {
            int line = 0, gap = 0;
            for (int i = 3; i < width - 3; i++)
            {
                int blue = shot.P[(row * shot.W + x + i) * 4], other = (shot.P[((row - 1) * shot.W + x + i) * 4] + shot.P[((row + 1) * shot.W + x + i) * 4]) / 2;
                if (Near(shot, x + i, row, 0x1F, 0x3A, 0x57) && blue > other + 12) line++; else if (Math.Abs(blue - other) < 8) gap++;
            }
            return line >= 20 && line <= 54 && gap >= 4;
        };
        return edge(y) && (edge(y + 30) || edge(y + 29));
    }

    // Is there nothing but the card's own background?
    static bool Even(Shot shot, int x0, int y0, int w, int h)
    {
        if (x0 + w >= shot.W || y0 + h >= shot.H) return false;
        for (int c = 0; c < 3; c++)
        {
            int back = shot.P[(y0 * shot.W + x0) * 4 + c];
            for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) if (Math.Abs(shot.P[(y * shot.W + x) * 4 + c] - back) > 12) return false;
        }
        return true;
    }

    // Where the count can stand in a tile: right of the picture, up to the frame. Locked ones have the lock there and the count before it.
    internal const int CountLeft = 24, CountWide = 39;
    static readonly double[][] CountInks = { new double[] { 0xCA, 0xE4, 0xEE }, new double[] { 0xDF, 0xE8, 0xF0 }, new double[] { 0x97, 0xB2, 0xFF }, new double[] { 0x97, 0x81, 0x6E } }; // blue, green, red: hunt, town, none left, locked

    // The count as shades, one row above the digits and seven rows of them. Null when something else lies in the tile. at: the row of the first shade.
    internal static float[] CountShades(Shot shot, int x, int top, bool locked, out int at)
    {
        int x0 = x + CountLeft, w = CountWide - (locked ? 12 : 0); at = 0;
        // The first row with ink is the top of the digits. Anything above it that is not background covers something.
        int high = 0;
        for (int y = top + 2; y < top + 18 && high == 0; y++)
            for (int i = 0; i < (y < top + 8 ? w - 5 : w) && high == 0; i++) // the corner of the frame is round
                for (int c = 0; c < 3; c++) if (Math.Abs(shot.P[(y * shot.W + x0 + i) * 4 + c] - shot.P[((top + 2) * shot.W + x0) * 4 + c]) > 12) { high = y; break; }
        if (high < top + 7 || high > top + 14) return null;
        var back = new double[3]; var full = new double[3];
        for (int c = 0; c < 3; c++)
        {
            for (int i = 0; i < w; i++) back[c] += shot.P[((high - 1) * shot.W + x0 + i) * 4 + c] / (double)w;
            // Nothing here is darker than the tile itself, unless something lies over it.
            for (int y = high; y < high + 7; y++) for (int i = 0; i < w; i++) if (shot.P[(y * shot.W + x0 + i) * 4 + c] < back[c] - 14) return null;
            for (int y = high; y < high + 7; y++) for (int i = 0; i < w; i++) full[c] = Math.Max(full[c], shot.P[(y * shot.W + x0 + i) * 4 + c]);
        }
        // The text has one of a few colours. A number that is dimmed or shines through something has another.
        bool known = false;
        foreach (var ink in CountInks) if (locked == (ink == CountInks[3])) known |= Math.Abs(full[0] - ink[0]) < 14 && Math.Abs(full[1] - ink[1]) < 14 && Math.Abs(full[2] - ink[2]) < 14;
        if (!known) return null;
        at = high - 1;
        var shade = new float[CountWide * GoldLetters.H];
        for (int y = 0; y < GoldLetters.H; y++) for (int i = 0; i < w; i++)
        {
            double v = 0; for (int c = 0; c < 3; c++) v += Math.Max(0, Math.Min(1, (shot.P[((at + y) * shot.W + x0 + i) * 4 + c] - back[c]) / (full[c] - back[c]))) / 3;
            shade[y * CountWide + i] = (float)v;
        }
        return shade;
    }

    internal static double CountStop = 35.75, LockedStop = 23.4;     // where the last digit ends, counted from CountLeft
    static readonly string[] CountForms = { "0", "00", "000", "0,000", "00,000" };

    static int? ReadCount(Shot shot, Bitmap window, int x, int top, bool locked)
    {
        int at; float[] shade = CountShades(shot, x, top, locked, out at);
        if (shade == null) return null;
        double best = 0.17, stop = locked ? LockedStop : CountStop; string text = null; double[] near = null; var clear = new List<string>(); // clear: read without a doubt at some place
        foreach (string form in CountForms)
        {
            double wide = 0; foreach (char c in form) wide += GoldLetters.Wide(c) * CountLetters.Em;
            for (double start = stop - wide - 0.5; start <= stop - wide + 0.5; start += 0.125)
            {
                int before = (int)Math.Floor(start) - 1; bool free = before >= 0; // nothing may stand before it, such as more digits
                for (int i = 0; free && i < before; i++) for (int y = 1; y < GoldLetters.H; y++) if (shade[y * CountWide + i] > 0.2f) { free = false; break; }
                if (!free) break;
                double off; double[] other; string s = Compose(shade, CountWide, CountLetters, form, start, Math.Min(CountWide - 1, (int)Math.Ceiling(start + wide)), Math.Max(best, 0.1), out off, out other, false);
                if (s != null && off < 0.1 && Array.TrueForAll(other, delegate(double v) { return v >= 1; }) && !clear.Contains(s)) clear.Add(s);
                if (s != null && off < best) { best = off; text = s; near = other; }
            }
        }
        if (text == null || text.Length > 1 && text[0] == '0') return null;
        // Two places can fit equally well, and only one of them shows each digit clearly. That is enough when both say the same number.
        bool same = clear.Count == 1 && clear[0] == text, sure = best < 0.1; for (int i = 0; i < near.Length; i++) sure &= near[i] >= 1;
        if (!sure && !same && !SecondSees(window, new Rectangle(x + CountLeft - 1, at - 1, (int)stop + 2, GoldLetters.H + 4), text)) return null;
        return int.Parse(text.Replace(",", ""));
    }

    const string CountDrawings =
        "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" +
        "cAAL0n4wEL0m5gEC3/9gAQAt0gAALfYAEAf2AA";
    internal static GoldLetters CountLetters = new GoldLetters(9.8, 8, CountDrawings);

    static byte[] LookOf(Shot shot, int x, int top, bool locked)
    {
        var look = new byte[1200]; for (int y = 0; y < 20; y++) for (int i = 0; i < 20; i++) for (int c = 0; c < 3; c++) 
        {
            double v = shot.P[((top + 6 + y) * shot.W + x + 4 + i) * 4 + c];
            // Behind a lock it is drawn at 55 percent over the card; without that it looks like any other.
            if (locked) v = (v - 0.45 * (c == 0 ? 0x43 : c == 1 ? 0x29 : 0x11)) / 0.55;
            look[(y * 20 + i) * 3 + c] = (byte)Math.Max(0, Math.Min(255, v));
        }
        return look;
    }

    // Whether two of those little pictures show the same supply. A few are nearly alike (a small red vial in two sizes, two white runes), and
    // some look different from one place to another (arrows). So to find a supply again in a list, FindLook is the better way.
    public static bool SameLook(byte[] a, byte[] b) { return LookDistance(a, b) < 0.325; }

    // Where a supply stands in another list of the same character: the one that looks most like it, when it does so clearly. Or -1.
    public static int FindLook(byte[] look, List<SupplyItem> items)
    {
        int best = -1; double one = double.MaxValue, two = double.MaxValue;
        for (int i = 0; i < items.Count; i++)
        {
            double d = LookDistance(look, items[i].Look);
            if (d < one) { two = one; one = d; best = i; } else if (d < two) two = d;
        }
        return one < 0.42 && two - one > 0.035 && (one < 0.2 || two > one * 1.2) ? best : -1;
    }

    // The game draws the pictures at half their size by leaving pixels out, and which ones depends on where the tile lies. So each pixel is
    // looked for in the other picture around the same place, and what has nothing like it there counts.
    internal static double LookDistance(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != 1200 || b.Length != 1200) return 1;
        double best = 1;
        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { double p = Missing(a, b, dx, dy), q = Missing(b, a, -dx, -dy); best = Math.Min(best, 0.6 * Math.Max(p, q) + 0.4 * Math.Min(p, q)); }
        // How much of it there is, how much of that is white, light blue or orange, and its colour as a whole, hardly depend on the place of the tile.
        int inkA, lightA, glowA, inkB, lightB, glowB; double[] meanA = Ink(a, out inkA, out lightA, out glowA), meanB = Ink(b, out inkB, out lightB, out glowB);
        double hue = 0; for (int c = 0; c < 3; c++) hue += (meanA[c] - meanB[c]) * (meanA[c] - meanB[c]); hue = Math.Sqrt(hue) / 100;
        double glow = Math.Max(glowA, glowB) < 6 ? 0 : Math.Abs(glowA - glowB) / (double)Math.Max(glowA, glowB);
        double size = Math.Abs(inkA - inkB) / (double)Math.Max(1, Math.Max(inkA, inkB)), light = Math.Max(lightA, lightB) < 5 || Math.Min(inkA, inkB) < 60 ? 0 : Math.Abs(lightA - lightB) / (double)Math.Max(lightA, lightB);
        return Math.Min(1, Math.Sqrt(best * best + size * size * (Math.Min(inkA, inkB) < 20 ? 0.3 : 0.8) + light * light * 0.2 + (Math.Min(inkA, inkB) < 60 ? glow * glow * 0.2 : hue * hue * 2)));
    }

    static double Missing(byte[] a, byte[] b, int dx, int dy)
    {
        double sum = 0; int ink = 0;
        for (int y = 3; y < 17; y++) for (int x = 3; x < 17; x++)
        {
            int i = (y * 20 + x) * 3; if (Apart(a, i, BoxInk, 0) < 30) continue;
            double near = 200;
            for (int v = -1; v <= 1; v++) for (int u = -1; u <= 1; u++)
            {
                int X = x + dx + u, Y = y + dy + v; if (X < 0 || Y < 0 || X > 19 || Y > 19) continue;
                near = Math.Min(near, Apart(a, i, b, (Y * 20 + X) * 3));
            }
            sum += near * near; ink++;
        }
        return ink < 6 ? 1 : Math.Sqrt(sum / ink) / 200;
    }

    static double[] Ink(byte[] a, out int ink, out int light, out int glow)
    {
        ink = light = glow = 0; var mean = new double[3];
        for (int y = 3; y < 17; y++) for (int x = 3; x < 17; x++)
        {
            int i = (y * 20 + x) * 3; if (Math.Min(a[i], a[i + 1]) > 95) light++;
            if (a[i + 2] > 170 && a[i + 1] > 70 && a[i] < 60) glow++;
            if (Math.Max(a[i], Math.Max(a[i + 1], a[i + 2])) <= 75) continue;
            ink++; for (int c = 0; c < 3; c++) mean[c] += a[i + c];
        }
        for (int c = 0; c < 3; c++) mean[c] /= Math.Max(1, ink);
        return mean;
    }

    static double Apart(byte[] a, int i, byte[] b, int j) { double d = 0; for (int c = 0; c < 3; c++) d += (a[i + c] - b[j + c]) * (a[i + c] - b[j + c]); return Math.Sqrt(d); }
    static readonly byte[] BoxInk = { 0x32, 0x1D, 0x0B };
    // ---- Next level: "Level 97 · 361,644 / 456,100 XP · 79% · 5 min to level 98" in the bar below the game picture ----

    static readonly Regex LevelTime = new Regex(@"^(?:(\d{1,2})h)?(\d{1,2})$");

    static void ReadLevel(Shot shot, int border, Page page, HuntSnapshot found)
    {
        const int h = 8; // one row above and below the digits
        int x0 = border + page.BarLeft, w = shot.W - border - page.BarInset - x0;
        if (w < 300 || shot.H < 300) return;
        for (int up = 79; up >= 77; up--) // the bar keeps its distance to the bottom of the window
        {
            float[] shade = BarShades(shot, x0, shot.H - up, w, h);
            // Both ends of the line are needed: in town the bar shows a skill instead and does not say "to level".
            int start = FindPhrase(shade, w, h, 'L', 0, w / 2), middle = FindPhrase(shade, w, h, 'M', w / 3, w);
            if (start < 0) continue;
            var dots = WipeDots(shade, w, h, start);
            ReadProgress(shot, shade, x0, shot.H - up, w, h, start, middle, dots, found);
            if (middle < 0) return; // just after the start of a hunt the game does not know the time yet
            int dot = -1, end;
            foreach (int d in dots) if (d < middle) dot = d;
            string now = FollowLetters(shade, w, h, start + 21, 0, BarLetters, out end);
            string next = FollowLetters(shade, w, h, middle + 44, 0, BarLetters, out end);
            if (now == null || next == null || now.Length > 4 || next.Length > 4 || now.Contains("h") || next.Contains("h")) return;
            if (int.Parse(next) != int.Parse(now) + 1) return;

            // The time stands between the last dot and "min". Everything from "min" on is wiped, so that reading ends there.
            for (int y = 0; y < h; y++) for (int x = middle; x < w; x++) shade[y * w + x] = 0;
            int first = dot;
            while (first < middle && !Drawn(shade, w, h, first)) first++;
            // The time follows the dot closely. A wider gap means that something hides its first digit.
            if (dot < 0 || first == middle || first - dot > 5) return;
            string time = FollowLetters(shade, w, h, first - 2, 0, BarLetters, out end);
            Match m = LevelTime.Match(time ?? "");
            if (!m.Success || end < middle - 5) return;
            int minutes = int.Parse(m.Groups[2].Value);
            if (m.Groups[1].Success && minutes > 59) return;
            found.LevelMinutes = (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 60 : 0) + minutes;
            found.NextLevel = int.Parse(next);
            return;
        }
    }

    // White letters on a bar that is gold as far as the progress goes and dark brown after it. In the blue channel both are dark,
    // so that channel shows the letters. What the bar itself has of it is taken off, for the gold row by row.
    static readonly int[] GoldRows = { 95, 83, 71, 63, 46, 38, 38, 36 };
    internal static float[] BarShades(Shot shot, int x0, int y0, int w, int h)
    {
        // The letters stand a row lower in the bar of a low window, so the gold is looked up in the bar itself, at its empty left end.
        var goldHere = (int[])GoldRows.Clone();
        const int plain = 12;
        if (shot.P[((y0 - 1) * shot.W + x0 + plain) * 4 + 2] > 128)
            for (int y = 0; y < h; y++) goldHere[y] = shot.P[((y0 + y) * shot.W + x0 + plain) * 4];
        var shade = new float[w * h];
        for (int x = 0; x < w; x++)
        {
            bool gold = shot.P[((y0 - 1) * shot.W + x0 + x) * 4 + 2] > 128;
            for (int y = 0; y < h; y++)
            {
                int back = gold ? goldHere[y] : 20;
                shade[y * w + x] = (float)Math.Max(0, (shot.P[((y0 + y) * shot.W + x0 + x) * 4] - back) / (255.0 - back));
            }
        }
        return shade;
    }

    // Where a stored piece of text stands in the bar, or -1 unless it is there exactly once.
    static int FindPhrase(float[] shade, int w, int h, char which, int from, int to)
    {
        int found = -1;
        for (int x = from; x < to; x++)
        {
            bool here = false;
            foreach (var d in BarPhrases.All) if (d.Letter == which && !here) here = Difference(shade, w, h, x, 0, d, h, 0.15) < 0.12;
            if (!here || found >= 0 && x - found <= 1) continue;
            if (found >= 0) return -1;
            found = x;
        }
        return found;
    }

    static bool Drawn(float[] shade, int w, int h, int x)
    {
        for (int y = 0; y < h; y++) if (shade[y * w + x] > 0.3) return true;
        return false;
    }

    static readonly Regex Percent = new Regex(@"^(\d{1,3})%$");

    // The level itself and "79%", the third part of the line. That has to agree with how far the bar is filled.
    static void ReadProgress(Shot shot, float[] shade, int x0, int y0, int w, int h, int start, int middle, List<int> dots, HuntSnapshot found)
    {
        if (dots.Count != (middle < 0 ? 2 : 3)) return;
        int end, stop = middle < 0 ? w : dots[2] - 1, first = dots[1];
        string now = FollowLetters(shade, w, h, start + 21, 0, BarLetters, out end);
        if (now == null || now.Length > 4 || now.Contains("h") || now.Contains("%")) return;
        var part = (float[])shade.Clone();
        for (int y = 0; y < h; y++) for (int x = stop; x < w; x++) part[y * w + x] = 0;
        while (first < stop && !Drawn(part, w, h, first)) first++;
        if (first == stop || first - dots[1] > 5) return;
        Match m = Percent.Match(FollowLetters(part, w, h, first - 2, 0, BarLetters, out end) ?? "");
        if (!m.Success) return;
        for (int x = end + 1; x < stop; x++) if (Drawn(part, w, h, x)) return;
        int percent = int.Parse(m.Groups[1].Value), filled = 0, from = 7, whole = w - 14; // the bar starts and ends 7 columns inside this area
        for (int x = from; x < w; x++) if (shot.P[((y0 - 1) * shot.W + x0 + x) * 4 + 2] > 128) filled++;
        if (percent > 100 || Math.Abs(filled * 100.0 / whole - percent) > 3) return;
        found.Level = int.Parse(now); found.LevelPercent = percent;
    }

    // Removes the dots between the parts of the line, because a number has to end in empty space.
    // Gives the column after each of them, from a given column on.
    static List<int> WipeDots(float[] shade, int w, int h, int from)
    {
        var all = new List<int>();
        for (int x = 1; x < w - 4; x++)
        {
            if (Drawn(shade, w, h, x - 1) || !Drawn(shade, w, h, x)) continue;
            int end = x; bool small = true;
            for (; end < w - 1 && Drawn(shade, w, h, end) && small; end++)
                for (int y = 0; y < h; y++) if (shade[y * w + end] > 0.3 && (y < 2 || y > 5)) small = false; // a dot stands at half height
            if (!small || end - x > 3) continue;
            for (int c = x - 1; c <= end; c++) for (int y = 0; y < h; y++) shade[y * w + c] = 0;
            if (x > from) all.Add(end);
        }
        return all;
    }
    // ---- Character window: "Hunting time   6h 30m of 8h" with a bar under it ----

    static readonly Regex HandTime = new Regex(@"(?:^|h)(\d{1,2})m");

    static bool IsTrack(Shot s, int x, int y) { return Near(s, x, y, 11, 29, 50); }
    static bool IsFilled(Shot s, int x, int y) { int i = (y * s.W + x) * 4; return s.P[i + 2] > 150 && s.P[i + 2] - s.P[i] > 60; }
    static bool Alike(Shot s, int x, int y, int other) { for (int c = 0; c < 3; c++) if (Math.Abs(s.P[(y * s.W + x) * 4 + c] - s.P[(other * s.W + x) * 4 + c]) > 10) return false; return true; }

    // Chrome rounds its height to four rows or to three, depending on where the window lies.
    static bool IsBar(Shot s, int start, int whole, int y, int high, int seam)
    {
        for (int k = 1; k < 20; k++)
        {
            int at = start + whole * k / 20;
            if (Math.Abs(at - seam) <= 1) at = seam + 2;
            foreach (int row in new[] { y, y + high - 1 }) if (!IsFilled(s, at, row) && !IsTrack(s, at, row)) return false;
            foreach (int row in new[] { y - 1, y + high }) if (IsFilled(s, at, row) || IsTrack(s, at, row)) return false;
            if (!Alike(s, at, y - 1, y - 3) || !Alike(s, at, y + high, y + high + 2)) return false;
        }
        return true;
    }

    // The bar is three or four rows high on a plain background; the level bar in the same window has a border. Its length alone gives the
    // time to a minute or two, so the text only counts when it agrees with the bar.
    static bool ReadHand(Shot s, Bitmap window, HuntSnapshot found)
    {
        for (int y = 40; y < s.H - 12; y++)
            for (int x = 8; x < s.W - 260; x++)
            {
                if (!IsFilled(s, x, y + 2) && !IsTrack(s, x, y + 2)) continue;
                int start = x, filled = 0, seam = -9; bool track = false;
                for (; x < s.W - 8; x++)
                {
                    bool gold = IsFilled(s, x, y + 2);
                    // Where the gold ends inside a pixel, that one has a colour in between.
                    if (!gold && !track && filled > 0 && !IsTrack(s, x, y + 2) && (IsTrack(s, x + 1, y + 2) || IsTrack(s, x + 2, y + 2))) { seam = x; continue; }
                    if (gold ? track : !IsTrack(s, x, y + 2)) break;
                    if (gold) filled++; else track = true;
                }
                int whole = x - start;
                if (whole < 250) continue;
                if (!IsBar(s, start, whole, y, 4, seam) && !IsBar(s, start, whole, y, 3, seam)) continue;
                // The label above its left end and the time above its right end.
                int label = 0, time = 0;
                for (int row = y - 15; row < y - 5; row++)
                {
                    for (int c = start; c < start + 52; c++) if (s.P[(row * s.W + c) * 4 + 2] > 110) label++;
                    for (int c = x - 75; c < x; c++) if (s.Lit(c, row)) time++;
                }
                if (label < 15 || time < 15) continue;
                found.HandPart = (double)filled / whole;
                foreach (float enlarge in new[] { 4f, 3f, 5f })
                {
                    string text = null;
                    try { text = WindowsText.Recognise(window, new Rectangle(x - 76, y - 18, 79, 16), enlarge); } catch (Exception) { }
                    if (text == null) break;
                    Match m = HandTime.Match(text);
                    if (!m.Success) continue;
                    // The minutes come from the text and the hours from the bar: a thin "1" in front is often misread.
                    double bar = found.HandPart.Value * HuntPlan.Max; int over = int.Parse(m.Groups[1].Value), minutes = (int)Math.Round((bar - over) / 60) * 60 + over;
                    if (over < 60 && minutes >= 0 && Math.Abs(minutes - bar) <= 3) { found.HandMinutes = minutes; break; }
                }
                return true;
            }
        return false;
    }

    // ---- Town: "Hunting time   1h 53m" in the card on the left ----

    static readonly Regex TownTime = new Regex(@"^(?:(\d{1,2})h)?(\d{1,2})m$");
    static readonly double[] LabelColour = { 0xDB, 0xC6, 0xB4 }, TitleColour = { 0xDF, 0xE8, 0xF0 }, GoldColour = { 0x6D, 0xB4, 0xD6 }; // blue, green, red

    static void ReadTown(Shot shot, Bitmap window, int border, Page page, HuntSnapshot found)
    {
        // Two texts that only stand together in town: the title of the right panel and the label on the left. Compared with their
        // full colours, so a page dimmed behind a menu does not count.
        int start;
        if (FindText(shot, shot.W - border - page.PanelInset, 28, 90, 'P', TitleColour, out start) < 0) return;
        int row = FindText(shot, border + 11, 100, 420, 'H', LabelColour, out start);
        if (row < 0) return;
        border = start - 17; // measured on the label itself, because the given width can be a pixel or two off
        found.InTown = true; found.Gold = BankGold(shot, window, border, page, row);
        found.TownMinutes = TownMinutes(shot, border + page.CardEnd - 87, row);

        // The time stands on the same line as its label and always ends at the same place on the right.
        const int w = 87, h = 9;
        float[] shade = PlainShades(shot, border + page.CardEnd - 87, row + 1, w, h, GoldColour);
        if (shade == null) return;
        int first = w;
        for (int k = 0; k < shade.Length; k++) if (shade[k] > 0.3) first = Math.Min(first, k % w);
        // Something lying over the start of the time would leave a shorter one, so everything before it must be plain background.
        for (int c = 0; c < 3; c++)
        {
            int back = shot.P[((row + 1) * shot.W + border + page.CardEnd - 87) * 4 + c];
            for (int y = 0; y < h; y++) for (int x = 0; x < first - 3; x++)
                if (Math.Abs(shot.P[((row + 1 + y) * shot.W + border + page.CardEnd - 87 + x) * 4 + c] - back) > 14) return;
        }
        int end;
        string s = FollowLetters(shade, w, h, first - 2, 0, TownLetters, out end);
        if (s == null || Math.Abs(end - 83.5) > 2) return;
        Match m = TownTime.Match(s);
        if (!m.Success) return;
        int minutes = int.Parse(m.Groups[2].Value);
        if (minutes > 59) return;
        minutes += m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 60 : 0;
        // Two ways of reading that do not agree tell nothing.
        found.TownMinutes = found.TownMinutes == null || found.TownMinutes == minutes ? minutes : (int?)null;
    }

    // The same time, put together from the digits of the bank balance: that line has the same letters, and all ten digits are known from it.
    static int? TownMinutes(Shot shot, int x0, int row)
    {
        const int w = 87; const double stop = 83.5, m = 0.8594 * 9.8, h = 0.5918 * 9.8, space = 0.3013 * 9.8, digit = 0.5859 * 9.8;
        int? best = null; double bestOff = 0.14;
        for (int top = row + 1; top <= row + 3; top++)
        {
            if (x0 < 0 || x0 + w > shot.W || top < 1 || top + GoldLetters.H > shot.H) return null;
            var shade = new float[w * GoldLetters.H];
            for (int y = 0; y < GoldLetters.H; y++) for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++) { int back = shot.P[(top * shot.W + x0) * 4 + c]; shade[y * w + x] += (float)(Math.Max(0, Math.Min(1, (shot.P[((top - 1 + y) * shot.W + x0 + x) * 4 + c] - back) / (GoldColour[c] - back))) / 3); }
            foreach (int few in new[] { 2, 1 })
                for (double off = -0.75; off <= 0.75; off += 0.125)
                {
                    double end = stop + off - m, start = end - few * digit, one, two = 0; double[] near;
                    string minutes = Compose(shade, w, BankLetters, few == 2 ? "00" : "0", start, (int)Math.Floor(end) - 1, 0.14, out one, out near, false);
                    if (minutes == null || Array.Exists(near, delegate(double v) { return v < 1; }) || int.Parse(minutes) > 59) continue;
                    // Either nothing more stands before it, or a tall h with one digit before that and nothing further.
                    int left = (int)Math.Floor(start) - 1, hours = 0;
                    if (!Free(shade, w, 0, left))
                    {
                        double from = start - space - h, first = from - digit; bool stem = false;
                        for (int x = (int)from - 1; x <= (int)from + 2; x++) { bool full = x >= 0; for (int y = 0; full && y < 8; y++) full = shade[y * w + x] > 0.4f; stem |= full; }
                        if (!stem || !Free(shade, w, 0, (int)Math.Floor(first) - 1) || !Free(shade, w, (int)Math.Ceiling(start - space) + 1, left)) continue;
                        string before = Compose(shade, w, BankLetters, "0", first, (int)Math.Floor(from) - 1, 0.14, out two, out near, false);
                        if (before == null || near[0] < 1) continue;
                        hours = int.Parse(before); if (hours > 8) continue;
                    }
                    if (Math.Max(one, two) >= bestOff) continue;
                    bestOff = Math.Max(one, two); best = hours * 60 + int.Parse(minutes);
                }
        }
        return best;
    }

    static bool Free(float[] shade, int w, int from, int to)
    {
        for (int x = Math.Max(0, from); x < Math.Min(w, to); x++) for (int y = 1; y < GoldLetters.H; y++) if (shade[y * w + x] > 0.3f) return false;
        return true;
    }

    // Looks for a whole piece of text that starts within a few columns of x. Gives its top row, or -1 unless it is there exactly once.
    // start: the column where it begins.
    static int FindText(Shot shot, int x, int from, int to, char which, double[] colour, out int start)
    {
        const int w = 86;
        int found = -1;
        start = x;
        if (x < 0 || x + w > shot.W) return -1;
        for (int y = from; y < Math.Min(to, shot.H - Texts.H); y++)
        {
            float[] shade = PlainShades(shot, x, y, w, Texts.H, colour);
            if (shade == null) continue;
            double best = 0.09; int at = -1;
            foreach (var d in Texts.All)
                if (d.Letter == which)
                    for (int i = 0; i + d.W <= w; i++)
                    {
                        double off = Difference(shade, w, Texts.H, i, 0, d, Texts.H);
                        if (off < best) { best = off; at = i; }
                    }
            if (at < 0) continue;
            if (found >= 0) return -1;
            start = x + at;
            found = y;
        }
        return found;
    }

    // Shades between the plain background in the first columns of an area and a known text colour. Null when those columns are not plain.
    internal static float[] PlainShades(Shot shot, int x0, int y0, int w, int h, double[] full)
    {
        if (x0 < 0 || y0 < 0 || x0 + w > shot.W || y0 + h > shot.H) return null;
        var shade = new float[w * h];
        for (int c = 0; c < 3; c++)
        {
            int back = shot.P[(y0 * shot.W + x0) * 4 + c];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int v = shot.P[((y0 + y) * shot.W + x0 + x) * 4 + c];
                    if (x < 3 && Math.Abs(v - back) > 8 || full[c] - back < 40 && c > 0) return null;
                    shade[y * w + x] += (float)(Math.Max(0, Math.Min(1, (v - back) / (full[c] - back))) / 3);
                }
        }
        return shade;
    }

    // ---- The gold a character owns: "648,744 gp" above the map in a hunt, "Bank balance" on the card in town ----

    // These digits are only 6 or 7 pixels high and nearly touch, but Chrome draws each of them in just four ways, a quarter pixel apart.
    // So the whole number is put together from the drawings, for every way it could be written, and compared with the picture as one
    // piece. The number counts only when that fits closely and no other digit comes near in any place.
    internal class GoldLetters
    {
        const string Signs = "0123456789,.M";
        public const int W = 9, H = 8;       // of a drawing: one column and one row before the letter itself
        public readonly double Em; public readonly int Rows;
        readonly float[][] all = new float[Signs.Length * 4][];

        public GoldLetters(double em, int rows, string packed)
        {
            Em = em; Rows = rows;
            foreach (var m in Unpack(packed, H, 1)) all[Signs.IndexOf(m.Letter) * 4 + m.Kind] = m.Shade;
            // What no picture showed yet lies halfway between its neighbours, or a quarter pixel beside the only one.
            var known = (float[][])all.Clone();
            for (int k = 0; k < all.Length; k++)
            {
                if (known[k] != null) continue;
                int c = k / 4 * 4, q = k % 4; float[] left = q > 0 ? known[k - 1] : Slide(known[c + 3], -1), right = q < 3 ? known[k + 1] : Slide(known[c], 1);
                if (left == null && right == null) continue;
                var f = new float[W * H];
                for (int i = 0; i < f.Length; i++)
                {
                    int x = i % W;
                    f[i] = left != null && right != null ? (left[i] + right[i]) / 2 : left != null ? left[i] * 0.75f + (x > 0 ? left[i - 1] * 0.25f : 0) : right[i] * 0.75f + (x < W - 1 ? right[i + 1] * 0.25f : 0);
                }
                all[k] = f;
            }
        }

        static float[] Slide(float[] f, int by)
        {
            if (f == null) return null;
            var s = new float[f.Length];
            for (int i = 0; i < s.Length; i++) { int x = i % W - by; if (x >= 0 && x < W) s[i] = f[i - by]; }
            return s;
        }

        public float[] Get(char c, int quarter) { return all[Signs.IndexOf(c) * 4 + quarter]; }
        public static double Wide(char c) { return c == ',' || c == '.' ? 0.3672 : c == 'M' ? 0.7451 : 0.5859; }
    }

    static readonly string[] GoldForms = { "0", "00", "000", "0,000", "00,000", "000,000", "0M", "00M", "000M", "0.0M", "00.0M", "000.0M" };

    // shade: w columns and GoldLetters.H rows, the first of them above the digits. stop: where the number ends, which is always the same
    // place because the line is lined up on the right. So a number can not be cut off there without being seen.
    // begins: whether the number can begin at a column, when what stands before it tells that.
    // at: where the picture of these shades has its left top corner in the window.
    static double? GoldIn(float[] shade, int w, GoldLetters set, double stop, Bitmap window, Point at, Func<double, bool> begins = null)
    {
        double best = 0.17; string text = null; double[] near = null;
        foreach (string form in GoldForms)
        {
            double wide = 0; foreach (char c in form) wide += GoldLetters.Wide(c) * set.Em;
            for (double start = stop - wide - 0.5; start <= stop - wide + 0.5; start += 0.125)
            {
                // Nothing may stand before it, such as more digits.
                int left = (int)Math.Floor(start) - 1; bool free = left >= 5;
                for (int x = left - 5; free && x < left; x++) for (int y = 1; y < GoldLetters.H; y++) if (shade[y * w + x] > 0.3f) { free = false; break; }
                if (!free) break;
                if (begins != null && !begins(start)) continue;
                double off; double[] other; string s = Compose(shade, w, set, form, start, (int)Math.Ceiling(start + wide), best, out off, out other);
                if (s != null && off < best) { best = off; text = s; near = other; }
            }
        }
        if (text == null) return null;
        // When it does not fit closely, or some other digit does nearly as well, the text recognition of Windows has to read the very same number.
        bool sure = best < 0.1; for (int i = 0; i < near.Length; i++) sure &= near[i] >= 1;
        if (!sure && !SecondSees(window, new Rectangle(at.X + (int)stop - 46, at.Y - 2, 46, set.Rows + 6), text)) return null;
        double v; if (!double.TryParse(text.TrimEnd('M').Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return null;
        if (text.Length > 1 && text[0] == '0' && text[1] != '.') return null;
        return text.EndsWith("M") ? Math.Round(v * 1e6) : v;
    }

    // The first line in the card on the left, in town and in a hunt: "Not blessed", or the name of a blessing ("..'s blessing").
    // Null when it is neither for certain.
    static bool? ReadBlessed(Bitmap window, int border, Page page)
    {
        // A long name takes two lines, and then the rest of the card stands lower.
        return ReadBlessed(window, border, page, 87) ?? ReadBlessed(window, border, page, 110) ?? ReadBlessed(window, border, page, 103);
    }

    static bool? ReadBlessed(Bitmap window, int border, Page page, int top)
    {
        var part = Rectangle.Intersect(new Rectangle(border + 39, top, IsLow(page) ? 150 : 105, 20), new Rectangle(0, 0, window.Width, window.Height));
        if (part.Width < 60 || part.Height < 20) return null;
        int yes = 0, no = 0;
        foreach (float enlarge in new[] { 4f, 3f, 5f })
        {
            string s; try { s = WindowsText.Recognise(window, part, enlarge); } catch (Exception) { return null; }
            s = (s ?? "").ToLowerInvariant(); bool not = s.StartsWith("not"), blessing = s.Contains("bless") || s.Contains("lessing") || s.Contains("quen") || s.Contains("cuen") || Regex.IsMatch(s, "ath.{0,3}(ta|2)"); // the last is "A death takes 2.5%", which only stands below a blessing
            if (not && s.Length >= 6 && s.Length <= 14) no++; else if (blessing && s.Length <= 19 && !s.StartsWith("blessings") && !s.Contains("not")) yes++; // not "Blessings protect your hunt stash", the line below "Not blessed"
            if (yes > 0 && no > 0) return null;
            if (yes + no == 2) break;
        }
        return yes + no == 0 ? (bool?)null : yes > 0;
    }

    // What the text recognition of Windows sees on a whole page.
    internal static List<string> WordsOn(Bitmap page) { return WindowsText.Words(page, 2f); }

    static bool SecondSees(Bitmap window, Rectangle part, string text)
    {
        part = Rectangle.Intersect(part, new Rectangle(0, 0, window.Width, window.Height));
        foreach (float enlarge in new[] { 4f, 5f, 3f })
        {
            string s; try { s = WindowsText.Recognise(window, part, enlarge); } catch (Exception) { return false; }
            if (s != null && s.ToUpperInvariant() == text) return true;
        }
        return false;
    }

    // Finds the digits that fit best for one way of writing and one place. off: what is left of the difference, on average for each pixel.
    // near: for each place, how clearly the digit beats the next best one; below 1 is not enough.
    static string Compose(float[] shade, int w, GoldLetters set, string form, double start, int end, double enough, out double off, out double[] near, bool gold = true)
    {
        const int W = GoldLetters.W;
        off = 1; near = null; int n = form.Length; var s = form.ToCharArray(); var col = new int[n]; var quarter = new int[n];
        for (int i = 0; i < n; i++)
        {
            double at = Math.Floor(start * 4 + 0.5) / 4; col[i] = (int)Math.Floor(at); quarter[i] = (int)Math.Round((at - col[i]) * 4); start += GoldLetters.Wide(form[i]) * set.Em;
            if (form[i] != '0' && set.Get(form[i], quarter[i]) == null) return null;
        }
        int from = Math.Max(0, col[0] - 2); if (end >= w) return null;
        var rest = (float[])shade.Clone();   // the picture without the letters placed so far
        for (int i = 0; i < n; i++) if (form[i] != '0') Lay(rest, w, set.Get(form[i], quarter[i]), col[i], -1);
        var placed = new bool[n]; near = new double[n];
        for (int round = 0; round < 3; round++)
            for (int i = 0; i < n; i++)
            {
                near[i] = double.MaxValue;
                if (form[i] != '0') continue;
                if (placed[i]) Lay(rest, w, set.Get(s[i], quarter[i]), col[i], 1);
                double one = double.MaxValue, two = double.MaxValue; char pick = ' ';
                for (char d = '0'; d <= '9'; d++)
                {
                    float[] f = set.Get(d, quarter[i]); if (f == null) continue;
                    double sum = 0; int count = 0;
                    // In the first round the letter on the right is not known yet, so only its own columns count.
                    for (int y = 0; y < set.Rows; y++) for (int x = 1; x < (round == 0 ? 6 : 7); x++)
                    {
                        int X = col[i] - 1 + x; if (X < 0 || X >= w) continue;
                        double e = rest[y * w + X] - f[y * W + x]; sum += e * e; count++;
                    }
                    sum = Math.Sqrt(sum / count);
                    if (sum < one) { two = one; one = sum; pick = d; } else if (sum < two) two = sum;
                }
                if (pick == ' ') return null;
                s[i] = pick; placed[i] = true; Lay(rest, w, set.Get(pick, quarter[i]), col[i], -1);
                near[i] = one > 0.17 ? 0 : Math.Min((two - one) / 0.07, two / Math.Max(0.001, one * 1.6));
            }
        double all = 0; int many = 0;
        for (int y = 0; y < set.Rows; y++) for (int x = from; x <= end; x++) { double e = rest[y * w + x]; all += e * e; many++; }
        off = Math.Sqrt(all / many);
        if (off >= enough) return null;
        if (!gold) return new string(s);
        // The small "gp" stands close behind it, in the lower rows.
        bool unit = false;
        for (int y = 4; y < set.Rows; y++) for (int x = end + 1; x < Math.Min(w, end + 6); x++) unit |= shade[y * w + x] > 0.3f;
        return unit ? new string(s) : null;
    }

    static void Lay(float[] on, int w, float[] letter, int col, int sign)
    {
        for (int y = 0; y < GoldLetters.H; y++) for (int x = 0; x < GoldLetters.W; x++) { int X = col - 1 + x; if (X >= 0 && X < w) on[y * w + X] += sign * letter[y * GoldLetters.W + x]; }
    }

    // In a hunt it stands behind the mana bar, on a dark strip that lets the map shine through a little. A "+58 gp" can cover what is below
    // the digits, so those rows are not looked at.
    static double? HeadGold(Shot shot, Bitmap window, int border, Page page)
    {
        const int w = 68, top = 44;
        // The frame of the strip: a blue line, and five columns further the golden frame of the map. Both are always exactly the same.
        int right = -1;
        for (int x = shot.W - border - page.PanelInset - 30; x < shot.W - border - page.PanelInset; x++)
        {
            bool line = x > 100 && x + 5 < shot.W && shot.H > 100;
            for (int y = top; y < top + 6 && line; y++) line = Same(shot, x, y, 54, 86, 129) && Same(shot, x + 5, y, 169, 155, 121);
            if (line) { right = x; break; }
        }
        if (right < 0) return null;
        int x0 = right - w;
        var shade = new float[w * GoldLetters.H];
        for (int x = 0; x < w; x++)
        {
            int back = shot.P[((top - 2) * shot.W + x0 + x) * 4 + 2];
            if (back > 60) back = 60;        // the strip is never brighter
            for (int y = 0; y < GoldLetters.H; y++)
            {
                int i = ((top - 1 + y) * shot.W + x0 + x) * 4;
                if (shot.P[i] < 150) shade[y * w + x] = Math.Max(0, Math.Min(1, (shot.P[i + 2] - back) / (214f - back))); // the mana bar is blue
            }
        }
        return GoldIn(shade, w, HeadLetters, w - 14.7, window, new Point(x0, top - 1), delegate(double start)
        {
            // The mana bar ends five or six columns before the number. Behind it is nothing but the strip.
            Func<int, bool> bar = delegate(int x) { int blue = shot.P[((top + 2) * shot.W + x0 + x) * 4]; return x < 0 || blue < 34 || blue > 110; };
            int from = (int)Math.Round(start);
            return bar(from - 8) && bar(from - 9) && !bar(from - 3);
        });
    }

    static bool Same(Shot shot, int x, int y, int r, int g, int b)
    {
        int i = (y * shot.W + x) * 4;
        return Math.Abs(shot.P[i + 2] - r) < 5 && Math.Abs(shot.P[i + 1] - g) < 5 && Math.Abs(shot.P[i] - b) < 5;
    }

    // In town it is the line "Bank balance", two lines above the hunting time. row: where that label starts; border: measured on it.
    static double? BankGold(Shot shot, Bitmap window, int border, Page page, int row)
    {
        const int w = 63; int x0 = border + page.CardEnd - 64;
        if (x0 < 0 || x0 + w > shot.W) return null;
        for (int top = row - 45; top <= row - 34; top++)
        {
            if (top < 2 || top + GoldLetters.H > shot.H) continue;
            // The rows above the digits are empty, and the first row of digits is not.
            var shade = new float[w * GoldLetters.H]; bool above = false, ink = false;
            for (int y = 0; y < GoldLetters.H; y++) for (int x = 0; x < w; x++)
            {
                double v = 0;
                for (int c = 0; c < 3; c++) { int back = shot.P[(top * shot.W + x0) * 4 + c]; v += Math.Max(0, Math.Min(1, (shot.P[((top - 1 + y) * shot.W + x0 + x) * 4 + c] - back) / (GoldColour[c] - back))) / 3; }
                shade[y * w + x] = (float)v; if (v > 0.3) { above |= y == 0; ink |= y == 1; }
            }
            if (above || !ink) continue;
            double? found = GoldIn(shade, w, BankLetters, 46.7, window, new Point(x0, top - 1)); if (found != null) return found;
        }
        return null;
    }

    static readonly GoldLetters HeadLetters = new GoldLetters(9.24, 7, HeadDrawings), BankLetters = new GoldLetters(9.8, 8, BankDrawings);

    const string HeadDrawings =
        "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" +
        "tQAK4z6gAM133AAsm7nCA9TdTTBcKqLFAAAAAA";

    const string BankDrawings =
        "LAMJAAAAAAEAAAAAIgAAMAIgAAMAEAAAMAAAAAAAAAAAAAME+QAALgAJAAAAAAAAAAAAMAAAAAQAAAAAAAAAAAAAAAAAAAAAAAVvsAAAMAAJAAAAAAIJ/5AABNJOUAGbAdgwTKANgwOcENgwRtJOUw" +
        "AM/2BQMAEJAAAAAAME/8IAMdYdkgNNMJwwFuMJwQJ+UJwgMuYdkgQG/7AQMQAJAAAAAAIALCAAAC7SAAEMrSAwQATSAwMATSAwQATSAwAATSBQMQEJAAAAAAAADGAAAAz2AgAGzWAAAAHWAwEAHWAw" +
        "AAHWAwIAHWAwMQIJAAAAAgAACZAgAAn5AgAEzJAgAADJAgAADJAgAADJAgAADJAkMQMJAAAAATAABMITAAT8ITABysITAABsIDAABsITAABsITAABsIWMgAJAAAAAAAM/2AARMJuMAQACcIAAALmAA" +
        "AB3CAAAJ5QAAVv//kgMgEJAAAAAAAG/7AAAcUuYwAABOUAAADLAAAAnlAAAE+QAAId//xAMgIJAAAAAAAE/8IAAMYdkQAAAuYAAACcIAAAb2AAAC6wAAMM//4yMgMJAAAAAAAE/8IAAMcdkQAAAuYF" +
        "AACcIAAAb2AAAC6wAQAM//42MwAJAAAAAAAM/2AAArGcEAAACcIwAA3SAwAABtIwAqBuUwA+/5BQMwEJAAAAAAAG/7AAALVOUQAABOUgAAn2AwAAAuYwAKMukwAb/8IQMwMJAAAAAAAE/8IAAJcucQ" +
        "AAAuYAAAb5AAAAAdkAAJUdsAAJ/+MCNAAJAAAAAAAABsIAAAT8EAAE7MIwAtWcEwDP//kwAACcEwAACcJQNAEJAAAAAAAAAtUgAAHeUwAB3OUgAMlOUgBv//wgAABOUQAABOUANAIJAAAAAAAAAdYA" +
        "AADPYQAAzOZAAJsuY4BP//5AAAAuYgMAAuYENAMJAAAAAAAAAdYAAADPYgAAzOYgAJsuYEBP//4wAAAuYAAAAuYBNQAJAAAAAAEu/8IAQuYAAAMu/5AAArJuUAEABOUAIrJuMAMM/2AANQEJAAAAAA" +
        "AM/+UAAMsAAAAM/8IAALUukAAAAdkAALUuYAAG/7AANQIJAAAAAAAJ//YAAJwgAgAJ/+MgAJYdsEAAAMsAAJYdkAME/8IBNgAJAAAAAAAAbjAAUG+jAAUusAAABv/7AANuNPYAZNNPYAIJ/7AgNwAJ" +
        "AAAAAAJv//sAIABuUAQAHZAAUAbjAAQB2wAAAE5QAAAMwgAANwEJAAAAAAAu//4wAAAukgAACcIAAALmAAAAnjAAEB2QAAIG5QAwOAAJAAAAAAAM/5AAVNNuMAU+vLAwIs/5AwSMJOUwZuNOUwEd/5" +
        "BQOAEJAAAAAAAG/8IAAdcucwAM6eMgEG/8IAAtUdkAAeYdkAMZ/8IAOQAJAAAAAAEM/5AANuNOUANuMuYAAM//YAEADOMAIAz2AAIE9gAgOQEJAAAAAAAG/8JAAuYdkAAuYMsAAG//sAEABvYAIAb7" +
        "AAIB2wAAOQIJAAAAAAAE/+MAAdkMsAAdkJwgAE//wgAABPkAAAT8IAMAzCAATQEJAAAAAAAEoAmQAG4x2wAJtiuyAdqmvTAtbMbFBNOcLJJsJIDL";

    // ---- Stored drawings ----
    // Each drawing is packed as: letter, kind or step to the next letter, width, then two shades (0 to 15) per byte.
    internal static List<Mark> Unpack(string packed, int rows, int colours)
    {
        var all = new List<Mark>();
        byte[] b = Convert.FromBase64String(packed);
        for (int i = 0; i < b.Length; )
        {
            var m = new Mark { Letter = (char)b[i], Kind = (char)b[i + 1], W = b[i + 2] };
            i += 3;
            m.Shade = new float[m.W * rows * colours];
            for (int k = 0; k < m.Shade.Length; k++) m.Shade[k] = (k % 2 == 0 ? b[i + k / 2] >> 4 : b[i + k / 2] & 15) / 15f;
            i += (m.Shade.Length + 1) / 2;
            all.Add(m);
        }
        return all;
    }

    static Letters Size(double em, int height, string packed, bool unit = false, bool spaced = false)
    {
        var s = new Letters { Em = em, H = height, Unit = unit, Spaced = spaced };
        foreach (var m in Unpack(packed, height, 1))
        {
            // The samples do not show every letter at every quarter pixel. Moving a drawing a quarter pixel left or right fills most
            // of those gaps closely enough, and the letter still has to beat all others clearly.
            for (int side = -1; side <= 1; side++) s.All.Add(new Drawing { Letter = m.Letter, Next = m.Kind, W = m.W, Shade = Moved(m.Shade, m.W, side) });
        }
        return s;
    }

    internal static float[] Moved(float[] shade, int w, int side)
    {
        if (side == 0) return shade;
        var moved = new float[shade.Length];
        for (int k = 0; k < shade.Length; k++)
        {
            int from = k % w - side;
            moved[k] = shade[k] * 0.75f + (from >= 0 && from < w ? shade[k - side] * 0.25f : 0);
        }
        return moved;
    }

    internal static readonly Letters Rates = Size(14, 14, RateDrawings, true);
    internal static readonly Letters Totals = Size(16.8, 16, TotalDrawings);
    internal static readonly Letters Supplies = Size(7, 6, SupplyDrawings);
    internal static readonly Letters TownLetters = Size(9.8, 9, TownDrawings);
    internal static readonly Letters Texts = Size(9.8, 12, TextDrawings); // H: "Hunting time", P: "Prepare your", R: "Hunt report"
    internal static readonly Letters BarLetters = Size(7.7, 8, BarDrawings, false, true);
    internal static readonly Letters BarPhrases = Size(7.7, 8, PhraseDrawings); // L: "Level", M: "min to level"
    internal static readonly List<Mark> Marks = Unpack(TimeDrawings, TimeRows, 3);

    const string RateDrawings =
        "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" +
        "9gAAb/kQAAb/9wAAAa/CAAAC7jAAAI/CBf//+AA8/+gQAAAAAAAAAAAAMwkJAAAAAAAG7/xAAH///CAAAD7jAAAE7BAAHf0wAAHf/CcAAD72AAAAn5AAAC32AL///TAI7/swAAAAAAAAAAAANAgJAA" +
        "AAAAAAAE9wAAAu9gAAHf9wAAvN9wAJ1M9xB9QM9hT////3n////3AAAM9wAAAM9gAAAM9wAAAAAAAAAAAANAgJAAAAAAAAAB2wAAAL+wAACf+wAAfq+wAE52+wAugG+wLf///7X////7AAAG+wEAAG" +
        "+wEAAG+wAAAAAAAAAAAANAgJAAAAAAAAAAvCAAAJ/CAAB//CAATq/CAC6U/CAdkU/CC////8Lv///8AAAE/CAAAE/CAAAE/CAAAAAAAAAAAANAkJAAAAAAAAAAflAAAE/lAAA+/lAAHb3lAAvD3lAJ" +
        "wx3ld////+DP///+AAAB3lAAAB3lAAAB3lAAAAAAAAAAAANAkJAAAAAAAAABzSAAAL/SAACf/SAAf8/SAE6m/SA9sW/SfP///9nv///9AAAG/SAAAG/SAAAG/SAAAAAAAAAAAANQgJAAAAAACf//9w" +
        "Cf//9gCfkAAACfkAAACf/+kQCf//+ABsMJ/CAAAE/DBKMK+wCv//9gBN/+cAAAAAAAAAAAAANQgJAAAAAADP//9gDP//9gDPcAAADPcAAADP/+kQDP//9wCsMs+wAAAH/ACbMs+gHf//5QCO/+YAAA" +
        "AAAAAAAAAANQgJAAAAAABP//+wBP//+wBPwgAAFPwgAAFP//swFP///BMsYE7kIAAB3lAbUF/jBf//+gAb/+kQAAAAAAAAAAAANQgJAAAAAAAu///SAu///SAu4wAAAu4wAAAu//1QAu///TAckU72" +
        "AAAAz3AbcV71A+///CAa//swAAAAAAAAAAAANQkJAAAAAAAM///lAM///lAM9wAAAM9gAAAM//5wAM///2cJshv6AAAAb7AHkhz5AM///kAG7/1QAAAAAAAAAAAANggJAAAAAAAABtgAAAn+YAAG/U" +
        "AAAd5QAAFv//xAG////SLPoT32G/YAr2B/sR32Ee///CEE3/swAAAAAAAAAAAANggJAAAAAAcACOoQMAr+gQAH/lAAA+9gAACP//1QDP///TDPw173DPcAv3Cfwz73A+///SAG3/1AAAAAAAAAAAAA" +
        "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";

    const string TotalDrawings =
        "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" +
        "39MAABv/cAAAn/oAAAbv///8Cf////wAAAAAAAAAAAAAAAAAAAAyCgoAAAAAAACO/8UACv///lAE1gPvkAAAAM+QAAAD72AAABv8IAAAf+UAAAX/kAAAHfwgAAG/5QAACP////cM////9wAAAAAAAA" +
        "AAAAAAAAAAADIKCgAAAAAAABn/+zABv///0wBsQE72AAAAHfcAAABf5AAAAd+gAAAJ/TAAAH/3AAAD76AAAB39MAAAr////gHf///+AAAAAAAAAAAAAAAAAAAAMgoKAAAAAAAAO//8UALP///lAI1w" +
        "fvgQAAA9+CAAAH/lIAAD38EQABv+UAAAn/kAAAXvwQAAPf5AAAG/////A9////8AAAAAAAAAAAAAAAAAAAAyCgoAAAAAAAAa//tAAc///9QgbVBe91AAAB33cAAAX+RwAALfoHAACv1AYAB/9wBAA+" +
        "+gABAt/TAAAL////4B3////gAAAAAAAAAAAAAAAAAAADIKCgAAAAAA0hn//WCxv///9kBtgV77AAAAHfsAAABe9gAAAc/SAAAJ/2AAAH/7AAAD39IAABz/UAAAn////wDP////AAAAAAAAAAAAAAAA" +
        "AAAAMgoKAAAAAAAAGf/9YBG////2YG2BXvugAAAd+8AAAF72wAABz9LAAAn/YMAAf/sAkAPf0gBQHP9QAACf////AM////8AAAAAAAAAAAAAAAAAAAAyCgoAAAAAAAAq7/1wAb////hAfZFu+0AAAB" +
        "37AAAAbvgAAAPP0wAACf+AAACP+wAABN/TAAA8/3AA0K/////Q3////wAAAAAAAAAAAAAAAAAAADIKCgAAAAAAACrv/XABv///+AB9kW77AAAAHfsAAABu+CAAAs/TYAAJ/3CAAI/7AIAE39MAUCz+" +
        "cAAAr////wDP////AAAAAAAAAAAAAAAAAAAAMwoKAAAAAAACvv/oAATv//9wAKoW77AAAADPsAAABu9wAAPf+QAAA9//kAAABN/jAAAAf+QCuRPP4wj///+QBM//6BAAAAAAAAAAAAAAAAAAAAAzCg" +
        "oAAAAAAACe/9YAAe///lAAiBPvkAAAAL+QAAAD7lAAAd/3AAAB3/9wAAACz9IAAABP4wCmAb/SBf///3ABr//WAAAAAAAAAAAAAAAAAAAAADMKCgAAAAAAAr//swAF///8IAC0B/5QAAAB7lAAAAf8" +
        "IAAE/9MAAAT//TAAAATvkAAAAK+gAqMD75AK///+MAPf/rMAAAAAAAAAAAAAAAAAAAAAMwoKAAAAAAAVz//FAAj///0wA8ca/3AAAATvcAAAGv0wAAf/5QAAB//+UAAAF++wAAAAv8AFxgbvsBv///" +
        "5gB9//xQAAAAAAAAAAAAAAAAAAAAAzCgoAAAAAAABN/+ogAI///6EAKzCv4wAAAE/jAAAAr6EAAG/8IAAAb//CAAAAf/cAAAAM+QBKMF/4AM///9IAbf/qIAAAAAAAAAAAAAAAAAAAADMKCgAAAAAA" +
        "AG3//DAAr///wQA8Ur/jAAAAb+MAAAK/wQAAf/0wAAB//9OwAAGf+bAAAB37AGxBj/kB3///4wGO//wwAAAAAAAAAAAAAAAAAAAAMwoKAAAAAAAAXP/8UACP///TADxxr/cAAABe9wAAAa/TAAB//l" +
        "AgAH//5lAAAX77YAAAC/xAXGB+/AG////mAH3//GAAAAAAAAAAAAAAAAAAAAAzCgoAAAAAAAA8/+ogAH///7EAG0Cf4wAAAD7jAAAAn7EAAF/8MCAAX//CYAAAbvhgAAAL+RA6ME74AL///9MAXf/q" +
        "IAAAAAAAAAAAAAAAAAAAADMKCgAAAAAAAFz//FAAj///00A8ca/3cAAATveAAAGv04AAf/5QcAB//+UwAAF++wAAAAv8AFxgbvsBv///5gB9//xgAAAAAAAAAAAAAAAAAAAAMwoKAAAAAAAAbf/8MA" +
        "Cv///BIDxSv+NgAABv43AAAr/BcAB//TBwAH//03AAAZ/5UAAAHfsQbEGP+QHf///jAY7//DAAAAAAAAAAAAAAAAAAAAAzCgoAAAAAALBt//wwcK///8EQPFK/4wAAAG/jAAACv8EAAH/9MAAAf//T" +
        "AAABn/kAAAAd+wBsQY/5Ad///+MBjv/8MAAAAAAAAAAAAAAAAAAAADMKCgAAAAAA0kz//ECxf///0kAsYa/2AAAAPvYAAAGv0gAAb/5QAABv/+UAAAF++wAAAAv8AExgbvsBv///5QBt//xQAAAAAA" +
        "AAAAAAAAAAAAAANAoKAAAAAAAAAAAdkAAAAc+QAAAK/5AAAK//kAAH/c+QAF/Tr5AD7DCvkC3////8X/////wAAACvkAAAAK+QAAAAr5AAAAAAAAAAAAAAAAAAAAA0CgoAAAAAAAAAAG5gAAAE72AA" +
        "AD3/YAAD3/9gABz872ABr7PfYAj6Et9gb/////qv////+gAAAt9gAAAC32AAAALfYAAAAAAAAAAAAAAAAAAAADQKCgAAAAAAAAAAG7AAAACvsAAAB/+wAAB//7AABf6vsAA+5G+wAd1Ab7AL/////i" +
        "7////+AAAAb7AQAABvsBAAAG+wAAAAAAAAAAAAAAAAAAAANAoKAAAAAAAAAAAJ4wAAAH/jAAAF7+MAAF7/4wAD387jABz6TuMRv5E+4xn/////HP////8AAAA+40AAAD7jQAAAPuMAAAAAAAAAAAAA" +
        "AAAAAAA0CgoAAAAAAAAAAAfmAAAAXvYAAAPf9gAAPf/2AAHPzvYAG/tN9hCfsS32J/////87/////yAAAC32AAAALfYAAAAt9gAAAAAAAAAAAAAAAAAAADQKCgAAAAAAAAAAB+YAAABe9gAAA9/2AA" +
        "A9//YAAc/O9hAb+032IJ+xLfbI/////8z/////IAAALfYAAAAt9gAAAC32AAAAAAAAAAAAAAAAAAAANAoKAAAAAAAAAAAH5wAAAF73MAAE3/cwAE3/9wACz873ABv7TfcAn7E99wf/////C/////8A" +
        "AAA998AAAD33wAAAPfcAAAAAAAAAAAAAAAAAAAA0CgoAAAAAAAAAAAnjAAAAf+MAAAXv4wAAXv/jAAPfzuMAHPpO4wG/kT7juf////+8/////wAAAD7jAAAAPuMAAAA+4wAAAAAAAAAAAAAAAAAAAD" +
        "QKCgAAAAAAAAAAB+YQAABe9mAAA9/2oAA9//bAAc/O9sAb+032wJ+xLfbH/////5v/////UAAALfYAAAAt9gAAAC32AAAAAAAAAAAAAAAAAAAANQoKAAAAAAAC7///sALv//+wAu5QAAAC7lAAAALv" +
        "/+ogAu///6EBySCv5AAAAC7lAAAAPuUAqBG/0gLv//+AAZ7/5wAAAAAAAAAAAAAAAAAAAAA1CgoAAAAAAATv///ABO///8AE72AAAATvYAAABO///DAE7///wgPLMr/lAAAAXvYAAABv9gG6I8/kBe" +
        "///7ADvv/pEAAAAAAAAAAAAAAAAAAAADUKCgAAAAAAB////3AH////cAf9IAAAB/0gAAAH///oAAf///+ABdgT38EAAACP0gAAAJ/SA8YF77AI///+UATP/9UAAAAAAAAAAAAAAAAAAAAANQoKAAAA" +
        "AAAC3///0gLf///SAt9wAAAC33AAAALf//xAAt///9IBvDGf9gAAAC73AAAAPvcAmiGv5QLv//+xAY7/6iAAAAAAAAAAAAAAAAAAAAA1CgoAAAAAAACf///lAJ///+UAn7AAAACfsAAAAJ///WAAn/" +
        "//5QBtUE76AAAACvsAAAAL+wBLQF74AK///9MATf/7MAAAAAAAAAAAAAAAAAAAADUKCgAAAAAAAL////cAv///9wC/wAAAAL/AAAAAv//+gAC////3AI5xbvsAAAAL/AAAAAz8AGxhjvpAv///5UB9" +
        "//xQAAAAAAAAAAAAAAAAAAAANQoKAAAAAAAAb///9gBv///2AG/CAAAAb8IAAABv//5wEG////ZATWAt+1AAAAf8UAAACPwgHEA++gB////lACv//EAAAAAAAAAAAAAAAAAAAAA1CgoAAAAAAABv//" +
        "/2AG////Ygb8IAACBvwgAAAG///nAAb///9gBNYC37AAAAB/wAAAAI/AAcQD76sH///+WwK//8QAAAAAAAAAAAAAAAAAAAADUKCgAAAAAAAJ////kAn///+UCf1AAAQJ/UAAAAn//+kQCf///5AH6S" +
        "Xf0AAAAK/QAAAAr9AF1xfvzQr///99Bs//1wAAAAAAAAAAAAAAAAAAAANQoKAAAAAAAAf///9wB////3AH/SAAAAf9IAAAB///6RIH////lwbpFN/aAAAAn9oAAACv1gTXFu/BCf///2AFz//WAAAA" +
        "AAAAAAAAAAAAAAAAA1CgoAAAAAAAC////2AL////YAv8AAAAC/wAAAAL///oAAv///9gCOcW77sAAAC/ywAAAM/ABcYY76AL///+QAbf/8UAAAAAAAAAAAAAAAAAAAADUKCgAAAAAAAJ///+UAn///" +
        "5SCfsAAAUJ+wAABgn//9YGCf///lYG1QPvlgAAAK+0AAAAv6EDtAXvgAr///0wBN//swAAAAAAAAAAAAAAAAAAAANgoKAAAAAAAAABvmAAAC38MAAB35EAAAn6EAAALv7/ogBv///8EJ/lB/9gn7EA" +
        "34CPsQDfgE/mBf5QC///+hABnv6iAAAAAAAAAAAAAAAAAAAAA2CgoAAAAAAAAAPOgAAAXv1QAAPfsgAAC/wgAABe/v/DAI////0gv/gZ/3C/0gLfsK/SAt+gb/kY/3As///8IAO//8MAAAAAAAAAAA" +
        "AAAAAAAAADYKCgAAAAAAAABd1AAAB/+iAABv5wAAAt+AAAAI///oAAz///+QHf0yz+Mt+ABO5R34AE7lCv1Br9ID7///gABM/+gAAAAAAAAAAAAAAAAAAAAANgoKAAAAAAAAAAnoAAABz9QAAAv7IA" +
        "AAb8IAAAHf7/swBP///9MG/3Ff+Ab9IAv6Bf0gC/oC74BO9yCf///CIAjv+zAAAAAAAAAAAAAAAAAAAAA2CgoAAAAAAAAACOwwAAGv+hAACf5wAABe9wAAAL///oAD3///+BTvw039Je+ACP5E74AI" +
        "/jHP1D39AH////cAB+/+gAAAAAAAAAAAAAAAAAAAADYKCgAAAAAAAAAI7TAAAa/5EAAJ/mAAAE73AAAAv//+gALf///3A+/DPf2z72AH/rPvYAf+Ac/TPf0Ab///9wAG7/6AAAAAAAAAAAAAAAAAAA" +
        "AANgoKAAAAAAAAAAPcMAAAf/kQAAT+YAAAHfYAAAB//v5wEM////gx38Mc/VHfcAPuUN9wA+4wn9MK/AAu///3AALP/nAAAAAAAAAAAAAAAAAAAAA2CgoAAAAAAAAABt1AAACP+yAAB/+AAAAt+QAA" +
        "AJ///5ERz///+lLf1Cz+Yt+QBf9i35AF/zC/5Sv+AE7///kABd/+kQAAAAAAAAAAAAAAAAAAADYKCgAAAAAAAAAH3VAAAJ/7MEAI/5AAQE35AAAAr//+oQHP///6BN/VPP4E36AH/wPfoAf/AL/mK/" +
        "7Qbv//+dAG3/6RAAAAAAAAAAAAAAAAAAAANgoKAAAAAAAAAAPcMAAAf/kQIAT+YABQHfYAAGB//v5wYM////hR38Mc/RHfcAPuAN9wA+4An9MK/AAu///3AALP/nAAAAAAAAAAAAAAAAAAAAA3CgoA" +
        "AAAAAAr////9Cv////oAAABf5AAAAc+QAAAG/kAAAB35AAAAb+QAAAHfoAAABf5QAAAL+xAAAD73AAAAn9MAAAAAAAAAAAAAAAAAAAAAADcKCgAAAAAALf////ot////9gAAAL/BAAAE72AAAAv8EA" +
        "AAX/YAAADPwQAQBe9gABAL/SAAAD74AAAAj+MAAAHfsAAAAAAAAAAAAAAAAAAAAAAANwoKAAAAAAAG/////gb////7AAAAPuUAAACvoQAAA+5QAAAL+hAAAE/2ADAAv7EAMAPvYAAACfwgAAAd+AAA" +
        "AF/kAAAAAAAAAAAAAAAAAAAAAAA3CgoAAAAAAAXv////Be////4AAAAt+wAAAI/mAAAD37AAAAn+YCAAPfsAQACf5gBAAt/BAAAH/4AAAAv9MAAAXvoAAAAAAAAAAAAAAAAAAAAAADcKCgAAAAAAs+" +
        "////9z7////hAAAB37AAAAf+QAAALfsAAACP5AAAAt+wAAAH/lAAAB38EAAAX/YAAAC/0gAAA++gAAAAAAAAAAAAAAAAAAAAAANwoKAAAAAAAD7////wPv///+AAAAHfsAAAB/5AAAAt+wAAAI/kAA" +
        "AC37AAAAf+UAAAHfwQAABf9gAHAL/SAAcD76AAAAAAAAAAAAAAAAAAAAAAA3CgoAAAAAAAPv////A+////8AAAAM/AAAAG/lAAABz8EAAAb+UAAAHPwQIABv9gAwAM/SADAE74AAAAr+MAAALfsAAA" +
        "AAAAAAAAAAAAAAAAAAADcKCgAAAAAAAt////8S3////2AAAAv8oAAAXvbAAAHPwcAABf9gwAAc/RDAAF/2AJAAv9IAUATvkAAACf5AAAAt/AAAAAAAAAAAAAAAAAAAAAAANwoKAAAAAAAD7////wPv" +
        "////AAAAHPsAAABv5QAAAc+xAAAH/lAAAB38EMEAb/UAwQHP0QAABe+AAAAK/jAAAC77AAAAAAAAAAAAAAAAAAAAAAA3CgoAAAAAAALf////At////8wAAAL/GAAAF72cAABz8FwAAX/YGAAHP0QIA" +
        "Bf9gAAAL/SAAAE75AAAAn+QAAALfwAAAAAAAAAAAAAAAAAAAAAADcKCgAAAAAAAu////8C7////iAAAAz5UAAAX9NgAADfkGAABv0wYAAd+QBgAG/jAEAAz6AAEAP+UAAACvwQAAAe+AAAAAAAAAAA" +
        "AAAAAAAAAAAANwoKAAAAAAAB3////wHf///+IAAACvogAAA+5QAAAL+hAAAD/lAAAAv7EAAAPuUAAACvwQAAAe9wALAH/TAAsA36AAAAAAAAAAAAAAAAAAAAAAA4CgoAAAAAAAAr/+kQAd///5AE/l" +
        "CvwgT+QH/CAL/X73AALv/5AAHfuv9wCfsQf+MM+QAd9gr9QI/mBP///7EATf/qIAAAAAAAAAAAAAAAAAAAADgKCgAAAAAAEI7/6AAG////YAv+M++wCv0R36AF78v+QACP//cAB/+9/lAt+QHP0T72" +
        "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";

    const string SupplyDrawings =
        "KwQEAAABkkvsNMUxYQAAKwQEAAAQdVndU6hQUwAAKwQEAAAQhnntc7lwZAAAKwUFAAADBXCn3poosqBFAAAAKwUFAAADApGkzroVxKAmEAAAMAQEHdtrHWkMaxwt2gAAMAQEXdfHXLYsx1td1gAAMA" +
        "QEG91sHGsKbCwr3AAAMAUFC9w1wsZbCnXCxgzbIAAAMAUFB92QyHwMdMDIfAfdcAAAMQQEBcIswgLCAsICwgAAMQQEBsNM0wTDBMMEwwAAMQUFAIsAbcAAfAAHwAB8AAAAMgQEfecBmQPUC4B/7AAA" +
        "MgQEjugBqgTVHJCP7AAAMgQELesBTADICMI+/gAAMgQEfecBmQPUDICP7AAAMgUFfedQGZUD1FDIBY/scAAAMgUFPeswFcQBuDB8E07+cAAAMgUFTdxQFsYByUCMFE7ukAAAMwQEbeUApwnkAHp+5g" +
        "AAMwQEfeYAuArmAJqO5wAAMwQEndQBxgzUALiu1QAAMwUEXeUAtwnlAIl+5gAANAUEAKcI51q3rOsApwAANAUFADsgLcIbjCTM5gAsIAAANQQEf+dsgki6AHtu5gAANQUFHewh2WAJjUAB1SzrIAAA" +
        "NQUFHewhyWAJjUAB1RzrIAAANgQECcJdQK7ap1te6AAANgQECsJ9UK7aqXxu6QAANgUFBNcBuRA+3jPBtRvtIAAANgUFBNgByiBO3UTDxxvtMAAAPAUFAAAAAoILxQBtkQADEAAAaAQEWwBd2Vs8Wy" +
        "xbLAAAaAQEPBA92zw8PBs8GwAAaAQETDBN20xMTDxMPAAAaAUEPCBN2iw8LCt8KwAAaAUEqACt1ql8qHyofAAAaAUFC1AAvdM7aKW1eitXoAAAaAUFDHAAzdRMeafHijx4oAAAaAUFWwAF3YFbPDWx" +
        "w3scMAAAaAUFPBAE3bE8PFPBtXwbUAAAaAUFXDAG3bFMTHTDx5w8cAAAbQYGAAAAS9rYa2xcW1xMW1xMAAAAbQYGEAAAa9vZjF1cbE1MPE1MAAAAbQYGIAAAacy8e2x6a1t6G1t6AAAAbQYGMAAAic" +
        "zMjHybfGyKLHyKAAAAbQcHMAAABp3Mw3xsena2x6crbHpwAAAAbQcHIAAAAJ3Mw0xsenW2x6crbHpwAAAAbQcHkAAADGvb2cjH1sx8fVx3x9XAAAAAfgQEAAAAAIqSZlAAAAAAfgQEAAAAAEqURWEA" +
        "AAAAfgUFAABwAABKlAVWEAAAgAAAfgUFAABAAAA6lQRXEAAAQAAAfgUFAAAQAAEJmAFWQAAAEAAAfgUFAAAAAAAJmBFWRAAAAAAANwQEjuwApgTCCXAsIAAANwQETe4AagG1BbEKYAAANwUFLe5gBL" +
        "EApwA7IAiQAAAANwUFCu6wAbQAaxAbUATBAAAAOAQETdZrmE3Vplpt1wAAOAQEHMosexvoWyw92gAAOAUFGswRx8Ia6hOytBzcIAAAOAUFBt1AmbUG7TG0iAjdUAAAOQQEbda2Wm3bA7YagAAAOQQE" +
        "LMprLD3NAYoHwgAAOQUFG8sUwrQczkAWsQTDAAAAOQUFCN1BxHgJ3YAExAHHAAAA";

    const string TownDrawings =
        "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";

    const string TextDrawings =
        "SC8vAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACFB5AAAAAAIBsgAAAAAAEQSgAAAAAAAAlQeiACIkE8QlEjIAMyAI" +
        "kjQiQTIAMgAJqLqyO5ysXYXV2ca6xgGrWMnK6tTJxwCXSKsjunKzsSxcF4socAdwW6c7C63NwAlQerM7pys7EsXBd47CAHcFunOwurAAAJUHqd3KcrK9bFwXe91gBeprpzsLa9xAAAAAAAAAAAAAAA" +
        "AAQWsAAAAAAAAAAAAAAAAAAAAAAAAAAAAGyyAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAUD4+AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAALf/3AAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAC2gv2AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAtoG977foL/+N//+MH/+Mt3vY+/6AAC9IH42//YtwALaC/a/d2vSDMfjLcAALaLeOl5wbmAAPmDKPqC+XcAC3/9wvjAt" +
        "///Z4wvSf//C3AB///9wAAyj5n9gbo3AAtoAAL4wLcAAB+ML1eotwtwAf2AAAAAH2NJ/YG6NwALaAAC+MAv2LWfjLcb3PsLcAD7AfAAAAt2gPqC+PMAC2gAAvjAAz/oH//0gz/3l3AAG/+MAAAC+MA" +
        "b/9gb/AAAAAAAAAAAAB+MAAAAAAAAAAAAAAAAAvAAAAAAAAAAAAAAAAAAAAAfjAAAAAAAAAAAAAAAAPtIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAUkxMAJ+wAI/UAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAn7AAj9QAAAAAAAAAAABtwAAAAAAAAAAAAAAAAAAAAAAAAAAAAACfsACP1AAAAAAAAAAAAJ/QAAAAAAAAAAAAAAAAAAAAAAAAAAAAAJ+wAI/Uj9QI/U" +
        "j87/wo///UAABe7P+Rnv/ECP/v/EAF3/6ADPwAn////9SP1Aj9SP///6j//9QAAF7//kn///1I////wl7///gM/wCf////1I/UCP1I/nK/1J/AAAAAXvsgTvgU35j+Up/mr9Ur/Sz9AJ+wAI/Uj9QI" +
        "/Uj9QI/Un9AAAABe5QB/////uP1ALfjPkAbtTPkAn7AAj9SP1Aj9SP1Aj9SfwAAAAF7lAI////+4/UAt+M+QBu1M+QCfsACP1I/nO/1I/UCP1J/UAAAAXuUAXuggAAj+Up/mr9Q8/Bz5AJ+wAI/UXv" +
        "///Uj9QI/Ufv/4AABe5QAb///mCP///8Fu///4DPkAn7AAj9QI7/39SP1Aj9Qa/+cAAF7lAAKu//oI///7IAbf/oAM+QAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAj9QAAAAAAAAAAA";

    const string BarDrawings =
        "JQYFAAAG2zupubndxWCs2GzIO3rQAAAlBgUAAAfaO6i6qdzDALvQfMk8a9AAACUGBQAABts6ubm53cUArNBsyJt60AAAJQYGAAAAG8R5S4nEPNuAAFzLAburCKbdAAAAJQYGAAAAXbOnqbmwjdxQMK" +
        "zZVsyMO3rbAAAAJQYGAAAAa8R5q4nEjNuAcFzLs7ureKbdAAAAJQYGAAAAS8R5u4nEvNuAoFzLUburCKbdAAAAJQYGAAAA3MR5u4nEbNuAAFzLAburCKbdAAAAJQYGAAAAW8R5q4nEjNuAAFzLAbur" +
        "yKbdAAAAJQYGAAAAO8R5S4nEXNuAsFzLwbureKbdAAAAMAUEAAAb6qw9yAzIDMstXuwAADAFBAAACOydS8wIzAm9OizuAAAwBQQAAAbdnVjNJs03rVgq7gAAMAUEAACH7Y16fTd9N21ZC+4AADAFBA" +
        "AAB+1Neo03vTe9WUvuAAAwBQQAAAftjXqdN303bVmb7gAAMAUFAAAATOgMpdTXPZ1z2dldR+6wAAAwBQUAAAp+1Y1px9N9fTfW1YwL7nAAADAFBQAAABvqCbLQyAwMgMC7LQXuwAAAMAUFAAAFK+rK" +
        "xN3ZDN2QzMs9du7AAAAwBQUAAAM86Iuk2NYtPXPR2U3H7qAAADAFBQAAAEzpPKbV1z1tc9fZXSfusAAAMAUFAAAATOkMptPXPT1z0tldB+6wAAAwBQUAAAA86Auk09YtPXPR2U1n7qQAADAFBQAACC" +
        "vqOsTXyQzMkMy7PXbuwAAAMQUEAAAAljz3N9cD1wPXA9cAADEFBAAAAGkK+ge6ALsAuwC7AAAxBQQAAABKCOwGnACMAJwAnAAAMQUEAAAAeVr7d7twu2C7ALsAADEFBQAAAAKlBd5QWNUAXVAF1QBd" +
        "UAAAMQUFAAAABKAo7ABpwFCMCAnAMJwAAAAxBQUAAAAFoAjsAHrAAJwACcAAnAAAADEFBQAABAKldd5WV9VwXVoV1WBdUAAAMQUFAAAAAaQF3kBX1ABNQAXVYF1UAAAxBQUAAAEBpAXeQ0fUsE1cBd" +
        "VwXVAAADEFBQAABAKlld5XWNUAXVAF1cBdUAAAMQUFAAAAAJcEz3BI1wA9cATXAE1wAAAyBQQAACrsOBwATQC7CNRO/wAAMgUEAABc6VdNAI0E2Auwj/8AADIFBAAAKuxoLQBNILxY1G7/AAAyBQQA" +
        "ABntaUswPQCtBuet/wAAMgUFAAABntUZS7AD2QCtMG5wff/SAAAyBQUAAAqexWgroALYAJ0gbmA9/9AAADIFBQAAAJ7FeCuoAtiAnSduYE3/0AAAMgUFAAAAXeoGdtAAjQBNgAvACP/wAAAyBQUAAA" +
        "Bt6Qd40ACsAG5wLaAK//AAADIFBQAAAm3pd3jVAKxwbnktoGr/8AAAMgUFAAAAbelXeNMArABucC2gmv/wAAAyBQUAAARt6Zd41wCsAG5wLaDK//AAADIFBQAAAG3oBlfQAKwAbmAtoGr/9AAAMgUF" +
        "AAAIXeo2htcAncBNjAvAeP/wAAAzBQQAAG3pJI0EzAS9AV2e7AAAMwUEAAA86wVdAq0CnhINXu4AADMFBAAAGuwDHACNAI0CCz3uAAAzBQQAACvrIy0BnSGeUQxt7gAAMwUFAAAAfucCOcAF2gBcwB" +
        "B9Cu6gAAAzBQUAAAKuxFMtlwjXYI2RILs97nAAADMFBQAAAa7DAxyACNYAjYAguz3ucAAAMwUFAAABrsNDHIII1gCNgCC7re5wAAAzBQUAAAquw1McgAjWAI2AILs97nAAADMFBQAABK7DAxyBCNZw" +
        "jYYQu13ucAAAMwUFAAAHjucjSsYG27BcyhB9au6wAAAzBQUAAAZ91mIpxgXagFzLQH167qAAADQFBAAAEDsBzQrdm42s3gB9AAA0BQQAAAAKAJ4H3W19jM4APQAANAUEAAAACQB+Bt1MjGzOAAwAAD" +
        "QFBAAAAApAnljdnY18zgA9AAA0BQUAAAAAmAB+gG3YTIyWzOwADJAAADQFBQAAAABrAE3ALNwbutO83gAJwAAANAUFAAAAAJhAfoJd2DyMlczskAyQAAA0BQUAAAAAmACOkG3prY2rzO1ADJAAADQF" +
        "BQAABwBbcD3HLMyLudzM3nAJwAAANAUFAAAFAEuwLNkL3TnJ0Kze0wfQAAA1BQQAAG7sbUJu/BFOEV1+7AAANQUEAAA97j2FPf5jHHMMbe4AADUFBAAADO4MpQz+AxsCCyzuAAA1BQQAAD3uTYVN/g" +
        "McAwxN7gAANQUEAACc7mxzLf4CDAIMTe4AADUFBQAAAr7oHJMSz+dTCskgvFzucAAANQUFAAAAvugMkyDP5wMKwCC8TO5xAAA1BQUAAADO6GylN8/ncxvCILws7nAAADUFBQAAAL7obIMYz+eCCscg" +
        "rDzucAAANQUFAAAEjuyZ1Uef+wMn4CJ9ye6wAAA1BQUAAACO6wjDII/6AhbgEX1p/qQAADYFBAAAA8gcoI7JvX6sPV3tAAA2BQQAAACrSdOO2658fUsr7gAANgUEAAAAqxnSTtp+fG1LK+4AADYFBA" +
        "AAAKsp0k7afnxdS4vuAAA2BQUAAAcF13TZB67Ijcjsyl537sAAADYFBQAAAAjDd9UK3bS+m8rWnRrukAAANgUFAAAABdcE2QCuyAzI4LpeB+7AAAA2BQUAAAAEyALbEI7JC9fgrE2l3tgAADYFBQAA" +
        "CATIktsZjsmr1+28TZXe0AAANgUFAAAABcYE2ACuxwzI4LpOZu7EAAA2BQUAAAEFxgTYAq7HvMjsuk527sAAADcFBAAAru4jbQCrBdYKwD2AAAA3BQQAAH7uVFxQfULKB9ULwAAANwUEAAC+7lM8AG" +
        "0BygfUC8AAADcFBAAAbu4DPABtEco31AvAAAA3BQQAAF3uFVsAXQC8BdcJ0wAANwUFAAAE3u1jO7cE1WC7AV1gCdIAAAA3BQUAAATe7RM7sATVALsAXWBJ0gIAADcFBQAABN7tAzuwBNVwuwhdYDnS" +
        "AAAANwUFAAAAzu4DSNAByQB9QAygdecEAAA3BQUAAAC+7gI30AHJAH1ADKAF5gAAADcFBQAAA77ugjfWAckAfUAMoMXmAAAAOAUEAAA86oxdTduNvbstfu0AADgFBAAACux9XAvdba6tK13uAAA4BQ" +
        "UAAACO1U17sK7mTL2X1Jxc7pEAADgFBQAAAJ7VjYu3vueNvZfVnCzukAAAOAUFAAAAXegKt9Bu2grMwMldCe7AAAA4BQUAAAQ86rjF3E3byNvWuy0H7tAAADgFBQAAAV3oarfUbtpqzMnJTVnuwAAA" +
        "OAUFAAAGXegKt9Vu2qrMyslNWe7AAAA5BQQAADzprE2rPV3+AKwL0wAAOQUEAAAI7E1qXVkK/wBdBukAADkFBAAACuytXL1Li/9gfQjnAAA5BQQAAIrrjTttOxv/AH0H5wAAOQUFAAAAXegMp9DKbg" +
        "fv4ALLAswgAAA5BQUAAACOxE1ZtNWcCu/ABdcm6QEAADkFBQAABUzpusXcu03F3+cAvAC9QAAAOQUFAAABXdcLldLJXbbv7AHKcswQAAA5BQUAAARd6Jyn18puB+/gAsvCzCAAAGgFBQAAAKsAC7Uw" +
        "vt4Ls9C7PQuz0AAA";

    const string PhraseDrawings =
        "TBQUAAAAAAAAAAAAAExAAAAAAAAAA8dNQAFDFCBCNBTXTUAs3byW2ezY111QfszZy6zc6tddUH1UQ95MlEbXXv+87oCbB+7F2gAAAAAAAAAAAABNKioAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHww" +
        "AAAAYwAAAAjAAAAAAAAAUURTU1c0RQAG5yNUAAnAJUJRFRRRVe3u3c2O3rAJ7J7egAnE3evYnL7dhdW7fZ2NWcAF1ZwKwAnJ7Nycyt3OpdW7fZ2NWcAF1ZwLsAnJ1VRe1tlVddW7fZ2NWcAD3q3uYA" +
        "jo3uYLkJ7rUAAAAAAAAAAAAAAAAAAAAAAAAAAABMFBQAAAAAAAAAAAAACLAAAAAAAAAAjAjAABQzQCQUMIwIwATc7NPKzdqMCMAJ7NzK2ezNrAnACdRDjqfVRJwJ//ne5j1RzuiNAAAAAAAAAAAAAE" +
        "wUFAAAAAAAAAAAAAAIwAAAAAAAAABdCcAAJUJRFRRRXQnABN3r2Jy+3Y0JwAns3JzK3c6tCcAJ1VRe1tlVfQn/+t7mC5Ce614AAAAAAAAAAAAATBQUAAAAAAAAAAAAADxgAAAAAAAAAKo9cAA0FDAz" +
        "FDCqPXAJ3dvD2tzoqj1wPdzp2srs3Ko9cD2EQa6I1EO7Pf/J7rBdM97mrQAAAAAAAAAAAABNKioAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIsAAAACYAAAAAqgAAAAAAAAgkQzQlYzQgAJxARSAAqg" +
        "NBNAJBQwh+393Myu3lAs6q7dQAqn7NrTys3ah9LIjIyqLXAIwMgdgAqs3OnK2ezNp9PIjIyqPXAJwMk9gAuslEKOp9VEl9PJnJy7PXAG7q7sIArY7sI9Uc7ogAAAAAAAAAAAAAAAAAAAAAAAAAAABN" +
        "KioAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHwgAAACYAAAAAqgAAAAAAAAgkQzQUYjRAAJxAJTAAqgNBNAJBQwh+393L2e3pAs6n3OcAqn7NrTys3ah9LIjG2dKrAIwIwKwAqs3OnK2ezNp9PIjH2d" +
        "O7AJwIwKsAuslEKOp9VEl9PJnH2dO7AG7n3uUArY7sI9Uc7ogAAAAAAAAAAAAAAAAAAAAAAAAAAABMFBQAAAAAAAAAAAAAPGAAAAAAAAADxz1wADQUMDMUMtY9cAnd28Pa3OrXPXA93Onayuzd1z1w" +
        "PYRBrojURtc9/8nusF0z3ujaAAAAAAAAAAAAAA==";

    const string TimeDrawings =
        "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";

}

































