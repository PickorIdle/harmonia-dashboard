// Finds the "Continue as <name>" button on the game's welcome page, in a picture of the game window. It only looks; it never clicks.
//
// The program may click this one button and nothing else. A wrong answer would click something else in a real account, while no answer
// only means that somebody clicks by hand. So every check below has to agree, and whatever is not certain gives Point.Empty.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;

static class Welcome
{
    // In a window of the usual size the page has a panel on the right, and the button stands in the middle of that.
    const int UsualWidth = 1112, PanelLeft = 715, PanelWidth = 390;

    // The middle of the button in the whole window, or Point.Empty.
    public static Point Find(Bitmap picture, double zoom)
    {
        Point at = Button(picture, zoom);
        if (!at.IsEmpty || Math.Abs(picture.Width - UsualWidth) > 2) return at;
        using (Bitmap panel = picture.Clone(new Rectangle(PanelLeft, 0, PanelWidth, picture.Height), picture.PixelFormat)) at = Button(panel, zoom);
        if (!at.IsEmpty) at.X += PanelLeft;
        return at;
    }

    // The middle of the button, counted in pixels of the picture, or Point.Empty when the picture does not surely show it.
    public static Point Button(Bitmap picture, double zoom)
    {
        string why;
        return Look(picture, zoom, out why);
    }

    // Sizes in pixels at 70% game size (zoom 1.0). Real buttons are 221 or 222 wide between their two edges, and 34 high above the dark line.
    const int MinWidth = 220, MaxWidth = 224, MinHeight = 33, MaxHeight = 35;
    const int Reach = 130;                    // how far from the middle of the window to look
    const int Probe = 100;                    // this far from the middle there is button, but never text
    const double OffCentre = 3;               // the button stands in the middle of the window, give or take this
    const int Tint = 6;                       // how far a colour may be off; between real buttons it is 2 at most
    const int Side = 9, Margin = 14;          // from here on no round corner, and from there on text
    const int TextTop = 6, TextBottom = 4;    // rows above and below the text that are always plain
    // Colours as red, green, blue: the two light rows at the top (the left edge has the first one too), the plain button from its third
    // row to its last, the dark line under it, and its right edge.
    static readonly int[] Light1 = { 0xF0, 0xD9, 0x9D }, Light2 = { 0xF1, 0xD9, 0x96 }, Top = { 0xEC, 0xCF, 0x8B }, Bottom = { 0xD9, 0xB4, 0x60 };
    static readonly int[] Line = { 0x76, 0x52, 0x2E }, RightEdge = { 0x98, 0x70, 0x3B };

    // The words "Continue as", cut out of a picture of the real button: how dark each pixel is, row by row. The first row lies 8 pixels
    // below the top of the button, and the C starts in the third column.
    const int Columns = 67, Rows = 16, WordsAt = 8, FirstInk = 2;
    static readonly byte[] Words = Convert.FromBase64String(
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB" +
        "AAEhytvbdAEAAQABAAEAAQABAAEAAQABAAEGnJsBAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQAAAAAhyXUADqobAAAAAAAAAAAAAAAAAABZ" +
        "sgsABpubAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAGm7MMAAAAAAAAAAAAAAAAAAAAAAAAfbMLAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAADrp0AAAAAAAGm9vbsgwGm7Pb28oaWNvb26Cb25sAfcbJ29M0ADfTNAA321MAWNvb21MAAAAABpvb27IMAH3b27IAACDJ" +
        "UwAAAAAGmrMLDbqbBpqzCw26mwB8swsADbqbAHzJGgaasws20zQANtpTNskaADbTNAAAAAAAACDJdSDJdQAAAAAgyXUAAAAAIMl1AAB8shGanAAGmrILfLIL" +
        "AA26nAB8sgsAfMoaNtM0ADbaU3za2tra2lMAAAAAfNra2nUGmtqyCwAABpqcAAAAACDIdQAAe7ISmpwABpqyDHuyCwANupwAe7ILAHvJGjbSNQA22lmZsgsA" +
        "AAAAAAAAV9I0Dbp1AAAgyNIAAAA22lQADqkhmbMMDrmcBpmcAAaZswx7yhoADbmcAHuzCwB7yho22lQAV9pUV9pUADV1AAAAAHvKGiDInAAAADbaAAAAADXZ" +
        "2dmkFw252dmcAAWZnAAFmbMMH8jZsxm5nAB7swwAe8kaBpnZ2dnZVAB72dmzDAAAAAAfyNmzirMZudnZnAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==");

    // Where each letter starts and ends in the drawing above. Every letter has to fit by itself: "Continue at" is nearly the same picture
    // as "Continue as" when only the whole is compared.
    static readonly int[] LetterStart = { 2, 10, 17, 24, 29, 32, 39, 46, 56, 62 }, LetterEnd = { 10, 17, 24, 29, 32, 39, 46, 53, 62, 67 };
    // Measured: three real buttons reach at least 0.965 for the words and 0.963 for their weakest letter. With one wrong letter the words
    // as a whole can still reach 0.976, so it is the letters that decide: a wrong one stays at 0.905 or less, or has ink in a strange place.
    const double MinWords = 0.93, MinLetter = 0.91;
    const double MaxStray = 0.15;             // how dark it may be where the drawing has nothing, not even next to it; the right words stay below 0.05
    const double Ink = 0.08;                  // darker than this is text; plain button is within 0.01
    const int MinGap = 2, MaxGap = 7;         // empty columns between "as" and the name: 3 or 4 on real buttons, inside a word at most 1

    // The same, and in words why (for the test and for finding out what went wrong).
    internal static Point Look(Bitmap picture, double zoom, out string why)
    {
        why = "no picture";
        if (picture == null) return Point.Empty;
        why = "other game size"; // the letters are only known at this one
        if (!(Math.Abs(zoom - 1) <= 0.01)) return Point.Empty;
        why = "picture too small";
        if (picture.Width < 2 * Reach || picture.Height < MaxHeight + 4) return Point.Empty;

        var strip = new Strip(picture);
        why = "no such button in the middle";
        var found = new List<Rectangle>();
        for (int y = 0; y < strip.H; y++)
            for (int height = MinHeight; height <= MaxHeight && y + height < strip.H; height++)
            {
                // Two columns with all the colours of the button from top to bottom are rare enough to look closer.
                if (!Column(strip, Reach - Probe, y, height) || !Column(strip, Reach + Probe, y, height)) continue;
                Rectangle button = Shape(strip, y, height, ref why);
                if (!button.IsEmpty) found.Add(button);
            }
        if (found.Count == 0) return Point.Empty;
        why = "more than one such button";
        if (found.Count > 1) return Point.Empty;
        var b = found[0];
        if (!SaysContinueAs(strip, b, ref why)) return Point.Empty;
        return new Point(strip.X + b.X + (b.Width - 1) / 2, b.Y + b.Height / 2);
    }

    // The middle part of the picture as plain bytes, because GetPixel is far too slow for this.
    class Strip
    {
        public readonly int X, H;             // where the part starts in the picture, and its height
        public readonly double Middle;        // the middle of the window, counted in this part
        readonly byte[] P;                    // blue, green, red, unused
        const int W = 2 * Reach;
        public Strip(Bitmap b)
        {
            X = b.Width / 2 - Reach; H = b.Height; Middle = b.Width / 2.0 - X; P = new byte[W * H * 4];
            var data = b.LockBits(new Rectangle(X, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < H; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), P, y * W * 4, W * 4); }
            finally { b.UnlockBits(data); }
        }
        public int Red(int x, int y) { return P[(y * W + x) * 4 + 2]; }
        public int Green(int x, int y) { return P[(y * W + x) * 4 + 1]; }
        public int Blue(int x, int y) { return P[(y * W + x) * 4]; }
        public int Light(int x, int y) { return Red(x, y) + Green(x, y) + Blue(x, y); }
        public bool Is(int x, int y, int[] colour, int off)
        {
            return Math.Abs(Red(x, y) - colour[0]) <= off && Math.Abs(Green(x, y) - colour[1]) <= off && Math.Abs(Blue(x, y) - colour[2]) <= off;
        }
    }

    // The colour of a row of the button, counted from its top. Between the light rows and the dark line it changes evenly.
    static int[] Fill(int row, int height)
    {
        if (row == 0) return Light1;
        if (row == 1) return Light2;
        if (row == height) return Line;
        var c = new int[3];
        for (int i = 0; i < 3; i++) c[i] = (int)Math.Round(Top[i] + (Bottom[i] - Top[i]) * (row - 2) / (height - 3.0));
        return c;
    }

    static bool Column(Strip s, int x, int top, int height)
    {
        for (int row = 0; row <= height; row++) if (!s.Is(x, top + row, Fill(row, height), Tint)) return false;
        return true;
    }

    // Is there a whole button at this height: the right width, in the middle, all its edges to be seen and nothing lying over it?
    static Rectangle Shape(Strip s, int top, int height, ref string why)
    {
        // The fifth row lies above the text, so there the button is one long line. Half way down it is widest, below the round corners.
        int left = Reach - Probe, right = Reach + Probe, middle = height / 2;
        why = "not all of the button";
        for (int x = left; x <= right; x++) if (!s.Is(x, top + 4, Fill(4, height), Tint)) return Rectangle.Empty;
        while (left > 2 && s.Is(left - 1, top + middle, Fill(middle, height), Tint)) left--;
        while (right < 2 * Reach - 3 && s.Is(right + 1, top + middle, Fill(middle, height), Tint)) right++;
        int width = right - left + 1;
        why = "button " + width + " wide";
        if (width < MinWidth || width > MaxWidth) return Rectangle.Empty;
        why = "button not in the middle";
        if (Math.Abs((left + right) / 2.0 - s.Middle) > OffCentre) return Rectangle.Empty;

        why = "not all of the button";
        for (int row = 0; row <= height; row++)
        {
            int[] fill = Fill(row, height);
            bool text = row >= TextTop && row < height - TextBottom; // only in these rows, and not near the sides, may there be anything else
            for (int x = left + Side; x <= right - Side; x++)
            {
                if (text && x == left + Margin) x = right - Margin + 1;
                if (!s.Is(x, top + row, fill, Tint)) return Rectangle.Empty;
            }
            if (row < 9 || row > height - 10) continue; // the corners
            if (!s.Is(left - 1, top + row, Light1, 2 * Tint) || !s.Is(right + 1, top + row, RightEdge, 2 * Tint)) return Rectangle.Empty;
            for (int i = 0; i < Side; i++) if (!s.Is(left + i, top + row, fill, Tint) || !s.Is(right - i, top + row, fill, Tint)) return Rectangle.Empty;
        }
        return new Rectangle(left, top, width, height);
    }

    // Does the text start with "Continue as", followed by a space and a name, and nothing before it?
    static bool SaysContinueAs(Strip s, Rectangle b, ref string why)
    {
        // How dark each pixel is, compared with the plain button at the left end of its row.
        int first = -1, last = -1, above = TextTop, high = b.Height - TextBottom - TextTop;
        var ink = new double[b.Width, high];
        for (int y = 0; y < high; y++)
        {
            double plain = 0;
            for (int x = Side; x < Margin; x++) plain += s.Light(b.X + x, b.Y + above + y) / (double)(Margin - Side);
            for (int x = Side; x < b.Width - Side; x++)
            {
                ink[x, y] = 1 - s.Light(b.X + x, b.Y + above + y) / plain;
                if (Math.Abs(ink[x, y]) <= Ink) continue;
                if (first < 0 || x < first) first = x;
                if (x > last) last = x;
            }
        }
        why = "no text";
        if (first < 0) return false;
        why = "text too short";
        if (last < first + Columns + MinGap) return false;
        int before = first, after = b.Width - 1 - last;
        why = "text not in the middle: " + before + " before, " + after + " after";
        if (Math.Abs(before - after) > 3) return false;

        // The text can start at a part of a pixel. The first dark column is known, so only places around it are tried.
        double best = -1, at = 0; int down = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (double x = first - FirstInk - 1.25; x <= first - FirstInk + 1.25; x += 0.125)
            {
                double like = Likeness(ink, 0, Columns, x, dy + WordsAt - above);
                if (like > best) { best = like; at = x; down = dy + WordsAt - above; }
            }
        double weakest = 1; int letter = 0;
        for (int i = 0; i < LetterStart.Length; i++)
        {
            // Chrome puts each letter on a quarter of a pixel, so they do not all move by exactly the same amount.
            double like = -1;
            for (double x = at - 0.25; x <= at + 0.25; x += 0.125) like = Math.Max(like, Likeness(ink, LetterStart[i], LetterEnd[i], x, down));
            if (like < weakest) { weakest = like; letter = i; }
        }

        // Accents and tails of other letters are small, but they stand where "Continue as" has nothing at all.
        double stray = 0; int start = (int)Math.Round(at);
        for (int y = 0; y < high; y++)
            for (int x = FirstInk; x < Columns - 1; x++)
                if (!Drawn(x - 1, y - down) && !Drawn(x, y - down) && !Drawn(x + 1, y - down)) stray = Math.Max(stray, Math.Abs(ink[start + x, y]));

        // After the "s" comes a space. Without one it is a longer word, and with nothing behind it there is no name.
        int end = start + Columns, gap = 0;
        while (end < last && !Empty(ink, end)) end++;
        while (end + gap < last && Empty(ink, end + gap)) gap++;
        int tail = end - start - Columns; // the drawing stops just before the end of the "s"

        why = string.Format(CultureInfo.InvariantCulture, "words {0:0.000}, weakest letter {1:0.000} (#{2}), stray {7:0.00}, s ends +{3}, gap {4}, text {5}/{6} from the sides", best, weakest, letter + 1, tail, gap, before, after, stray);
        return best >= MinWords && weakest >= MinLetter && stray <= MaxStray && tail <= 3 && gap >= MinGap && gap <= MaxGap;
    }

    static bool Drawn(int x, int y) { return y >= 0 && y < Rows && Words[y * Columns + x] > 0; }

    static bool Empty(double[,] ink, int x)
    {
        for (int y = 0; y < ink.GetLength(1); y++) if (Math.Abs(ink[x, y]) > Ink) return false;
        return true;
    }

    // How much the picture looks like columns from..to of the drawing when its first column lies at "at": 1 is the same, 0 is unrelated.
    static double Likeness(double[,] ink, int from, int to, double at, int down)
    {
        int whole = (int)Math.Floor(at); double part = at - whole;
        double t = 0, p = 0, tt = 0, pp = 0, tp = 0; int n = (to - from) * Rows;
        for (int y = 0; y < Rows; y++)
            for (int x = from; x < to; x++)
            {
                double drawn = Words[y * Columns + x] / 255.0;
                double seen = ink[whole + x, down + y] * (1 - part) + ink[whole + x + 1, down + y] * part;
                t += drawn; p += seen; tt += drawn * drawn; pp += seen * seen; tp += drawn * seen;
            }
        double spread = (tt - t * t / n) * (pp - p * p / n);
        return spread <= 1e-9 ? 0 : (tp - t * p / n) / Math.Sqrt(spread);
    }
}
