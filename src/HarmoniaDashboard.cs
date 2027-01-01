// Harmonia Dashboard: docks real Chrome windows, one per account, into one window.
// It only positions windows, shows pictures of them and reads numbers from those. It never types and never plays.
// The only clicks are those that log a game in after "Open all" or "Update" was clicked (see "Logging in"), and those that
// open and close the routine window for "Save hunt report" (see Report.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;

public class Account
{
    public string Name = "";
    public string Color = "#E0B050";
    public string LoginWith;             // "Google", or "Password" for an account whose password Chrome has saved; chosen in Settings
    public int Scale = 70;
    public bool Muted = false;
}

public class Config
{
    public string Url = "https://harmoniaidle.com/play/";
    public string Layout = "Grid";
    public string LastLayout = "Grid";  // where "Shrink" returns to
    public string TeamLayout = "Grid";   // the view of a single team that comes back after "All teams"
    public int EcoFps = 10;              // pictures per second for games you are only watching; 0 = no limit
    public bool EnergySaver = true;      // Chrome's own energy saver: draws at 30 fps instead of 60
    public int Focused = 0;              // 0 to 3 is the first team, 4 to 7 the second, 8 to 11 the third
    public int TeamCount = 1;            // teams of four games, each game with its own login
    public bool SecondTeam = false;      // only read from settings of the version that had two teams at most
    [XmlIgnore] public int Team = 0;     // the one on show; it always starts with the first
    public string Team1Name = "Team 1", Team2Name = "Team 2", Team3Name = "Team 3";
    public bool OpenOnStart = false;
    public bool AlwaysOnTop = false;
    public AlertSettings Alerts = new AlertSettings();
    public PlannerSettings Planner = new PlannerSettings();
    public bool ShowShopping = false;
    public string SummaryFilter = "";    // what the summary shows: all teams, a team or a character
    public bool ShoppingOwnTime = false; // the list is for the hunting time they have, instead of 8 hours
    public bool ShowStats = false; public string StatsPlace = "";   // the small window with hunt stats
    public string ShoppingPlace = "";    // the small shopping list, as for the widget below
    public bool ShowWidget = false;
    public string WidgetPlace = "";      // "x,y,width,height" once it has been moved
    public List<Account> Accounts = new List<Account>();

    // In the user's home folder, so logins survive the program being moved or rebuilt.
#if PREVIEW
    public static readonly string Dir = Environment.GetEnvironmentVariable("HARMONIA_PREVIEW");
#else
    public static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HarmoniaDashboard");
#endif
    static string FilePath { get { return Path.Combine(Dir, "settings.xml"); } }

    public static Config Load()
    {
        Config c = null;
        try
        {
            if (File.Exists(FilePath))
                using (var s = File.OpenRead(FilePath))
                    c = (Config)new XmlSerializer(typeof(Config)).Deserialize(s);
        }
        catch (Exception)
        {
            // Keep the unreadable file for inspection and start from defaults.
            File.Copy(FilePath, FilePath + ".bad", true);
        }
        if (c == null) c = new Config();
        string[] colors = { "#E0B050", "#4FB3A5", "#7C9CF0", "#E0707A", "#C08AE0", "#8BC46A", "#5FC0E8", "#E8935A", "#F09CC0", "#C9CF62", "#7FE0C0", "#B08A6A" };
        if (c.SecondTeam) { c.SecondTeam = false; c.TeamCount = Math.Max(2, c.TeamCount); }
        c.TeamCount = Math.Max(1, Math.Min(Limits.Teams, c.TeamCount));
        while (c.Accounts.Count < Limits.Games)
            c.Accounts.Add(new Account { Name = "Account " + (c.Accounts.Count + 1), Color = colors[c.Accounts.Count], Muted = c.Accounts.Count > 3 && c.Accounts[0].Muted, Scale = c.Accounts.Count > 3 ? c.Accounts[0].Scale : 70 });
        c.Focused = Math.Max(0, c.Focused) % 4;
        for (int i = 0; i < c.Accounts.Count; i++) if (c.Accounts[i].LoginWith != "Google") c.Accounts[i].LoginWith = "Password";
        // Views of older versions that are gone.
        c.TeamLayout = "Grid";
        if (c.LastLayout != "All") c.LastLayout = "Grid";
        if (c.Layout != "Focus" && c.Layout != "Overview" && c.Layout != "Planner" && c.Layout != "Shopping" && c.Layout != "Places" && c.Layout != "Summary" && c.Layout != "Stats") c.Layout = c.LastLayout;
        if (c.Alerts == null) c.Alerts = new AlertSettings();
        if (c.Planner == null) c.Planner = new PlannerSettings();
        return c;
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        string tmp = FilePath + ".tmp";
        using (var s = File.Create(tmp)) new XmlSerializer(typeof(Config)).Serialize(s, this);
        SafeFile.Swap(tmp, FilePath);
    }
}

// A short diary of what happened to the game windows, to find the cause when something goes wrong.
static class Diary
{
    static readonly object gate = new object();
    public static void Note(string what)
    {
        try
        {
            lock (gate)
            {
                string file = Path.Combine(Config.Dir, "dashboard.log");
                if (File.Exists(file) && new FileInfo(file).Length > 200000) { File.Copy(file, file + ".old", true); File.Delete(file); }
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + what + Environment.NewLine);
            }
        }
        catch (IOException) { } // never let the diary get in the way
        catch (UnauthorizedAccessException) { }
    }
}

static class Native
{
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);

    // Chrome leaves the frame away from a window that was opened outside the screen. Its page then starts 7 pixels more to
    // the left, and there is more room for it. True for such a window.
    public const int Frame = 7;
    public static bool Frameless(IntPtr h, RECT whole) { RECT page; return GetClientRect(h, out page) && page.R > 0 && page.R == whole.R - whole.L; }
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT i);
    // How long nobody has touched the mouse or the keyboard.
    public static double IdleSeconds()
    {
        var i = new LASTINPUT { Size = 8 };
        return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Time) / 1000.0 : 0;
    }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    [StructLayout(LayoutKind.Sequential)] public struct THUMB { public int Flags; public RECT Dest, Source; public byte Opacity; public int Visible, ClientOnly; }
    [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMB p);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    public const uint GW_HWNDPREV = 3, SWP_NOSIZE = 1, SWP_NOMOVE = 2;
    public const int GWLP_HWNDPARENT = -8;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint kind);
    [DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr process);

    // The top-level window visible at a point on the screen.
    public static IntPtr WindowAt(int x, int y) { return GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2); }

    public static bool IsAbove(IntPtr h, IntPtr other)
    {
        for (IntPtr w = GetWindow(other, GW_HWNDPREV); w != IntPtr.Zero; w = GetWindow(w, GW_HWNDPREV)) if (w == h) return true;
        return false;
    }

    // Puts h directly above another window without activating it or raising it over other programs.
    public static void PutAbove(IntPtr h, IntPtr below)
    {
        IntPtr prev = GetWindow(below, GW_HWNDPREV);
        if (prev != h) SetWindowPos(h, prev, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
    }
    public const uint GW_OWNER = 4, WM_CLOSE = 0x10, WM_ENDSESSION = 0x16;
    public const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_ASYNC = 0x4000;
}

static class Theme
{
    public static readonly Color Back = ColorTranslator.FromHtml("#07131F");
    public static readonly Color Bar = ColorTranslator.FromHtml("#0E2236");
    public static readonly Color Btn = ColorTranslator.FromHtml("#17344F");
    public static readonly Color Text = ColorTranslator.FromHtml("#E8EEF4");
    public static readonly Color Dim = ColorTranslator.FromHtml("#93A7BA");
    public static readonly Color Gold = ColorTranslator.FromHtml("#E8BE62");

    public static Color Parse(string html)
    {
        try { return ColorTranslator.FromHtml(html); } catch (Exception) { return Gold; }
    }

    public static Button MakeButton(string text, string tip, ToolTip tips, EventHandler click)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat, BackColor = Btn, ForeColor = Text,
            Font = new Font("Segoe UI", 9f), Margin = new Padding(3, 3, 3, 3),
            Padding = new Padding(4, 0, 4, 0), Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        b.AccessibleName = tip;
        if (tips != null) tips.SetToolTip(b, tip);
        b.Click += click;
        return b;
    }
}

// One live picture of part of a game window, drawn by Windows itself at almost no cost.
class LivePicture
{
    IntPtr thumb = IntPtr.Zero, source = IntPtr.Zero;

    public void Show(Form on, IntPtr game, Rectangle from, Rectangle to)
    {
        if (game != source) { Hide(); if (Native.DwmRegisterThumbnail(on.Handle, game, out thumb) != 0) { thumb = IntPtr.Zero; return; } source = game; }
        var p = new Native.THUMB
        {
            Flags = 1 | 2 | 4 | 8, Opacity = 255, Visible = 1,
            Dest = new Native.RECT { L = to.Left, T = to.Top, R = to.Right, B = to.Bottom },
            Source = new Native.RECT { L = from.Left, T = from.Top, R = from.Right, B = from.Bottom }
        };
        Native.DwmUpdateThumbnailProperties(thumb, ref p);
    }

    public void Hide()
    {
        if (thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(thumb);
        thumb = source = IntPtr.Zero;
    }
}

// Where things are inside a game window of the fixed size in which it is read, at 70% game size.
static class Parts
{
    public static readonly Size Window = new Size(1100, 790);
    // The lower shape, for the small games beside a large one: the same width makes the map and the hunt panel next to it fit a wide place.
    public static readonly Size LowWindow = new Size(1100, 500);
    public static readonly Rectangle LowGame = new Rectangle(271, 28, 818, 420);
    public static readonly Rectangle Game = new Rectangle(170, 29, 718, 710);
    // The two panels with the numbers: the supplies (seven rows) and the hunt itself (three finds). Each is
    // cut between two rows, and the dashboard draws a common bottom edge under them, "Tall" below their tops.
    public static readonly Rectangle Supplies = new Rectangle(8, 342, 156, 288), Hunt = new Rectangle(891, 29, 197, 279);
    public const int Tall = 296;

    // Where such a panel is in a picture of the window, and its colours there, to draw the bottom edge with.
    public class Spot
    {
        public int Top, Bottom;       // Bottom is zero when the panel goes on below the cut
        public bool Found;
        public Color Left = ColorTranslator.FromHtml("#14304A"), Right = ColorTranslator.FromHtml("#14304A"), Line = ColorTranslator.FromHtml("#31557F");
    }

    // probe: a column inside the panel where its edges are easy to see. old: the top to use when none is found.
    public static Spot Find(Bitmap b, Rectangle part, int probe, int from, int to, int old)
    {
        int top = PanelTop(b, probe, from, to);
        // Text or a bar can hide the gap in one column. At the hunt panel two more columns are safe to look at.
        if (part.X > b.Width / 2) top = Math.Max(top, Math.Max(PanelTop(b, part.X + part.Width / 3, from, to), PanelTop(b, part.X + part.Width * 2 / 3, from, to)));
        var s = new Spot { Found = top > 0, Top = top > 0 ? top : old };
        int bright = 0, dark = 0;
        for (int y = s.Top + 20; y < Math.Min(s.Top + part.Height, b.Height) && s.Bottom == 0; y++)
        {
            int light = Light(b, probe, y);
            if (light > 250) { bright = y; dark = 0; } else if (light >= 112) bright = 0; else if (bright > 0 && ++dark >= 5) s.Bottom = bright + 1;
        }
        int row = s.Top + (s.Bottom > 0 ? (s.Bottom - s.Top) / 2 : part.Height - 3);
        if (row >= b.Height || part.Right > b.Width) return s;
        s.Left = b.GetPixel(part.X + 4, row); s.Right = b.GetPixel(part.Right - 5, row); s.Line = b.GetPixel(part.X, row);
        for (int x = part.X + 1; x < part.X + 3; x++) { Color c = b.GetPixel(x, row); if (c.R + c.G + c.B > s.Line.R + s.Line.G + s.Line.B) s.Line = c; }
        return s;
    }

    static int Light(Bitmap b, int x, int y)
    {
        int sum = 0;
        for (int i = 0; i <= 6; i += 3) { Color c = b.GetPixel(Math.Min(x + i, b.Width - 1), y); sum += c.R + c.G + c.B; }
        return sum / 3;
    }

    // Finds the top edge of the last panel between two heights: a bright line right under a dark gap. Zero if none.
    public static int PanelTop(Bitmap b, int x, int from, int to)
    {
        int dark = 0, found = 0;
        for (int y = from; y < Math.Min(to, b.Height); y++)
        {
            int light = Light(b, x, y);
            if (light < 112) { dark++; continue; }
            if (dark >= 5 && light > 250) found = y;
            dark = 0;
        }
        return found;
    }

    public static readonly Rectangle LevelBar = new Rectangle(179, 717, 700, 11);

    // Finds "42 min to level 125" inside the level bar: the part after the last "·" of a centred line.
    // The line moves as its numbers change, so this looks for the letters instead of using a fixed place.
    // Returns an empty rectangle when the line is not clearly there.
    public static Rectangle LevelText(Bitmap b, Rectangle bar)
    {
        bar.Intersect(new Rectangle(0, 0, b.Width, b.Height));
        int first = -1, last = -1, afterDot = -1, start = -1, top = 0, bottom = 0, gap = 0, dotEnd = -1;
        for (int x = bar.Left; x <= bar.Right; x++)
        {
            int hi = -1, lo = -1;
            if (x < bar.Right)
                for (int y = bar.Top; y < bar.Bottom; y++)
                    if (b.GetPixel(x, y).B > 150) { if (hi < 0) hi = y; lo = y; } // white letters; the gold bar has little blue
            if (hi >= 0)
            {
                if (start < 0)
                {
                    if (dotEnd >= 0 && gap >= 2) afterDot = x;
                    dotEnd = -1; start = x; top = hi; bottom = lo;
                }
                top = Math.Min(top, hi); bottom = Math.Max(bottom, lo);
                if (first < 0) first = x;
                last = x; continue;
            }
            if (start >= 0)
            {
                // A dot is small, stands clear of its neighbours and floats at mid height.
                bool dot = x - start <= 3 && bottom - top <= 2 && gap >= 2 && top > bar.Top + 1 && bottom < bar.Bottom - 2;
                dotEnd = dot ? x : -1; start = -1; gap = 0;
            }
            gap++;
        }
        bool centred = first >= 0 && Math.Abs((first + last) / 2.0 - (bar.Left + bar.Right) / 2.0) <= 6;
        if (!centred || afterDot < 0 || last - afterDot < 50) return Rectangle.Empty;
        return Rectangle.FromLTRB(afterDot - 2, bar.Top, last + 4, bar.Bottom);
    }

    public static Rectangle Scale(Rectangle r, double k) { return new Rectangle((int)(r.X * k), (int)(r.Y * k), (int)(r.Width * k), (int)(r.Height * k)); }

    // Largest rectangle with the shape of "from" that fits in "box"; atTop keeps it at the top instead of centred.
    public static Rectangle Fit(Size from, Rectangle box, bool atTop)
    {
        double k = Math.Min((double)box.Width / from.Width, (double)box.Height / from.Height);
        int w = (int)(from.Width * k), h = (int)(from.Height * k);
        return new Rectangle(box.X + (box.Width - w) / 2, atTop ? box.Y : box.Y + (box.Height - h) / 2, w, h);
    }
}

// One account: a header strip plus the area where its game is shown.
class Tile : Panel
{
    readonly Dashboard dash;
    public readonly int Index;
    readonly Panel header = new Panel();
    readonly FlowLayoutPanel buttons = new FlowLayoutPanel();
    readonly Label name = new Label();
    readonly Panel stripe = new Panel();
    readonly Panel slot = new Panel();
    readonly Label hint = new Label();
    readonly Button openBig, openClose, focus, minimize;
    readonly LivePicture picture = new LivePicture();
    IntPtr hwnd = IntPtr.Zero, owner = IntPtr.Zero;
    DateTime launchedAt = DateTime.MinValue;
    bool launching, restarting, closing;
    DateTime closeAsked, closeStarted;

    // It was seen in the game itself, past the login pages. Beside a large game its window then waits behind the dashboard, which
    // shows a live picture of it.
    public bool Pictured;
    // Minimized: the window is hidden, so Chrome stops drawing. The hunt itself runs on the game's servers.
    public bool Minimized;
    bool shown = true;
    DateTime stillAt = DateTime.MinValue;
    public Bitmap Still;
    // Where "42 min to level 125" is inside the game window right now.
    public Rectangle LevelPart { get; private set; }
    // Where the supplies and hunt panels are in the window.
    Parts.Spot[] panels;
    public Parts.Spot[] Panels
    {
        get { return panels ?? (panels = new[] { new Parts.Spot { Top = (int)(Parts.Supplies.Y * Zoom) }, new Parts.Spot { Top = (int)(Parts.Hunt.Y * Zoom) } }); }
    }

    static Parts.Spot[] FindPanels(Bitmap b, double zoom, int border, int supplies, int hunt)
    {
        Rectangle left = Parts.Scale(Parts.Supplies, zoom), right = Parts.Scale(Parts.Hunt, zoom); left.X += border; right.X += border;
        return new[]
        {
            Parts.Find(b, left, (int)(38 * zoom) + border, (int)(150 * zoom), (int)(480 * zoom), supplies),
            Parts.Find(b, right, (int)(898 * zoom) + border, (int)(60 * zoom), (int)(200 * zoom), hunt)
        };
    }

    // In a hunt, a panel without a visible top was only scrolled: it still starts where it did. In town it starts at the top.
    int OldHuntTop { get { return InTown ? (int)(Parts.Hunt.Y * Zoom) : Panels[1].Top; } }
    DateTime trimAt = DateTime.MaxValue;
    bool finding; int missed; DateTime foundAt = DateTime.MinValue;

    Account Acc { get { return dash.Cfg.Accounts[Index]; } }
    string ProfileDir { get { return Path.Combine(Config.Dir, "profiles", "account" + (Index + 1)); } }
    public IntPtr Window { get { return hwnd; } }
    public bool Running { get { return hwnd != IntPtr.Zero; } }
    public bool Busy { get { return Running || launching; } }
    public bool Launching { get { return launching; } }
    // Opened only to update its team: it closes by itself afterwards, unless the user wants to see it.
    public bool Extra;
    public double OpenFor { get { return (DateTime.Now - openedAt).TotalSeconds; } }
    // It closes and comes straight back.
    public bool Reopening { get { return restarting; } }
    // It is not on show: out of sight.
    public bool Away { get { return !dash.OnShow(Index); } }
    bool Behind { get { return Running && (glancing || Away || dash.PageOpen || Minimized && !Pictured) || Running && Pictured && (dash.PageOpen || dash.Cfg.Layout == "Focus" && dash.Cfg.Focused != Index || glancing); } }
    // The small games beside a large one use the lower window shape.
    bool Low { get { return !glancing && dash.Cfg.Layout == "Focus"; } }
    bool StillLow { get { return Still != null && Still.Height < 600 * Zoom; } }

    // ---- "Load info to overview" ----
    // Numbers for the overview are only read when the user presses that button. A game whose window cannot be read where it
    // is, steps out of sight for a few seconds in the size that can; meanwhile its place shows the last picture.
    bool glancing, loading, loadGood, loadSome, recording; int? recorded; DateTime loadAt, loadGrab; Bitmap curtain;
    public bool Loading { get { return loading && !watching; } }
    public bool Glancing { get { return glancing; } }

    // The same for the planner, which only wants the hunting time left.
    // When it is at home and the time on the town page cannot be read, it clicks "Character" once, reads it there and closes that window.
    public void Record() { if (!Running || Loading || Signing) return; recording = true; recorded = null; character = Character.No; Load(); }
    bool hurry;                              // only the supplies are missing: a number that goes down covers them again and again
    enum Character { No, Wanted, Open, Shut }
    Character character; DateTime characterAt;

    public void Load()
    {
        if (!Running || Loading || Signing) return;
        if (watching) { watching = loadGood = loadSome = hurry = false; loadAt = DateTime.Now; return; } // it is being looked at already: just go on, for the numbers
        bool inPlace = Live && !Low;         // in the low shape the supplies are not all in sight, so it gets its normal size for a moment
        if (!inPlace && shown) curtain = Grab(hwnd);
        loading = true; Blessed = null; glancing = !inPlace; loadGood = loadSome = hurry = false; loadAt = DateTime.Now; loadGrab = loadAt.AddMilliseconds(inPlace ? -1000 : 800);
        RefreshLook(); slot.Refresh(); Place();
    }

    // ---- "Save hunt report" ----
    // Steps out of sight like for a load, because the routine is opened for a moment. The reading itself is in Report.cs.
    bool reporting, reportBegun; ReportMember reported; string reportPlace = ""; int? reportMinutes;

    public void Report()
    {
        if (!Running || Loading || Signing) return;
        bool inPlace = Live; if (!inPlace && shown) curtain = Grab(hwnd);
        reporting = true; reportBegun = false; reported = null; reportPlace = ""; reportMinutes = null;
        watching = false; loading = true; glancing = !inPlace; loadGood = loadSome = hurry = false; loadAt = DateTime.Now;
        RefreshLook(); slot.Refresh(); Place();
    }

    void ReportStep(DateTime now)
    {
        if (!reportBegun && Running && (now - loadAt).TotalMilliseconds > 900)
        {
            reportBegun = true; loadAt = now; IntPtr game = hwnd; int index = Index; string name = dash.Cfg.Accounts[Index].Name;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string place = ""; int? minutes = null; ReportMember m;
                try { m = GamePage.Read(game, index, name, out place, out minutes); }
                catch (Exception ex) { m = new ReportMember { Index = index, Name = name, Trouble = "It could not be read: " + ex.Message }; }
                try { dash.BeginInvoke((Action)delegate { if (reporting && game == hwnd) { reportPlace = place; reportMinutes = minutes; reported = m; } }); }
                catch (InvalidOperationException) { } // dashboard closing
            });
        }
        if (Running && reported == null && (now - loadAt).TotalSeconds < 50) return;
        ReportMember done = reported ?? new ReportMember { Index = Index, Name = dash.Cfg.Accounts[Index].Name, Trouble = Running ? "It took too long to read." : "Its game was closed." };
        reporting = loading = glancing = hurry = false; trimAt = now.AddSeconds(5);
        if (curtain != null) { curtain.Dispose(); curtain = null; }
        RefreshLook(); Place(); Diary.Note("game " + (Index + 1) + ": hunt report" + (done.Trouble == "" ? " read" : ", " + done.Trouble));
        dash.ReportDone(done, reportPlace, reportMinutes);
    }

    // ---- "Load hunt stats" ----
    // Like the report: out of sight, because "Hunt statistics" is unfolded for a moment. The reading itself is in Damage.cs.
    bool counting, countBegun; DamageMember counted; string countPlace = "";

    public void Count()
    {
        if (!Running || Loading || Signing) return;
        bool inPlace = Live; if (!inPlace && shown) curtain = Grab(hwnd);
        counting = true; countBegun = false; counted = null; countPlace = "";
        watching = false; loading = true; glancing = !inPlace; loadGood = loadSome = hurry = false; loadAt = DateTime.Now;
        RefreshLook(); slot.Refresh(); Place();
    }

    void CountStep(DateTime now)
    {
        string called = dash.Cfg.Accounts[Index].Name;
        if (!countBegun && Running && (now - loadAt).TotalMilliseconds > 900)
        {
            countBegun = true; loadAt = now; IntPtr game = hwnd; int index = Index;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string place = ""; DamageMember m;
                try { m = GameDamage.Read(game, index, called, out place); }
                catch (Exception ex) { m = new DamageMember { Index = index, Name = called, Trouble = "It could not be read: " + ex.Message }; }
                try { dash.BeginInvoke((Action)delegate { if (counting && game == hwnd) { countPlace = place; counted = m; } }); }
                catch (InvalidOperationException) { } // dashboard closing
            });
        }
        if (Running && counted == null && (now - loadAt).TotalSeconds < 40) return;
        DamageMember done = counted ?? new DamageMember { Index = Index, Name = called, Trouble = Running ? "It took too long to read." : "Its game was closed." };
        counting = loading = glancing = hurry = false; trimAt = now.AddSeconds(5);
        if (curtain != null) { curtain.Dispose(); curtain = null; }
        RefreshLook(); Place(); Diary.Note("game " + (Index + 1) + ": hunt stats" + (done.Trouble == "" ? " read" : ", " + done.Trouble));
        dash.CountDone(done, countPlace);
    }

    void LoadStep()
    {
        DateTime now = DateTime.Now; if (reporting) { ReportStep(now); return; } if (counting) { CountStep(now); return; }
        if (Running && recording && UseCharacter(now)) return;
        if (!Running || loadGood || (now - loadAt).TotalSeconds > (hurry ? 16 : 9))
        {
            bool looked = watching;
            loading = glancing = watching = hurry = false; if (!looked) trimAt = now.AddSeconds(5);
            if (curtain != null) { curtain.Dispose(); curtain = null; }
            RefreshLook(); Place();
            if (looked) { Watched(loadGood); return; }
            if (recording) { recording = false; dash.RecordDone(Index, recorded); } else dash.LoadDone(Index, loadGood || loadSome);
            return;
        }
        if (readingNow || (now - loadGrab).TotalMilliseconds < (hurry ? 300 : 1000)) return;
        loadGrab = now; TakeStill();
    }
    // Opens the Character window when that is needed, and closes it again. True while it is busy with that.
    bool UseCharacter(DateTime now)
    {
        if (readingNow || (now - pressAt).TotalSeconds < PressPause) return character == Character.Wanted || character == Character.Open && loadGood;
        if (character == Character.Wanted) character = PressIn("Character", Popup.FindCharacter) ? Character.Open : Character.Shut;
        else if (character == Character.Open && (loadGood || (now - characterAt).TotalSeconds > 8)) { PressIn("the cross", Popup.FindCross); character = Character.Shut; characterAt = now; return true; }
        else return character == Character.Shut && (now - characterAt).TotalSeconds < 1;
        characterAt = now; loadAt = now; loadGrab = now.AddMilliseconds(200);
        return true;
    }

    bool PressIn(string what, Func<Bitmap, double, Point> find)
    {
        Point at; using (Bitmap b = Grab(hwnd)) at = b == null ? Point.Empty : find(b, Zoom);
        if (at.IsEmpty) return false;
        pressAt = DateTime.Now; bool sent = ClickAt(at);
        Diary.Note("game " + (Index + 1) + ": " + what + (sent ? " clicked" : " could not be clicked"));
        return sent;
    }

    // The place comes from a picture, and those always have the frame.
    bool ClickAt(Point at)
    {
        Native.RECT r;
        return Native.GetWindowRect(hwnd, out r) && Clicker.At(hwnd, Native.Frameless(hwnd, r) ? new Point(at.X - Native.Frame, at.Y) : at);
    }

    // ---- Logging in ----
    // Only after "Open all" was clicked, one game after the other. Out of sight, in the size in which the pages are known, it
    // clicks the button that takes the user back into the game: "Continue as ...", "Log in", "Enter Game", and then
    // "Continue watching" in the "Welcome back" window. Each one once, and never within two seconds of the click before. "Log in" only when Chrome has filled in both fields by itself: a
    // password is never seen, kept or typed here. Accounts that belong to Google get "Google" instead: Chrome knows who the user is
    // there, so its window closes by itself after a second. Anything else that comes up is left for the user, such as choosing between two characters.
    static readonly string[] ButtonNames = { "Continue", "Log in", "the character", "Enter Game", "Continue watching", "Google" };
    const int LogIn = 1, Google = 5, PressPause = 2, LoginPause = 8, LoginReady = 3;     // seconds; many logins at once are refused by the game
    static DateTime pressAt = DateTime.MinValue, loginAt = DateTime.MinValue;
    bool signing, signWanted, peering; DateTime signAt, peerAt, sawAt; Point button; int buttonIs;
    readonly bool[] pressed = new bool[6]; DateTime insideAt, loginSeen; bool twice, wasOpen, told;
    public bool Signing { get { return signing || signWanted; } }
    public bool InGame { get { return Running && !HuntLost && !NothingYet; } }

    public void OpenAndSignIn()
    {
        if (Signing) return;
        signWanted = true; signAt = DateTime.Now; wasOpen = Running;
        if (!Running) Launch(true);
        RefreshLook();
    }

    void SignStep()
    {
        DateTime now = DateTime.Now;
        if (signWanted)
        {
            if (!Busy && !closing && !restarting) { SignedIn("Chrome did not open."); return; }
            if (!Running || loading || looking || closing) return;
            signWanted = false; signing = glancing = true; Minimized = false; signAt = sawAt = now; insideAt = DateTime.MaxValue; button = Point.Empty; buttonIs = -1;
            Array.Clear(pressed, 0, pressed.Length); twice = told = false; RefreshLook(); Place(); return;
        }
        if ((now - signAt).TotalSeconds > 120) { SignedIn("It took too long."); return; }
        if (peering || !shown || (now - peerAt).TotalMilliseconds < 700) return;
        peering = true; peerAt = now; IntPtr game = hwnd; double zoom = Zoom; int border = Border; bool google = Acc.LoginWith == "Google";
        ThreadPool.QueueUserWorkItem(delegate
        {
            int which = -1; Point at = Point.Empty; bool inside = false, tooMany = false, says = false;
            try
            {
                using (Bitmap b = Grab(game))
                {
                    if (b != null && !FindButton(b, zoom, google, out which, out at))
                    {
                        HuntSnapshot found = HuntReader.Read(b, zoom, border);
                        inside = found.Hunting || found.InTown || found.Report || found.MinutesLeft != null || found.HandPart != null || Popup.Shown(b, zoom);
                        if (!inside) { says = GameSays.Shown(b, zoom); tooMany = says && GameSays.TooMany(b, zoom); }
                    }
                }
            }
            catch (Exception) { } // window closed meanwhile
            try { dash.BeginInvoke((Action)delegate { peering = false; if (signing && game == hwnd) Peered(which, at, inside, says, tooMany); }); }
            catch (InvalidOperationException) { } // dashboard closing
        });
    }

    static bool FindButton(Bitmap b, double zoom, bool google, out int which, out Point at)
    {
        which = 0; at = Welcome.Find(b, zoom); if (!at.IsEmpty) return true;
        which = google ? Google : LogIn; at = google ? LoginPage.FindGoogle(b, zoom) : LoginPage.Find(b, zoom); if (!at.IsEmpty) return true;
        which = 3; at = Popup.FindEnter(b, zoom); if (!at.IsEmpty) return true;
        which = 4; at = Popup.Find(b, zoom); if (at.IsEmpty) at = Popup.FindTrained(b, zoom); if (!at.IsEmpty) return true;
        which = -1; return false;
    }

    void Peered(int which, Point at, bool inside, bool says, bool tooMany)
    {
        DateTime now = DateTime.Now; bool any = Array.IndexOf(pressed, true) >= 0;
        if (tooMany)
        {
            // Nothing clicked yet in a window that was open already: that is the message from the time before. A new window starts afresh.
            if (wasOpen && !any) Afresh(); else Refused();
            return;
        }
        // Another message, seen twice in a row: that is for the user to read.
        if (says && told) { SignedIn("The game shows a message. Please look at it."); return; }
        told = says;
        if (which < 0)
        {
            buttonIs = -1;
            // "Welcome back" can come a moment after the game itself.
            if (inside && insideAt == DateTime.MaxValue) insideAt = now;
            if (inside && (pressed[4] || (now - insideAt).TotalSeconds > 5)) SignedIn(null);
            // The game takes a while to load. When no known page comes at all, it is something for the user.
            // After "Enter Game" the login is done, whatever the game shows then, unless it says that it could not connect.
            else if (!inside && pressed[3] && (now - sawAt).TotalSeconds > 20) SignedIn(KeepPage() ? null : "The game could not connect. Please look at it.");
            else if (!inside && (now - sawAt).TotalSeconds > (any ? 40 : 25)) SignedIn(Unknown);
            return;
        }
        sawAt = now;
        if (pressed[which])
        {
            if (which == Google && (now - pressAt).TotalSeconds < 30) return; // its window lies in front of this page
            if (which == Google) SignedIn(Unknown);
            // A slow page can miss the first click on "Continue": then once more, and only that button.
            else if (which == 0 && !twice && (now - pressAt).TotalSeconds > 8) { twice = true; pressed[0] = false; buttonIs = -1; }
            else if ((now - pressAt).TotalSeconds > 15) SignedIn("\"" + ButtonNames[which] + "\" was clicked, but the page stayed. Please look at it.");
            return;
        }
        // Seen twice in the same place: then the page has finished moving.
        bool still = which == buttonIs && Math.Abs(at.X - button.X) <= 1 && Math.Abs(at.Y - button.Y) <= 1;
        // The login page shows its buttons before they work, while it is still loading: a click then is lost. So it gets a few seconds first.
        bool login = which == LogIn || which == Google;
        if (login && buttonIs != which) loginSeen = now;
        button = at; buttonIs = which;
        if (login && (now - loginSeen).TotalSeconds < LoginReady) return;
        if (!still || (now - pressAt).TotalSeconds < PressPause || login && (now - loginAt).TotalSeconds < LoginPause) return;
        pressed[which] = true; pressAt = now; if (login) loginAt = now;
        bool sent = ClickAt(at);
        Diary.Note("game " + (Index + 1) + ": " + ButtonNames[which] + (sent ? " clicked" : " could not be clicked"));
    }

    // The game allows only so many logins in a while. It is not tried again until the dashboard says so; its message stays on show.
    void Refused()
    {
        signing = signWanted = glancing = openQuiet = false;
        uint browser; Native.GetWindowThreadProcessId(hwnd, out browser); Front.Free(browser);
        watchAt = DateTime.Now.AddSeconds(5);
        Diary.Note("game " + (Index + 1) + ": the game says that there were too many logins");
        RefreshLook(); Place(); dash.SignRefused(Index);
    }

    // Closes the window and logs in again in a new one.
    void Afresh()
    {
        bool extra = Extra; signing = signWanted = glancing = false;
        CloseGame(); OpenAndSignIn(); Extra = extra;
    }

    // Keeps a picture of a page after "Enter Game" that was not known, to find out later what it was: never a login page.
    // Returns false when it speaks of a connection that failed.
    bool KeepPage()
    {
        Diary.Note("game " + (Index + 1) + ": in the game, on a page that is not known");
        try
        {
            using (Bitmap b = Grab(hwnd))
            {
                if (b == null) return true;
                b.Save(System.IO.Path.Combine(Config.Dir, "unknown page.png"));
                foreach (string s in HuntReader.WordsOn(b)) if (s.IndexOf("connect", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            }
        }
        catch (Exception) { }
        return true;
    }

    // Google can want to know which account, or a password. That is for the user.
    string Unknown { get { return pressed[Google] && FindWindows(BrowserPids()).Count > 1 ? "Google asks something in its own small window. Please look at it." : "It shows a page that is not known. Please look at it."; } }

    // trouble: what the user should know, or null when all is well.
    void SignedIn(string trouble)
    {
        signing = signWanted = glancing = false; openQuiet = false; if (trouble == null) Pictured = true;
        if (Running) { uint browser; Native.GetWindowThreadProcessId(hwnd, out browser); Front.Free(browser); }
        watchAt = DateTime.Now.AddSeconds(5);
        Diary.Note("game " + (Index + 1) + (trouble == null ? ": logged in" : ": not logged in: " + trouble));
        RefreshLook(); Place(); dash.SignDone(Index, trouble);
    }

    // The user takes over, or the game closes.
    void StopSigning()
    {
        if (!Signing) return;
        signing = signWanted = glancing = false; dash.SignDone(Index, null);
    }

    // ---- Watching for the end of a hunt ----
    // When one of a party leaves a hunt, all of them are back in town, so one open game tells it for its whole team. About once a
    // minute each open game is looked at. In view, a total XP that rises proves the hunt and nothing is disturbed. When that is not
    // seen, and for games out of sight, the window steps aside for a second or two, as for loading. Nothing goes to the overview.
    bool watching, looking, covered; DateTime watchAt = DateTime.MinValue, glanceAt = DateTime.MinValue; double? lastXp;

    bool InUse
    {
        get
        {
            double idle = Native.IdleSeconds(); IntPtr front = Native.GetForegroundWindow();
            uint mine, theirs; Native.GetWindowThreadProcessId(hwnd, out mine); Native.GetWindowThreadProcessId(front, out theirs);
            return idle < 60 && mine == theirs || idle < 10 && Visible && slot.RectangleToScreen(slot.ClientRectangle).Contains(Cursor.Position);
        }
    }

    void Watch()
    {
        DateTime now = DateTime.Now;
        if (!Running || Extra || Signing || loading || looking || closing || Live || now < watchAt || !dash.Watches || (now - openedAt).TotalSeconds < 8) return;
        if (Behind || Minimized || !shown) { Glance(); return; }
        looking = true; IntPtr game = hwnd; double zoom = Zoom;
        ThreadPool.QueueUserWorkItem(delegate
        {
            double? xp = null;
            try { using (Bitmap b = Grab(game)) xp = HuntReader.TotalXp(b, zoom); }
            catch (Exception) { } // window closed meanwhile
            try { dash.BeginInvoke((Action)delegate { looking = false; if (game == hwnd) SawXp(xp); }); }
            catch (InvalidOperationException) { } // dashboard closing
        });
    }

    DateTime roseAt = DateTime.MinValue, freshUntil = DateTime.MinValue;

    void SawXp(double? xp)
    {
        DateTime now = DateTime.Now;
        bool rising = xp != null && lastXp != null && xp > lastXp;
        if (rising || roseAt == DateTime.MinValue) roseAt = now;
        if (rising && !InTown) glanceAt = DateTime.MinValue; // it can be followed this way, so when it stops, that is news
        if (xp != null) lastXp = xp;
        watchAt = now.AddSeconds(20);
        // Proven by the total XP. Now and then its times are read again, for the alerts about hunting time and supplies.
        if (rising && !InTown && !NothingYet && now < freshUntil) return;
        // It can stand still for a moment, between two groups of monsters.
        bool still = !rising && (now - roseAt).TotalSeconds >= 38;
        if (InTown && rising || now >= glanceAt && (still || NothingYet || now >= freshUntil)) Glance();
    }
    void Glance()
    {
        if (loading || InUse || !dash.MayGlance) { watchAt = DateTime.Now.AddSeconds(5); return; }
        watching = true; covered = false; loading = glancing = true; loadGood = loadSome = false;
        if (shown && !Minimized) curtain = Grab(hwnd);
        loadAt = DateTime.Now; loadGrab = loadAt.AddMilliseconds(800);
        RefreshLook(); slot.Refresh(); Place();
    }

    void Watched(bool good)
    {
        DateTime now = DateTime.Now;
        if (!Running) return;
        // A window of the game over the hunt hides it; that says nothing about the hunt.
        if (!good && !covered) unseen++;
        bool hidden = Behind || Minimized || !shown;
        if (good) freshUntil = now.AddMinutes(20);
        watchAt = now.AddSeconds(hidden ? 60 : 20);
        glanceAt = now.AddMinutes(good && !InTown ? 5 : InTown ? 3 : unseen > 3 ? 5 : 1);
        if (hidden && !good && unseen > 3) watchAt = now.AddMinutes(5); // not logged in, for instance
    }

    // Nobody is looking at this game, so it does not draw.
    bool Resting { get { return !glancing && !(Away && dash.Warm && dash.WarmTeam == Index / 4 && !Minimized) && (Away || Minimized || dash.Covered || dash.WindowState == FormWindowState.Minimized || dash.PageOpen); } }
    public bool Live { get { return Behind && !Away && !Minimized && !glancing && !dash.PageOpen; } }
    public bool ShowsStill { get { return Behind && Minimized && Still != null; } }
    public double Zoom { get { return Acc.Scale / 70.0; } }
    public DateTime StillAt { get { return stillAt; } }
    // What was last read from this game's hunt panel, and when its hunting time runs out.
    public HuntSnapshot Hunt { get; private set; }
    public DateTime? EndsAt { get; private set; }
    public DateTime? SuppliesEndAt { get; private set; }
    public bool InTown { get; private set; } // resting, with StoredMinutes of hunting time when last seen
    public int? StoredMinutes { get; private set; }
    public DateTime? StoredAt { get; private set; }
    // When the next level comes at this pace, and which one it is; null when not read lately.
    public DateTime? LevelAt { get; private set; }
    public int? NextLevel { get; private set; }
    public int? Level { get; private set; }
    public int? LevelPercent { get; private set; }
    public double? Gold { get; private set; }
    public bool? Blessed { get; private set; }    // in this load; it can change in every hunt
    DateTime levelReadAt = DateTime.MinValue, percentReadAt = DateTime.MinValue;
    public DateTime? LevelReadAt { get { return LevelPercent == null ? (DateTime?)null : percentReadAt; } }
    DateTime lookedAt = DateTime.MinValue;  // last time a picture was read, whether or not a hunt was seen
    int unseen;                             // pictures in a row without a hunt
    bool readingNow;
    public bool HuntLost { get { return Hunt != null && unseen >= 2; } }
    // Width of the invisible resize border Windows puts around the game window. All pictures (see Grab) have it.
    public int Border { get; private set; }
    // What to add for the live window itself, when that has no frame.
    public int LiveShift { get; private set; }
    static Padding edge = new Padding(6, 0, 6, 6); // the same for all game windows; measured as soon as one is on the screen

    public string Status
    {
        get
        {
            if (!Running) return launching ? "Opening..." : "Not open";
            if (!Pictured) return Minimized ? "Minimized" : "Click Continue in the game";
            string what = InTown ? "In town" : HuntLost ? "No hunt in sight" : Hunt != null ? "Hunting" : "";
            return !Minimized ? what : what + (what == "" ? "Updated " : ", updated ") + Say.Age(stillAt, DateTime.Now);
        }
    }

    public Tile(Dashboard d, int index, ToolTip tips)
    {
        dash = d; Index = index;
        BackColor = Theme.Bar;
        header.Dock = DockStyle.Top; header.Height = d.S(32); header.BackColor = Theme.Bar;
        stripe.Dock = DockStyle.Left; stripe.Width = d.S(5);
        name.Dock = DockStyle.Fill; name.TextAlign = ContentAlignment.MiddleLeft;
        name.Font = new Font("Segoe UI Semibold", 10f); name.ForeColor = Theme.Text;
        name.Padding = new Padding(d.S(8), 0, 0, 0); name.AutoEllipsis = true; name.Cursor = Cursors.Hand;
        name.UseMnemonic = false;
        name.Click += delegate { dash.OpenSettings(Index); };
        tips.SetToolTip(name, "Click to change this account's name, colour, size and sound");
        buttons.Dock = DockStyle.Right; buttons.AutoSize = true; buttons.WrapContents = false;
        minimize = IconButton("\uE921", "Stop drawing this game to save CPU; the hunt continues", tips, delegate { SetMinimized(!Minimized); });
        focus = IconButton("\uE740", "Show this account large", tips, delegate { dash.ToggleFocus(Index); });
        openClose = IconButton("\uE8BB", "Open or close this account's window", tips, delegate { dash.LeaveLine(Index); if (Busy) CloseGame(); else OpenForUser(); });
        buttons.Controls.Add(minimize); buttons.Controls.Add(focus);
        buttons.Controls.Add(IconButton("\uE72C", "Close and reopen this window", tips, delegate { Restart(); }));
        buttons.Controls.Add(openClose);
        header.Controls.Add(name); header.Controls.Add(buttons); header.Controls.Add(stripe);

        slot.Dock = DockStyle.Fill; slot.BackColor = Theme.Back;
        slot.Click += delegate { if (Live) dash.ToggleFocus(Index); };
        tips.SetToolTip(slot, "Click to open this game large");
        slot.Paint += PaintStill;
        openBig = Theme.MakeButton("Open game", "Open this account's window", tips, delegate { OpenForUser(); });
        openBig.BackColor = Theme.Gold; openBig.ForeColor = Color.Black;
        openBig.Font = new Font("Segoe UI Semibold", 12f);
        hint.AutoSize = false; hint.TextAlign = ContentAlignment.MiddleCenter; hint.ForeColor = Theme.Text; hint.BackColor = Color.Transparent;
        hint.Font = new Font("Segoe UI", 9.5f);
        slot.Controls.Add(openBig); slot.Controls.Add(hint);
        slot.Resize += delegate { CenterHint(); };
        Controls.Add(slot); Controls.Add(header);
        RefreshLook();
    }

    // Small symbols from the font that Windows itself uses for its buttons.
    static readonly Font Symbols = new Font("Segoe MDL2 Assets", 9f);
    static Button IconButton(string symbol, string tip, ToolTip tips, EventHandler click)
    {
        Button b = Theme.MakeButton(symbol, tip, tips, click);
        b.Font = Symbols; b.BackColor = Theme.Bar; b.Margin = new Padding(1, 3, 1, 3); b.FlatAppearance.MouseOverBackColor = Theme.Btn;
        return b;
    }

    void PaintStill(object o, PaintEventArgs e)
    {
        if (glancing && curtain != null) { e.Graphics.DrawImage(curtain, slot.ClientRectangle, new Rectangle(Border, 0, curtain.Width - 2 * Border, curtain.Height - Border), GraphicsUnit.Pixel); return; }
        if (!Minimized && !ShowsStill || Still == null) return;
        if (ShowsStill)
        {
            Rectangle from = Parts.Scale(StillLow ? Parts.LowGame : Parts.Game, Zoom); from.X += Border;
            e.Graphics.DrawImage(Still, Parts.Fit(from.Size, slot.ClientRectangle, false), from, GraphicsUnit.Pixel);
        }
        using (var shade = new SolidBrush(Color.FromArgb(165, Theme.Back))) e.Graphics.FillRectangle(shade, slot.ClientRectangle);
    }

    void CenterHint()
    {
        openBig.Location = new Point((slot.Width - openBig.Width) / 2, slot.Height / 2 - openBig.Height);
        hint.SetBounds(0, slot.Height / 2 + dash.S(8), slot.Width, dash.S(44));
    }

    public void RefreshLook()
    {
        stripe.BackColor = Theme.Parse(Acc.Color);
        name.Text = Acc.Name + (dash.AllTeams ? "  \u00B7  " + dash.TeamName(Index / 4) : "") + (Acc.Muted ? "  (muted)" : "");
        openClose.Text = Busy ? "\uE8BB" : "\uE768";
        focus.Text = dash.Cfg.Layout == "Focus" && dash.Cfg.Focused == Index ? "\uE73F" : "\uE740";
        minimize.Visible = Running; minimize.Text = Minimized ? "\uE7B3" : "\uE921";
        openBig.Visible = !Busy || Minimized || Signing; openBig.Text = Signing ? "I will do it" : Minimized ? "Show game" : "Open game";
        hint.Visible = !Live && (!glancing || Minimized || Signing);
        hint.Text = Signing ? "Logging in..." : dash.InLine(Index) ? dash.WhyWaiting : glancing && !watching ? "Loading its numbers..." : launching ? "Opening Chrome..." : Minimized ? "Minimized to save CPU. " + (InTown ? "It is in town." : "The hunt continues.") : "This account keeps its own separate login.";
        slot.Cursor = Live ? Cursors.Hand : Cursors.Default;
        CenterHint(); slot.Invalidate();
    }

    // quiet: it opens out of sight and stays minimized, so that starting the dashboard costs little.
    public void Launch(bool quiet = false)
    {
        if (Busy) return;
        openQuiet = quiet;
        if (closing) { restarting = true; return; } // reopen once the old window has fully exited
        if (Adopt() || AdoptHidden()) return;
        if (dash.ChromePath == null) { if (quiet) Diary.Note("Chrome was not found"); else dash.Warn("Google Chrome was not found on this PC."); return; }
        try
        {
            Directory.CreateDirectory(ProfileDir);
            if (BrowserPids().Count == 0) { TurnOffTranslate(); SetEnergySaver(dash.Cfg.EnergySaver); }
            // All switches are ordinary Chrome options; each profile folder isolates one login. The
            // occluded-windows one keeps a live game drawing while its window waits behind the dashboard.
            // Chrome's normal power saving stays on for minimized games, which are really hidden.
            string url = dash.Cfg.Url;
#if PREVIEW
            url += "?g=" + (Index + 1);
#endif
            string args = "--app=\"" + url + "\" --user-data-dir=\"" + ProfileDir + "\"" +
                " --no-first-run --no-default-browser-check" +
                " --disable-backgrounding-occluded-windows" +
                " --hide-scrollbars" + // four side by side are just as high as the page: its bar came and went, over and over
                " --force-device-scale-factor=" + (Acc.Scale / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) +
                (Acc.Muted ? " --mute-audio" : "");
            Diary.Note("game " + (Index + 1) + ": starting Chrome");
            if (Away || quiet || dash.PageOpen) args += " --window-position=-6000,100"; // it opens behind your back, so not in front of you
            if (quiet) Front.Before();
            using (Process p = Process.Start(new ProcessStartInfo(dash.ChromePath, args) { UseShellExecute = false })) if (quiet) Front.Started((uint)p.Id);
            chromesAt = DateTime.MinValue;
            launching = true; launchedAt = DateTime.Now; Pictured = false;
        }
        catch (Exception ex) { if (quiet) Diary.Note("game " + (Index + 1) + ": Chrome did not start: " + ex.Message); else dash.Warn("Could not open Chrome: " + ex.Message); }
        RefreshLook();
    }

    bool openQuiet; DateTime openedAt = DateTime.MinValue;
    // It is only just coming up, out of sight.
    public bool StartsQuietly { get { return openQuiet && (launching || (DateTime.Now - openedAt).TotalSeconds < 2); } }

    // A window from before is taken over, out of sight, when the dashboard starts.
    public void TakeOver() { openQuiet = true; if (!Busy && !Adopt()) AdoptHidden(); }

    // Opens it, or brings it back into view when it is open.
    public void OpenForUser()
    {
        StopSigning(); openQuiet = Extra = false;
        if (Running) { uint browser; Native.GetWindowThreadProcessId(hwnd, out browser); Front.Free(browser); SetMinimized(false); } else Launch();
        RefreshLook();
    }

    // Its team is no longer on show: give memory back once that has settled.
    public void SendAway() { trimAt = DateTime.Now.AddSeconds(30); }

    // Chrome's "translate this page?" popup covers part of the game; switch it off in this profile only.
    void TurnOffTranslate()
    {
        try
        {
            string file = Path.Combine(ProfileDir, "Default", "Preferences");
            string json = File.Exists(file) ? File.ReadAllText(file) : "{}";
            if (!json.StartsWith("{") || json.Contains("\"translate\":{")) return;
            string rest = json.Substring(1);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "{\"translate\":{\"enabled\":false}" + (rest.StartsWith("}") ? "" : ",") + rest, new UTF8Encoding(false));
        }
        catch (IOException) { } // cosmetic only
    }

    // Chrome's own Energy Saver setting (0 off, 3 always on). "Local State" also holds the key that
    // protects the saved login, so keep a backup and swap the finished file in one step.
    void SetEnergySaver(bool on)
    {
        string file = Path.Combine(ProfileDir, "Local State"), want = "\"battery_saver_mode\":{\"state\":" + (on ? 3 : 0) + "}";
        try
        {
            string json = File.Exists(file) ? File.ReadAllText(file) : "{}";
            if (json.Contains(want) || !json.StartsWith("{") || !json.TrimEnd().EndsWith("}")) return;
            string changed = System.Text.RegularExpressions.Regex.Replace(json, "\"battery_saver_mode\":\\{[^{}]*\\}", want);
            if (changed == json)
            {
                const string group = "\"performance_tuning\":{";
                int at = json.IndexOf(group);
                if (at >= 0)
                {
                    string rest = json.Substring(at + group.Length);
                    changed = json.Substring(0, at + group.Length) + want + (rest.StartsWith("}") ? "" : ",") + rest;
                }
                else
                {
                    string rest = json.Substring(1);
                    changed = "{" + group + want + "}" + (rest.TrimStart().StartsWith("}") ? "" : ",") + rest;
                }
            }
            string tmp = file + ".new";
            File.WriteAllText(tmp, changed, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(tmp, file, file + ".dashboard-backup"); else File.Move(tmp, file);
        }
        catch (IOException) { } // only affects speed
        catch (UnauthorizedAccessException) { }
    }

    // The browser process is the one using this profile folder that is not a helper (--type=...).
    HashSet<uint> BrowserPids()
    {
        // Asking Windows is slow, and eight games ask at the same moment, so one answer serves them all.
        if ((DateTime.Now - chromesAt).TotalMilliseconds > 250) try
        {
            chromes = Programs.Chromes(); chromesAt = DateTime.Now;
        }
        catch (Exception ex) { Diary.Note("Windows did not say which programs run: " + ex.Message); chromesAt = DateTime.Now; } // the last answer will do
        var pids = new HashSet<uint>();
        foreach (var one in chromes)
        {
            int at = one.Value.IndexOf(ProfileDir, StringComparison.OrdinalIgnoreCase), end = at + ProfileDir.Length;
            if (at >= 0 && (end >= one.Value.Length || !char.IsDigit(one.Value[end]))) pids.Add(one.Key); // "account1" is also the start of "account10"
        }
        return pids;
    }
    static List<KeyValuePair<uint, string>> chromes = new List<KeyValuePair<uint, string>>(); static DateTime chromesAt = DateTime.MinValue;

    // Dock a window this profile already has open instead of opening a second one.
    bool Adopt()
    {
        var open = FindWindows(BrowserPids());
        if (open.Count == 0) return false;
        Diary.Note("game " + (Index + 1) + ": window taken over" + (open.Count > 1 ? ", but " + open.Count + " windows are open" : ""));
        hwnd = open[0]; owner = IntPtr.Zero; launching = false; Minimized = openQuiet; shown = true; openedAt = DateTime.Now;
        RefreshLook(); Place();
        return true;
    }

    // When the dashboard ended without closing its games, for example because the PC was too busy, the ones it was hiding
    // are still running, and hidden. Opening the game again would log that one out, so it is brought back instead.
    bool AdoptHidden()
    {
        var left = FindWindows(BrowserPids(), true);
        if (left.Count == 0) return false;
        Diary.Note("game " + (Index + 1) + ": found a hidden window from before" + (left.Count > 1 ? " (" + left.Count + " of them)" : ""));
        Native.ShowWindow(left[0], 8);
        return Adopt();
    }

    // withHidden: also hidden windows, but then only those of the game itself; Chrome has other hidden ones.
    static List<IntPtr> FindWindows(HashSet<uint> pids, bool withHidden = false)
    {
        var hits = new List<IntPtr>();
        if (pids.Count == 0) return hits;
        Native.EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (!pids.Contains(pid) || Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
            if (!Native.IsWindowVisible(h))
            {
                if (!withHidden) return true;
                var title = new StringBuilder(64); Native.GetWindowText(h, title, 64);
                if (!title.ToString().StartsWith("Harmonia Idle")) return true;
            }
            var cls = new StringBuilder(64); Native.GetClassName(h, cls, 64);
            Native.RECT r; Native.GetWindowRect(h, out r);
            if (cls.ToString() != "Chrome_WidgetWin_1" || r.R - r.L < 100) return true;
            hits.Add(h); return true;
        }, IntPtr.Zero);
        return hits;
    }

    // Called by the dashboard's timer.
    public void Tick()
    {
        if (hwnd != IntPtr.Zero && !Native.IsWindow(hwnd)) { Diary.Note("game " + (Index + 1) + ": its window is gone"); dash.LeaveLine(Index); Forget(); }
        LookForSecondWindow();
        if (closing)
        {
            if (CloseStep()) { closing = false; if (restarting) { restarting = false; Launch(openQuiet); } }
            else if ((DateTime.Now - closeStarted).TotalSeconds > 15)
            {
                // Chrome is probably asking the user something; never force it shut.
                closing = restarting = false; Adopt();
            }
            return;
        }
        if (launching && !Adopt() && (DateTime.Now - launchedAt).TotalSeconds > 30)
        {
            launching = false; RefreshLook();
            hint.Text = "Chrome did not open a window. Click Open game to try again.";
        }
        if (Signing) { SignStep(); if (signing) { Place(); return; } }
        if (loading) { LoadStep(); if (glancing) { Place(); return; } }
        FollowLevel(); ReleaseMemory(); Watch();
        if (Control.MouseButtons == MouseButtons.None) Place();
    }

    int windows = 1; DateTime countedAt = DateTime.MinValue;

    // The same account in two windows logs one of them out, so note it when that happens.
    void LookForSecondWindow()
    {
        if (hwnd == IntPtr.Zero || (DateTime.Now - countedAt).TotalSeconds < 5) return;
        countedAt = DateTime.Now;
        uint browser; Native.GetWindowThreadProcessId(hwnd, out browser);
        int now = 1 + FindWindows(new HashSet<uint> { browser }, true).FindAll(delegate(IntPtr h) { return h != hwnd; }).Count;
        if (now != windows) Diary.Note("game " + (Index + 1) + ": " + now + " window(s) open");
        windows = now;
    }

    void Forget()
    {
        picture.Hide(); StopSigning(); Extra = false;
        hwnd = owner = IntPtr.Zero; launching = Minimized = Pictured = glancing = false; shown = true; // a game that is being read ends that itself, in LoadStep
        unseen = noSupply = partly = 0; lastXp = null; watchAt = glanceAt = roseAt = freshUntil = DateTime.MinValue;
        if (Still != null) { Still.Dispose(); Still = null; }
        LevelPart = Rectangle.Empty; panels = null; glancing = false; Level = LevelPercent = null;
        Hunt = null; EndsAt = SuppliesEndAt = StoredAt = LevelAt = null; NextLevel = null; InTown = false; StoredMinutes = null; unseen = noSupply = 0; lookedAt = DateTime.MinValue;
        RefreshLook();
    }

    public void SetMinimized(bool on)
    {
        if (!Running || Minimized == on) return;
        if (on && Behind) TakeStill();
        Minimized = on; trimAt = on ? DateTime.Now.AddSeconds(5) : DateTime.MaxValue;
        RefreshLook(); dash.PlaceAll();
    }

    // Lets Windows take back the memory a minimized game is not actively using. It returns by itself when needed.
    void ReleaseMemory()
    {
        if (!Minimized && !Away || dash.Warm || DateTime.Now < trimAt) return;
        trimAt = DateTime.Now.AddMinutes(10);
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                foreach (uint browser in BrowserPids())
                {
                    var ids = new List<int> { (int)browser };
                    using (var q = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE Name='chrome.exe' AND ParentProcessId=" + browser))
                    using (var found = q.Get()) foreach (ManagementObject o in found) using (o) ids.Add((int)(uint)o["ProcessId"]);
                    foreach (int id in ids)
                        try { using (var p = Process.GetProcessById(id)) Native.EmptyWorkingSet(p.Handle); }
                        catch (Exception) { } // process ended or not accessible: nothing to release
                }
            }
            catch (Exception) { } // only about memory
        });
    }

    void TakeStill()
    {
        Bitmap b = Grab(hwnd);
        if (b == null) return;
        if (Still != null) Still.Dispose();
        Still = b; stillAt = DateTime.Now; if (!StillLow) { LevelPart = Parts.LevelText(b, LevelBar); panels = FindPanels(b, Zoom, Border, Panels[0].Top, OldHuntTop); }
        slot.Invalidate();
        ReadHunt((Bitmap)b.Clone());
    }

    // Reads the numbers from a picture on another thread. Takes over the picture and disposes it.
    void ReadHunt(Bitmap b)
    {
        if (readingNow || !HuntReader.Available) { b.Dispose(); return; }
        readingNow = true;
        IntPtr game = hwnd; double zoom = Zoom; int border = Border;
        ThreadPool.QueueUserWorkItem(delegate
        {
            HuntSnapshot found = null;
            try { using (b) found = HuntReader.Read(b, zoom, border); }
            catch (Exception) { } // unreadable picture: try again next time
            try { dash.BeginInvoke((Action)delegate { readingNow = false; if (found != null && game == hwnd) Seen(found); }); }
            catch (InvalidOperationException) { } // dashboard closing
        });
    }

    int noSupply; // readings in a row without a supply time
    int partly;   // readings in a row with the hunting time, but without the numbers of the hunt panel

    void Seen(HuntSnapshot found)
    {
        bool before = InTown; again = hurry; Learn(found);
        if (before != InTown && Minimized) RefreshLook(); // it says where the character is
    }

    bool again;                              // the numbers of this load are in the log already

    void Learn(HuntSnapshot found)
    {
        lookedAt = found.At;
        if (found.Gold != null) Gold = found.Gold;
        if (found.Blessed != null) Blessed = found.Blessed;
        if (loading && recording)
        {
            recorded = found.HandMinutes ?? (found.HandPart != null ? (int)Math.Round(found.HandPart.Value * HuntPlan.Max) : found.InTown ? found.TownMinutes : found.MinutesLeft);
            loadGood = recorded != null;
            if (!loadGood && found.InTown && character == Character.No) character = Character.Wanted;
        }
        else if (watching)
        {
            bool town = found.InTown || found.Report;
            if (town && !InTown) Diary.Note("game " + (Index + 1) + ": in town");
            loadGood |= town || found.MinutesLeft != null || found.Hunting; covered |= found.HandPart != null;
        }
        else if (loading)
        {
            loadSome |= found.Hunting || found.InTown || found.Report || found.MinutesLeft != null;
            if (found.Items != null) dash.SuppliesSeen(Index, found);
            bool rest = found.InTown ? found.TownMinutes != null : found.Report || found.XpHour != null && found.ProfitHour != null && found.TotalXp != null && found.Loot != null && found.MinutesLeft != null && found.Level != null;
            // A count is covered for a moment whenever something is used, so more looks are worth it, quickly one after the other.
            if (rest || hurry) { loadGood |= found.Items != null || found.Report || (DateTime.Now - loadAt).TotalSeconds > 14; hurry = !loadGood; }
        }
        if (found.HandPart != null) return; // the Character window covers the rest: nothing else is known
        // A game that opened out of sight and shows a hunt or the town needs no click on Continue any more.
        if ((Away || Minimized || watching || dash.PageOpen) && (found.Hunting || found.InTown || found.MinutesLeft != null)) Pictured = true;
        if (found.InTown)
        {
            noSupply = 0;
            // The hunt is over for certain. Its last numbers stay on show until the next one starts.
            InTown = true; unseen = 0; EndsAt = SuppliesEndAt = LevelAt = null; NextLevel = null;
            if (found.TownMinutes != null) { StoredMinutes = found.TownMinutes; StoredAt = found.At; }
            return;
        }
        if (found.Report)
        {
            // The game's report of the finished hunt covers the town. What was left of the hunting time is known.
            unseen = noSupply = 0;
            if (InTown) return;
            if (EndsAt != null) { StoredMinutes = Math.Max(0, (int)(EndsAt.Value - found.At).TotalMinutes); StoredAt = found.At; }
            InTown = true; EndsAt = SuppliesEndAt = LevelAt = null; NextLevel = null;
            return;
        }
        // The time badge alone also proves a hunt: the numbers are out of sight when that panel is scrolled.
        if (!found.Hunting && found.MinutesLeft == null) { if (!loading) unseen++; return; }
        unseen = 0; InTown = false; StoredMinutes = null; StoredAt = null;
        partly = found.Hunting ? 0 : partly + 1;
        // The log only gets what was really read just now: a value kept from before would look like a hunt standing still.
        if (Loading && !recording && !again) dash.HuntSeen(Index, found);
        if (Hunt != null)
        {
            // Keep the last known value for anything that could not be read this time.
            found.XpHour = found.XpHour ?? Hunt.XpHour; found.ProfitHour = found.ProfitHour ?? Hunt.ProfitHour;
            found.TotalXp = found.TotalXp ?? Hunt.TotalXp; found.Loot = found.Loot ?? Hunt.Loot;
            if (found.Place == null && !(found.TotalXp < Hunt.TotalXp)) found.Place = Hunt.Place; // still the same hunt
        }
        if (found.MinutesLeft != null) EndsAt = found.At.AddMinutes(found.MinutesLeft.Value + 0.5);
        if (found.Level != null || (found.At - percentReadAt).TotalMinutes > 2) { Level = found.Level ?? Level; LevelPercent = found.LevelPercent; percentReadAt = found.At; }
        if (found.LevelMinutes != null) { LevelAt = found.At.AddMinutes(found.LevelMinutes.Value + 0.5); NextLevel = found.NextLevel; levelReadAt = found.At; }
        else if ((found.At - levelReadAt).TotalMinutes > 2 || found.NextLevel != null && found.NextLevel != NextLevel) { LevelAt = null; NextLevel = null; }
        // No time can mean that nothing runs out soon, or that it was covered for a moment: believe it the third time.
        if (found.SupplyMinutes != null) { SuppliesEndAt = found.At.AddMinutes(Math.Max(0.5, found.SupplyMinutes.Value)); noSupply = 0; } // 0: under a minute
        else if (SuppliesEndAt != null && ++noSupply >= 3) { SuppliesEndAt = null; noSupply = 0; }
        Hunt = found;
    }
    Rectangle LevelBar { get { Rectangle r = Parts.Scale(Parts.LevelBar, Zoom); r.X += Border; return r; } }

    // The first picture is often taken while the window still changes size, so look again soon until something is known.
    public bool NothingYet { get { return Hunt == null && !InTown; } }

    // For a live game, looks every 10 seconds whether the level text has moved, without holding up the dashboard.
    void FollowLevel()
    {
        if (!Live || !shown || finding || (DateTime.Now - foundAt).TotalSeconds < (LevelPart.IsEmpty && !Low ? 2 : NothingYet ? 5 : 10)) return;
        finding = true; foundAt = DateTime.Now;
        IntPtr game = hwnd; Rectangle bar = LevelBar; double zoom = Zoom; int border = Border, supplies = Panels[0].Top, hunt = OldHuntTop;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Rectangle at = Rectangle.Empty;
            Bitmap picture = null; Parts.Spot[] spots = null;
            try { picture = Grab(game); if (picture != null && picture.Height >= 600 * zoom) { at = Parts.LevelText(picture, bar); spots = FindPanels(picture, zoom, border, supplies, hunt); } }
            catch (Exception) { } // window closed meanwhile
            try
            {
                dash.BeginInvoke((Action)delegate
                {
                    finding = false;
                    if (game != hwnd || !Live || !shown) { if (picture != null) picture.Dispose(); return; }
                    if (picture != null)
                    {
                        if ((DateTime.Now - lookedAt).TotalSeconds >= (NothingYet ? 4 : 20)) ReadHunt(picture); else picture.Dispose();
                    }
                    if (spots != null) panels = spots;
                    // Something may cover the text for a moment: give up only after three misses.
                    if (!at.IsEmpty) { LevelPart = at; missed = 0; } else if (++missed >= 3) LevelPart = Rectangle.Empty;
                });
            }
            catch (InvalidOperationException) { } // dashboard closing
        });
    }

    static Bitmap Grab(IntPtr h)
    {
        Native.RECT r;
        if (!Native.GetWindowRect(h, out r) || r.R - r.L < 200 || r.B - r.T < 200) return null;
        var b = new Bitmap(r.R - r.L, r.B - r.T);
        using (var g = Graphics.FromImage(b))
        {
            IntPtr dc = g.GetHdc();
            Native.PrintWindow(h, dc, 2);
            g.ReleaseHdc(dc);
        }
        if (!Native.Frameless(h, r)) return b;
        // Add the frame, so that everything is where it is in all other windows.
        var framed = new Bitmap(b.Width + 2 * Native.Frame, b.Height + Native.Frame);
        using (b) using (var g = Graphics.FromImage(framed)) { g.Clear(Color.FromArgb(222, 227, 234)); g.DrawImageUnscaled(b, Native.Frame, 0); }
        return framed;
    }
    // Windows always keeps an owned window above its owner and off the taskbar.
    void SetOwner(IntPtr to)
    {
        if (owner == to || hwnd == IntPtr.Zero) return;
        Native.SetWindowLongPtr(hwnd, Native.GWLP_HWNDPARENT, to);
        owner = to;
    }

    public void Place()
    {
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return;
        bool behind = Behind, down = dash.WindowState == FormWindowState.Minimized;
        // Windows hides owned windows together with the dashboard; the ones waiting behind it are hidden here.
        bool show = behind ? !Resting : !Minimized && !dash.Covered;
        if (!show && (!down || behind)) Reveal(false);
        // Never move or resize a hidden game: that makes Chrome start drawing again, unseen, at full cost.
        if (!show || down && !behind) { Pace(0); picture.Hide(); return; }
        if (shown && (Native.IsZoomed(hwnd) || Native.IsIconic(hwnd))) Native.ShowWindow(hwnd, 4);

        IntPtr to = behind ? dash.Parking : dash.Handle;
        if (owner != to)
        {
            SetOwner(to);
            if (behind) Native.SetWindowPos(hwnd, dash.Handle, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
            else Native.PutAbove(hwnd, dash.Handle);
        }
        else if (behind && Native.IsAbove(hwnd, dash.Handle))
            Native.SetWindowPos(hwnd, dash.Handle, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);

        Rectangle want = behind
            ? new Rectangle(down || glancing || Away || !Pictured ? new Point(-6000, 100) : dash.PointToScreen(new Point(0, dash.S(40))), Parts.Scale(new Rectangle(Point.Empty, Low ? Parts.LowWindow : Parts.Window), Zoom).Size)
            : slot.RectangleToScreen(slot.ClientRectangle);
        Native.RECT full, seen;
        if (!Native.GetWindowRect(hwnd, out full)) return;
        // Windows adds invisible resize borders; compensate so the visible edges fill the tile.
        if (Native.DwmGetWindowAttribute(hwnd, 9, out seen, 16) != 0) seen = full;
        // Outside the screen Windows says there are no such borders, although they are there: use the ones seen before.
        if (seen.L != full.L) edge = new Padding(seen.L - full.L, seen.T - full.T, full.R - seen.R, full.B - seen.B);
        else { seen.L = full.L + edge.Left; seen.T = full.T + edge.Top; seen.R = full.R - edge.Right; seen.B = full.B - edge.Bottom; }
        Border = seen.L - full.L;
        int x = want.X - (seen.L - full.L), y = want.Y - (seen.T - full.T);
        int w = want.Width + (seen.L - full.L) + (full.R - seen.R), h = want.Height + (seen.T - full.T) + (full.B - seen.B);
        // Without a frame it must be smaller by just that, or the page would get another size than the others.
        bool bare = Native.Frameless(hwnd, full);
        LiveShift = bare ? -Native.Frame : 0;
        if (bare) { x += Native.Frame; w -= 2 * Native.Frame; h -= Native.Frame; }
        if (full.L != x || full.T != y || full.R - full.L != w || full.B - full.T != h)
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | (shown ? Native.SWP_ASYNC : 0));

        Reveal(true); // only now that it is in place
        // The game you are using runs at full speed; the ones you only watch follow eco mode.
        bool inUse = !behind && (!Pictured && dash.Cfg.Layout != "All" || Native.GetForegroundWindow() == hwnd || dash.Cfg.Layout == "Focus" && dash.Cfg.Focused == Index);
        Pace(inUse || loading || signing || dash.Warm ? 0 : dash.Cfg.EcoFps);
        if (!Live || down) { picture.Hide(); return; }
        Rectangle from = Parts.Scale(Low ? Parts.LowGame : Parts.Game, Zoom); from.X += Border + LiveShift;
        Rectangle on = Parts.Fit(from.Size, dash.RectangleToClient(slot.RectangleToScreen(slot.ClientRectangle)), false);
        picture.Show(dash, hwnd, from, on);
    }

    void Pace(int fps)
    {
        uint browser; Native.GetWindowThreadProcessId(hwnd, out browser);
        FramePacer.Set(browser, fps);
    }

    void Reveal(bool on)
    {
        if (shown == on) return;
        if (!on)
        {
            // Hide it wide awake: a window hidden between two pictures might not notice that it was hidden.
            uint browser; Native.GetWindowThreadProcessId(hwnd, out browser);
            FramePacer.Release(browser);
        }
        shown = on; Native.ShowWindow(hwnd, on ? 8 : 0); // show without taking the keyboard, or hide
    }

    public void CloseGame()
    {
        Diary.Note("game " + (Index + 1) + ": closing");
        restarting = false; launching = false;
        // Release ownership first so Chrome shuts down normally and saves the login.
        if (hwnd != IntPtr.Zero && Native.IsWindow(hwnd))
        {
            uint browser; Native.GetWindowThreadProcessId(hwnd, out browser);
            FramePacer.Release(browser); // it must be awake to close
            // Without waiting for the game: a busy one must not hold up closing the others.
            if (!shown) { shown = true; Native.ShowWindowAsync(hwnd, 8); }
            SetOwner(IntPtr.Zero);
        }
        Forget();
        closing = true; closeStarted = DateTime.Now; closeAsked = DateTime.MinValue;
        CloseStep();
    }

    // Closes this profile's Chrome; call repeatedly. True once Chrome has exited. Starts with the message Windows
    // sends at sign-out: Chrome saves its data and exits without the "Leave app?" question the game page
    // otherwise triggers. If that has not worked after 5 seconds, falls back to a normal close.
    public bool CloseStep()
    {
        var pids = BrowserPids();
        if (pids.Count == 0) return true;
        if ((DateTime.Now - closeAsked).TotalSeconds >= 2)
        {
            closeAsked = DateTime.Now;
            bool polite = (DateTime.Now - closeStarted).TotalSeconds < 5;
            foreach (IntPtr h in FindWindows(pids, true))
                if (polite) Native.PostMessage(h, Native.WM_ENDSESSION, (IntPtr)1, (IntPtr)1);
                else Native.PostMessage(h, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
        return false;
    }

    public void Restart()
    {
        if (!Busy) { Launch(); return; }
        CloseGame(); restarting = true; openQuiet = false;
    }
}

class SettingsDialog : Form
{
    public SettingsDialog(Dashboard d, int selected)
    {
        Text = "Dashboard settings"; Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Theme.Bar; ForeColor = Theme.Text; Padding = new Padding(d.S(14));
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 5, Location = new Point(d.S(14), d.S(14)) };
        string[] heads = { "Account name", "Colour", "Game size", "Mute", "Logs in with" };
        for (int c = 0; c < heads.Length; c++) grid.Controls.Add(new Label { Text = heads[c], AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(4) }, c, 0);
        int which = selected / 4, first = which * 4; bool two = d.Cfg.TeamCount > 1;
        if (two) Text += ": " + d.TeamName(which);
        var names = new TextBox[4]; var colors = new Button[4]; var scales = new NumericUpDown[4]; var mutes = new CheckBox[4]; var logins = new ComboBox[4];
        for (int i = 0; i < 4; i++)
        {
            Account a = d.Cfg.Accounts[first + i];
            names[i] = new TextBox { Text = a.Name, Width = d.S(200), MaxLength = 40, Margin = new Padding(4), AccessibleName = "Name " + (i + 1) };
            Color col; try { col = ColorTranslator.FromHtml(a.Color); } catch (Exception) { col = Theme.Gold; }
            var cb = new Button { BackColor = col, FlatStyle = FlatStyle.Flat, Width = d.S(56), Height = names[i].Height, Margin = new Padding(4), AccessibleName = "Colour " + (i + 1) };
            cb.Click += delegate { using (var p = new ColorDialog { Color = cb.BackColor, FullOpen = true }) if (p.ShowDialog(this) == DialogResult.OK) cb.BackColor = p.Color; };
            colors[i] = cb;
            scales[i] = new NumericUpDown { Minimum = 40, Maximum = 150, Increment = 5, Value = Math.Max(40, Math.Min(150, a.Scale)), Width = d.S(70), Margin = new Padding(4), AccessibleName = "Size percent " + (i + 1) };
            mutes[i] = new CheckBox { Checked = a.Muted, AutoSize = true, Margin = new Padding(10, 8, 4, 4), AccessibleName = "Mute " + (i + 1) };
            logins[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = d.S(140), Margin = new Padding(4), AccessibleName = "Logs in with " + (i + 1) };
            logins[i].Items.Add("Saved password"); logins[i].Items.Add("Google"); logins[i].SelectedIndex = a.LoginWith == "Google" ? 1 : 0;
            grid.Controls.Add(names[i], 0, i + 1); grid.Controls.Add(colors[i], 1, i + 1);
            grid.Controls.Add(scales[i], 2, i + 1); grid.Controls.Add(mutes[i], 3, i + 1); grid.Controls.Add(logins[i], 4, i + 1);
        }
        var teamRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0), Visible = two };
        var team = new TextBox { Text = d.TeamName(which), Width = d.S(200), MaxLength = 14, Margin = new Padding(4), AccessibleName = "Team name" };
        teamRow.Controls.Add(team); teamRow.Controls.Add(new Label { Text = "name of this team", AutoSize = true, Margin = new Padding(2, 8, 4, 4) });
        var bedRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        var bed = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 2, Value = (decimal)Math.Max(0, Math.Min(100, d.Cfg.Planner.TeamBed[which])), DecimalPlaces = 0, Width = d.S(56), Margin = new Padding(4), AccessibleName = "Bed bonus percent" };
        bedRow.Controls.Add(bed); bedRow.Controls.Add(new Label { Text = "% faster rest in the beds of this team, for the planner (0 without beds)", AutoSize = true, Margin = new Padding(2, 8, 4, 4) });
        var countRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        var count = new NumericUpDown { Minimum = 1, Maximum = Limits.Teams, Value = d.Cfg.TeamCount, Width = d.S(56), Margin = new Padding(4), AccessibleName = "Number of teams" };
        countRow.Controls.Add(count); countRow.Controls.Add(new Label { Text = "teams of four games, each game with its own login", AutoSize = true, Margin = new Padding(2, 8, 4, 4) });
        var start = new CheckBox { Text = two ? "Open the first team when the dashboard starts, minimized" : "Open the games when the dashboard starts, minimized", Checked = d.Cfg.OpenOnStart, AutoSize = true, Margin = new Padding(4, 14, 4, 4) };
        var top = new CheckBox { Text = "Keep the dashboard on top of other programs", Checked = d.Cfg.AlwaysOnTop, AutoSize = true, Margin = new Padding(4) };
        var saver = new CheckBox { Text = "Energy saver: draw at 30 fps to use less CPU (reopens the games)", Checked = d.Cfg.EnergySaver, AutoSize = true, Margin = new Padding(4) };
        var alert = new CheckBox { Text = "Tell me when a hunt stops, or when its time or supplies are nearly out", Checked = d.Cfg.Alerts.On, AutoSize = true, Margin = new Padding(4) };
        var sound = new CheckBox { Text = "Play a sound with it", Checked = d.Cfg.Alerts.Sound, AutoSize = true, Margin = new Padding(24, 4, 4, 4) };
        var warnRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(20, 0, 0, 0) };
        var warn = new NumericUpDown { Minimum = 5, Maximum = 120, Increment = 5, Value = Math.Max(5, Math.Min(120, d.Cfg.Alerts.WarnMinutes)), Width = d.S(56), AccessibleName = "Minutes before" };
        warnRow.Controls.Add(warn);
        warnRow.Controls.Add(new Label { Text = "minutes before the hunting time runs out", AutoSize = true, Margin = new Padding(2, 6, 4, 4) });
        warnRow.Controls.Add(Theme.MakeButton("Show a test", "Shows a sample alert", null, delegate { d.TestAlert(); }));
        var supplyRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(20, 0, 0, 0) };
        var supply = new NumericUpDown { Minimum = 5, Maximum = 180, Increment = 5, Value = Math.Max(5, Math.Min(180, d.Cfg.Alerts.SupplyMinutes)), Width = d.S(56), AccessibleName = "Minutes before a supply runs out" };
        supplyRow.Controls.Add(supply);
        supplyRow.Controls.Add(new Label { Text = "minutes before a supply runs out", AutoSize = true, Margin = new Padding(2, 6, 4, 4) });
        var remind = new CheckBox { Text = "Remind me to send them out when they are fully rested", Checked = d.Cfg.Alerts.Remind, AutoSize = true, Margin = new Padding(24, 4, 4, 4) };
        var note = new Label { Text = "Game size is in percent. Size and mute changes reopen that game window.", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(4, 8, 4, 8) };
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var save = Theme.MakeButton("Save", "Save settings", null, delegate
        {
            for (int i = 0; i < 4; i++)
            {
                Account a = d.Cfg.Accounts[first + i];
                bool reopen = d.Cfg.EnergySaver != saver.Checked || a.Scale != (int)scales[i].Value || a.Muted != mutes[i].Checked;
                a.Name = names[i].Text.Trim().Length > 0 ? names[i].Text.Trim() : "Account " + (first + i + 1);
                a.Color = ColorTranslator.ToHtml(Color.FromArgb(colors[i].BackColor.ToArgb()));
                a.Scale = (int)scales[i].Value; a.Muted = mutes[i].Checked; a.LoginWith = logins[i].SelectedIndex == 1 ? "Google" : "Password";
                Tile t = d.Tiles[first + i];
                if (reopen && t.Busy) t.Restart();
            }
            string called = team.Text.Trim();
            if (called != "") { if (which == 0) d.Cfg.Team1Name = called; else if (which == 1) d.Cfg.Team2Name = called; else d.Cfg.Team3Name = called; }
            d.Cfg.Planner.TeamBed[which] = (double)bed.Value;
            WantsTeams = (int)count.Value;
            d.Cfg.Alerts.On = alert.Checked; d.Cfg.Alerts.Sound = sound.Checked; d.Cfg.Alerts.WarnMinutes = (int)warn.Value; d.Cfg.Alerts.SupplyMinutes = (int)supply.Value; d.Cfg.Alerts.Remind = remind.Checked;
            d.Cfg.EnergySaver = saver.Checked; d.Cfg.OpenOnStart = start.Checked; d.Cfg.AlwaysOnTop = top.Checked;
            DialogResult = DialogResult.OK;
        });
        save.BackColor = Theme.Gold; save.ForeColor = Color.Black;
        var cancel = Theme.MakeButton("Cancel", "Discard changes", null, delegate { DialogResult = DialogResult.Cancel; });
        row.Controls.Add(save); row.Controls.Add(cancel);
        Control[] wide = { teamRow, bedRow, countRow, start, top, saver, alert, sound, warnRow, supplyRow, remind, note, row };
        for (int i = 0; i < wide.Length; i++) { grid.Controls.Add(wide[i], 0, 5 + i); grid.SetColumnSpan(wide[i], 5); }
        Controls.Add(grid);
        AcceptButton = save; CancelButton = cancel;
        Shown += delegate { names[selected % 4].Focus(); names[selected % 4].SelectAll(); };
    }

    public int WantsTeams;                   // how many teams were chosen
}

class Dashboard : Form
{
    public readonly Config Cfg = Config.Load();
    public readonly Tile[] Tiles = new Tile[Limits.Games];
    // The games on show: the four of one team, or the open ones of all teams.
    public Tile[] Here
    {
        get
        {
            if (AllTeams) return Array.ConvertAll(together, delegate(int i) { return Tiles[i]; });
            var four = new Tile[4]; Array.Copy(Tiles, Cfg.Team * 4, four, 0, 4); return four;
        }
    }
    // After "All teams" was chosen, the pages and the large view also go by all teams, until a team or another view is chosen.
    public bool AllTeams { get { return Cfg.LastLayout == "All"; } }
    public bool OnShow(int index) { return AllTeams ? Array.IndexOf(together, index) >= 0 : index / 4 == Cfg.Team; }
    int[] together = new int[0];
    readonly int[] lastOpen = { 0, 4, 8 };   // a team without an open game keeps the place of its last one, to open it again

    // The games a button for all of them means: in "All teams" also those that are open out of sight.
    Tile[] Meant { get { return AllTeams ? Array.FindAll(Used.ToArray(), delegate(Tile t) { return t.Busy || OnShow(t.Index); }) : Here; } }

    // Finds the games for "All teams". Returns whether they are others than before.
    bool Gather()
    {
        var now = new List<int>();
        for (int team = 0; team < Cfg.TeamCount; team++)
        {
            // One for each team: the first that is open. The others stay open, out of sight, and are there in the view of their team.
            for (int i = team * 4 + 3; i >= team * 4; i--) if ((Tiles[i].Busy || Tiles[i].Reopening) && !Tiles[i].Extra) lastOpen[team] = i;
            now.Add(lastOpen[team]);
        }
        bool same = now.Count == together.Length;
        for (int i = 0; same && i < together.Length; i++) same = now[i] == together[i];
        if (!same) together = now.ToArray();
        return !same;
    }
    public string TeamName(int team) { return team == 0 ? Cfg.Team1Name : team == 1 ? Cfg.Team2Name : Cfg.Team3Name; }
    string[] TeamNames { get { var all = new string[Cfg.TeamCount]; for (int i = 0; i < all.Length; i++) all[i] = TeamName(i); return all; } }
    readonly TeamSwitch teams;
    readonly Queue<int> toOpen = new Queue<int>(); // games to open, one at a time
    Curtain curtain;
    // For this moment another team is awake, to be drawn before it is shown.
    DateTime warmSince = DateTime.MinValue, warmUntil = DateTime.MinValue;
    public int WarmTeam { get; private set; }
    public bool Warm { get { return DateTime.Now < warmUntil; } }
    public readonly string ChromePath = FindChrome();
    readonly Panel area = new Panel();
    readonly Reminder reminder = new Reminder();
    int trendVersion = -1; DateTime trendAt = DateTime.MinValue;
    readonly HuntLog log = HuntLog.Load(Config.Dir);
    readonly SupplyLog supplies = SupplyLog.Load(Config.Dir);
    readonly TotalsBar totals;
    readonly OverviewPage overview;
    readonly PlannerPage planner;
    readonly AlertCenter alerts;
    readonly WidgetWindow widget;
    readonly ShopWidget shopWidget;
    readonly DamageBook damage = DamageBook.Load(Config.Dir); readonly HuntStatsPage stats; readonly HuntStatsWidget statsWidget;
    Button more, updateButton, minimizeButton;
    readonly ShoppingPage shopping;
    readonly PlacesPage places; readonly ReportBook reports = ReportBook.Load(Config.Dir); ReportsWindow reportsWindow;
    readonly SummaryPage summary;
    DateTime presentedAt = DateTime.MinValue;
    // A page of numbers fills the window instead of the games, which then rest.
    public bool PageOpen { get { return Cfg.Layout == "Overview" || Cfg.Layout == "Planner" || Cfg.Layout == "Shopping" || Cfg.Layout == "Places" || Cfg.Layout == "Summary" || Cfg.Layout == "Stats"; } }
    // Never shown. Owns the games waiting behind the dashboard, which keeps them off the taskbar.
    readonly Form parking = new Form { ShowInTaskbar = false };
    public IntPtr Parking { get { return parking.Handle; } }
    readonly Dictionary<string, Button> layoutButtons = new Dictionary<string, Button>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly float dpi;

    public int S(int px) { return (int)Math.Round(px * dpi); }

    static string FindChrome()
    {
        foreach (var f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
        {
            string p = Path.Combine(Environment.GetFolderPath(f), @"Google\Chrome\Application\chrome.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public Dashboard()
    {
        Reading.Hourly = true; // readings are far apart: only when the user asks for them
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
        Text = "Harmonia Dashboard"; BackColor = Theme.Back; ForeColor = Theme.Text;
        MinimumSize = new Size(S(900), S(600)); Size = new Size(S(1400), S(850));
        StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized;
        TopMost = Cfg.AlwaysOnTop;

        var tips = new ToolTip();
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(40), BackColor = Theme.Bar, WrapContents = false, Padding = new Padding(S(6), S(2), 0, 0) };
        teams = new TeamSwitch(S); teams.Chosen += SwitchTeam; teams.Near += delegate(int team) { WarmUp(team, 5); };
        tips.SetToolTip(teams, "Change teams (Ctrl+1, Ctrl+2, Ctrl+3). The others keep hunting.");
        bar.Controls.Add(teams);
        loadButton = Theme.MakeButton(LoadText, "Reads the open games on show once and puts their numbers in the overview, and the damage of those that are hunting in the hunt stats. Nothing is read by itself.", tips, delegate { LoadTeam(); });
        loadButton.ForeColor = Theme.Gold; loadButton.AutoSize = false; loadButton.Size = new Size(S(172), S(26)); loadButton.Margin = new Padding(3, 3, S(6), 3); bar.Controls.Add(loadButton);
        updateButton = Theme.MakeButton("Update", "Opens and logs in the closed games of this team one by one, loads the numbers and hunt stats of all four, and closes again what it opened. Click again to stop.", tips, delegate { ToggleUpdate(); });
        updateButton.ForeColor = Theme.Gold; updateButton.AutoSize = false; updateButton.Size = new Size(S(172), S(26)); updateButton.Margin = new Padding(0, 3, S(15), 3); bar.Controls.Add(updateButton);
        AddLayout(bar, tips, "Grid", "2 x 2", "The four games of one team");
        AddLayout(bar, tips, "Focus", "1 large + 3", "One large window, three small ones");
        AddLayout(bar, tips, "All", "All teams", "The open games of all teams side by side");
        AddLayout(bar, tips, "Overview", "Overview", "All numbers, graphs and past hunts; the games rest meanwhile");
        AddLayout(bar, tips, "Stats", "Hunt stats", "Damage per second of each character, and which spells, runes and weapons it comes from");
        AddLayout(bar, tips, "Planner", "Planner", "Hunting time left, and when it is back at 4, 6 and 8 hours in bed");
        AddLayout(bar, tips, "Places", "Places", "Where each team hunted, with XP and profit per hour to compare");
        AddLayout(bar, tips, "Summary", "Summary", "Profit, XP and levels of each team, per day and per week");
        AddLayout(bar, tips, "Shopping", "Shopping", "A small window with what each character has to buy for 8 hours, and about what it costs");
        bar.Controls.Add(new Label { Width = S(18), Height = 1 });
        minimizeButton = Theme.MakeButton("Minimize all", "Stop drawing the games on show to save CPU, or draw them again. The hunts continue.", tips, delegate { bool hide = !AllMinimized; foreach (var t in Here) t.SetMinimized(hide); ShowMinimize(); });
        bar.Controls.Add(minimizeButton);
        bar.Controls.Add(Theme.MakeButton("Open all", "Open the games on show and log them in, one after the other", tips, delegate { OpenAll(); }));
        bar.Controls.Add(Theme.MakeButton("Close all", "Close the games of this team, or all open games in All teams; logins are kept", tips, delegate { ClearLine(); toUpdate.Clear(); foreach (var t in Meant) t.CloseGame(); }));
        more = Theme.MakeButton("More", "Settings, drawing speed, the small number window, and links to the wiki and highscores", tips, delegate { MoreMenu(); });
        bar.Controls.Add(more);
        // In a small window the buttons go on in a second row, so that every page stays within reach.
        bar.SizeChanged += delegate
        {
            int need = bar.Padding.Horizontal; foreach (Control c in bar.Controls) need += c.Width + c.Margin.Horizontal;
            bool two = need > bar.ClientSize.Width; if (bar.WrapContents == two && bar.Height == S(two ? 76 : 40)) return;
            bar.WrapContents = two; bar.Height = S(two ? 76 : 40);
        };

        area.Dock = DockStyle.Fill;
        for (int i = 0; i < Tiles.Length; i++) { Tiles[i] = new Tile(this, i, tips); area.Controls.Add(Tiles[i]); }
        ReadLoaded(); MendResets();
        overview = new OverviewPage(log, supplies, S, Cfg.Planner) { Visible = false }; planner = new PlannerPage(Cfg.Planner, S) { Visible = false };
        shopping = new ShoppingPage(supplies, log, S) { OwnTime = Cfg.ShoppingOwnTime, Visible = false, Doing = Doing };
        shopping.CharacterClicked += delegate(int i) { WantUpdate(new[] { Tiles[i] }); }; shopping.TeamClicked += delegate(int team) { WantUpdate(TeamTiles(team)); };
        area.Controls.Add(overview); area.Controls.Add(planner); area.Controls.Add(shopping);
        places = new PlacesPage(log, S) { Visible = false }; area.Controls.Add(places);
        summary = new SummaryPage(log, S) { Visible = false, Filter = Cfg.SummaryFilter }; area.Controls.Add(summary);
        summary.FilterChanged += delegate { Cfg.SummaryFilter = summary.Filter; Cfg.Save(); presentedAt = DateTime.MinValue; };
        var known = new List<string>(); foreach (var r in log.Runs) if (!string.IsNullOrEmpty(r.Place) && !known.Contains(r.Place)) known.Add(r.Place);
        HuntReader.KnowPlaces(known);        // before the first reading
        supplies.PlaceOf = PlaceOf; supplies.HuntOf = log.RunAt; shopping.PlaceChanged += delegate { Cfg.ShoppingOwnTime = shopping.OwnTime; Cfg.Save(); presentedAt = DateTime.MinValue; PresentNumbers(); };
        stats = new HuntStatsPage(damage, delegate { return Cfg.Accounts.ToArray(); }, S) { Visible = false }; area.Controls.Add(stats); stats.LoadPressed += LoadStats; stats.PinPressed += ToggleStats;
        places.SaveReport += AskReport; places.OpenReports += delegate { ShowReports(null); };
        places.ShopFor += delegate(int team, string place) { shopping.Choose(team, place); shopping.UseOwnTime(false); ShowShopping(team); };
        places.AtHome = delegate(int team) { CharacterView[] all = Views(); return new Party(team, LoadedViews(all), all, null, DateTime.Now).InTown; };
        overview.GameClicked += ShowGame; planner.RecordPressed += RecordTeam; planner.Noted += delegate { Cfg.Save(); presentedAt = DateTime.MinValue; PresentNumbers(); };
        planner.CharacterClicked += delegate(int i) { WantUpdate(new[] { Tiles[i] }); }; planner.TeamClicked += delegate(int team) { WantUpdate(TeamTiles(team)); }; planner.Doing = Doing;
        totals = new TotalsBar(S) { Dock = DockStyle.Bottom, Height = S(46) };
        alerts = new AlertCenter(Cfg.Alerts, S) { TeamName = delegate(int i) { return Cfg.TeamCount > 1 ? TeamName(i / 4) : null; }, Because = WhyOver }; alerts.GameClicked += delegate(int i) { ShowGame(OpenOne(i)); };
#if PREVIEW
        StartPosition = FormStartPosition.Manual; WindowState = FormWindowState.Normal; Location = new Point(-5000, 0); Size = new Size(1936, 1048);
        alerts.Area = delegate { return new Rectangle(-5000, 0, 1920, 1040); };
#endif
        widget = new WidgetWindow(S) { SavedPlace = ReadPlace(Cfg.WidgetPlace) };
        widget.OpenDashboard += ComeForward; widget.GameClicked += ShowGame;
        widget.VisibleChanged += delegate { if (!closing) { Cfg.ShowWidget = widget.Visible; LightButtons(); } };
        shopWidget = new ShopWidget(shopping, S) { SavedPlace = ReadPlace(Cfg.ShoppingPlace) };
        shopWidget.OpenList += delegate { ComeForward(); SetLayout("Shopping"); presentedAt = DateTime.MinValue; };
        shopWidget.VisibleChanged += delegate { if (!closing) { Cfg.ShowShopping = shopWidget.Visible; shopping.Invalidate(); LightButtons(); } };
        shopping.Pinned = delegate { return shopWidget.Visible; }; shopping.PinClicked += ToggleShopping;
        statsWidget = new HuntStatsWidget(damage, delegate { return Cfg.Accounts.ToArray(); }, S) { SavedPlace = ReadPlace(Cfg.StatsPlace) };
        statsWidget.OpenPage += delegate { ComeForward(); SetLayout("Stats"); }; statsWidget.LoadPressed += LoadStats; stats.Pinned = delegate { return statsWidget.Visible; };
        statsWidget.VisibleChanged += delegate { if (!closing) { Cfg.ShowStats = statsWidget.Visible; stats.Invalidate(); } };
        area.Resize += delegate { Arrange(); };
        Controls.Add(area); Controls.Add(totals); Controls.Add(bar);

        Move += delegate { PlaceAll(); };
        timer.Interval = 400;
        timer.Tick += delegate { LookIfCovered(); OpenNext(); UpdateStep(); if (AllTeams && Gather()) Arrange(); Front.Tick(Array.Exists(Tiles, delegate(Tile t) { return t.StartsQuietly; })); foreach (var t in Tiles) t.Tick(); TryPresent(); };
        Shown += delegate
        {
            Arrange(); timer.Start();
            foreach (var t in Used) t.TakeOver();
            // Games still open from before are kept as they are, and then no others are opened by themselves.
            if (!Reopen() && Cfg.OpenOnStart && !Array.Exists(Tiles, delegate(Tile t) { return t.Running; })) foreach (var t in Here) t.Launch(true);
            if (Cfg.ShowWidget) widget.Show();
            if (Cfg.ShowShopping) ToggleShopping();
            if (Cfg.ShowStats) ToggleStats();
            LightButtons();
        };
        FormClosing += delegate(object o, FormClosingEventArgs e)
        {
            closing = true; timer.Stop(); if (curtain != null) curtain.Finish();
            Rectangle? shop = shopWidget.SavedPlace;
            if (shop != null) Cfg.ShoppingPlace = shop.Value.X + "," + shop.Value.Y + "," + shop.Value.Width + "," + shop.Value.Height;
            Rectangle? spot = statsWidget.SavedPlace;
            if (spot != null) Cfg.StatsPlace = spot.Value.X + "," + spot.Value.Y + "," + spot.Value.Width + "," + spot.Value.Height;
            Rectangle? place = widget.SavedPlace;
            if (place != null) Cfg.WidgetPlace = place.Value.X + "," + place.Value.Y + "," + place.Value.Width + "," + place.Value.Height;
            CloseAnyway();
            alerts.Dispose(); widget.Close(); shopWidget.Close(); statsWidget.Close();
            Cfg.Save(); log.Save(); FramePacer.ReleaseAll();
            foreach (var t in Used) t.CloseGame();
            if (e.CloseReason == CloseReason.WindowsShutDown) return;
            // Wait for Chrome to finish writing the logins to disk.
            Hide();
            var until = DateTime.Now.AddSeconds(10);
            bool done = false;
            while (!done && DateTime.Now < until)
            {
                done = true;
                foreach (var t in Used) if (!t.CloseStep()) done = false;
                if (!done) Thread.Sleep(300);
            }
        };
    }

    // Should closing ever get stuck, the games are told to close all the same and the program ends. Otherwise they would
    // be left running where nobody sees them.
    void CloseAnyway()
    {
        var games = new List<IntPtr>();
        foreach (var t in Tiles) if (t.Window != IntPtr.Zero) games.Add(t.Window);
        var guard = new Thread(delegate()
        {
            Thread.Sleep(15000);
            Diary.Note("closing got stuck, ending anyway");
            FramePacer.ReleaseAll();
            foreach (IntPtr h in games) if (Native.IsWindow(h)) Native.PostMessage(h, Native.WM_ENDSESSION, (IntPtr)1, (IntPtr)1);
            Thread.Sleep(3000);
            Environment.Exit(1);
        });
        guard.IsBackground = true; guard.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1; Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); // dark title bar
    }

    void AddLayout(Control bar, ToolTip tips, string key, string text, string tip)
    {
        var b = Theme.MakeButton(text, tip, tips, delegate
        {
            // The shopping list comes in its small window; the large page is behind "Open list" in there.
            if (key == "Shopping") { ToggleShopping(); return; }
            if (key == "Stats" && Cfg.Layout != "Stats") stats.Choose(Cfg.Team);
            SetLayout(key);
            if (key == "All") foreach (var t in Here) if (t.Running && t.Minimized) t.OpenForUser(); // you want to see them all
        });
        layoutButtons[key] = b; bar.Controls.Add(b);
    }

    // Where a character hunted at that moment: the hunt in the log that was going on then.
    string PlaceOf(int index, DateTime at)
    {
        string place = null; double nearest = 10;
        foreach (var r in log.Runs)
        {
            if (r.Index != index) continue;
            double off = at < r.Start ? (r.Start - at).TotalMinutes : at > r.End ? (at - r.End).TotalMinutes : 0;
            if (off >= nearest) continue; string name = log.PlaceFor(r); if (!string.IsNullOrEmpty(name)) { nearest = off; place = name; }
        }
        return place;
    }

    void SetLayout(string key)
    {
        bool all = AllTeams;
        if (key == "All" && !all) Cfg.TeamLayout = Cfg.LastLayout;
        Cfg.Layout = key; if (key != "Focus" && !PageOpen) Cfg.LastLayout = key;
        trendVersion = -1; trendAt = DateTime.MinValue;
        Cfg.Save(); Arrange();
        if (all != AllTeams) foreach (var t in Tiles) if (t.Away) t.SendAway();
    }

    // ---- Teams ----

    // The tiles that can have a game.
    List<Tile> Used { get { return new List<Tile>(Tiles).GetRange(0, Cfg.TeamCount * 4); } }

    // Opens waiting games one after the other, because four at once would hold up the games being played.
    void OpenNext()
    {
        if (toOpen.Count == 0 || ReadingGames || DateTime.Now < openAt || DateTime.Now < pauseUntil) return;
        if (pauseUntil != DateTime.MinValue) { pauseUntil = DateTime.MinValue; foreach (var t in Tiles) t.RefreshLook(); }
        foreach (var t in Tiles) if (t.Launching || t.Signing) return;
        int next = toOpen.Dequeue();
        if (next < Cfg.TeamCount * 4) Tiles[next].OpenAndSignIn();
    }

    DateTime openAt = DateTime.MinValue; int notIn;       // when the next one may open; how many in a row did not get in

    public bool InLine(int index) { return toOpen.Contains(index); }
    void ClearLine() { toOpen.Clear(); waited.Clear(); pauseUntil = DateTime.MinValue; foreach (var t in Tiles) t.RefreshLook(); }

    // The game refuses more logins for a while. Then the whole line waits, and that game is tried once more; when it is refused
    // again, it is up to the user. Trying on and on would only make the pause longer.
#if PREVIEW
    const int LoginLimitPause = 8;
#else
    const int LoginLimitPause = 120;         // seconds; the game asks for one minute
#endif
    DateTime pauseUntil = DateTime.MinValue; readonly HashSet<int> waited = new HashSet<int>();
    bool Pausing { get { return toOpen.Count > 0 && DateTime.Now < pauseUntil; } }
    public string WhyWaiting { get { return Pausing ? "The game allows no more logins just now.\nIt goes on by itself at " + pauseUntil.ToString("HH:mm:ss") + "." : "Waiting for its turn..."; } }

    // The user closes or opens a game in the line by hand.
    public void LeaveLine(int index)
    {
        if (!toOpen.Contains(index)) return;
        var rest = toOpen.ToArray(); toOpen.Clear(); foreach (int i in rest) if (i != index) toOpen.Enqueue(i);
        waited.Remove(index);
    }

    public void SignRefused(int index)
    {
        if (!waited.Add(index))
        {
            bool more = toOpen.Count > 0; toUpdate.Clear(); ClearLine();
            Diary.Note("game " + (index + 1) + ": not logged in: refused again after the pause");
            SignDone(index, "The game still says \"Too many login attempts\", also after a pause." + (more ? " The other games were not opened." : "") + " Please wait some minutes, and then try again.");
            return;
        }
        pauseUntil = DateTime.Now.AddSeconds(LoginLimitPause);
        var rest = toOpen.ToArray(); toOpen.Clear(); toOpen.Enqueue(index); foreach (int i in rest) if (i != index) toOpen.Enqueue(i);
        Diary.Note("logging in goes on at " + pauseUntil.ToString("HH:mm:ss"));
        foreach (var t in Tiles) t.RefreshLook();
        if (waited.Count == 1) alerts.Tell(new List<AlertNews> { new AlertNews { Index = index, Name = Cfg.Accounts[index].Name + " has to wait", Color = Theme.Parse(Cfg.Accounts[index].Color), Text = "The game says \"Too many login attempts\". It is tried once more at " + pauseUntil.ToString("HH:mm") + ", by itself." } });
    }

    // After an update of the dashboard, the games that were open before are opened and logged in again, one by one. The update leaves
    // their numbers (1 to 12) in this file; it counts once, and only for some minutes.
    bool Reopen()
    {
        string file = System.IO.Path.Combine(Config.Dir, "reopen.txt");
        try
        {
            if (!System.IO.File.Exists(file)) return false;
            bool fresh = (DateTime.Now - System.IO.File.GetLastWriteTime(file)).TotalMinutes < 15; string text = System.IO.File.ReadAllText(file); System.IO.File.Delete(file);
            if (!fresh) return false;
            notIn = 0;
            foreach (string s in text.Split(new[] { ' ', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int game; if (!int.TryParse(s, out game) || game < 1 || game > Cfg.TeamCount * 4) continue;
                Tile t = Tiles[game - 1]; if (!t.Running && !toOpen.Contains(t.Index)) { t.Extra = false; toOpen.Enqueue(t.Index); }
            }
            Diary.Note("opening again after the update: " + text.Trim());
            return true;
        }
        catch (Exception ex) { Diary.Note("the games could not be opened again: " + ex.Message); return false; }
    }

    // Those that are in the game already are only shown.
    void OpenAll()
    {
        notIn = 0;
        foreach (var t in Here) t.Extra = false;     // asked for by the user, so they stay open
        foreach (var t in Here)
#if TRIAL
            if (t.Index % 4 == 1) // a test with one game of each team
#endif
            if (t.InGame) t.OpenForUser(); else if (!t.Signing && !toOpen.Contains(t.Index)) toOpen.Enqueue(t.Index);
        foreach (var t in Here) t.RefreshLook();
    }

    // Called by each game when it is in, or when it needs the user.
    public void SignDone(int index, string trouble)
    {
        openAt = DateTime.Now.AddSeconds(2);
        if (!toOpen.Contains(index)) waited.Remove(index);
        if (trouble == null) { notIn = 0; return; }
        Tiles[index].Extra = false;          // it stays open, because it needs the user
        // The game may be refusing logins, or be down: more of them would not help.
        bool stop = ++notIn >= 2 && toOpen.Count > 0;
        if (notIn >= 2) toUpdate.Clear();
        if (stop) ClearLine();
        alerts.Tell(new List<AlertNews> { new AlertNews { Index = index, Name = Cfg.Accounts[index].Name + " is not logged in", Color = Theme.Parse(Cfg.Accounts[index].Color), Text = trouble + (stop ? " The other games were not opened, because two in a row did not get in." : "") } });
    }

    // Wakes another team for some seconds, so that its games are already drawn when they come on show.
    void WarmUp(int team, double seconds)
    {
        if (Covered) return;
        if (!Warm || WarmTeam != team) warmSince = DateTime.Now;
        WarmTeam = team; warmUntil = DateTime.Now.AddSeconds(seconds);
        foreach (var t in Tiles) if (t.Away) t.Place();
    }

    public void SwitchTeam(int to)
    {
        if (to == Cfg.Team && !AllTeams || closing || to >= Limits.Teams) return;
        if (to >= Cfg.TeamCount && !AddTeam(to + 1)) return;
        if (curtain != null) curtain.Finish();
        Rectangle at = area.RectangleToScreen(area.ClientRectangle);
        bool cover = WindowState != FormWindowState.Minimized && !Covered && at.Width > 100 && at.Height > 100, drawn = false;
        if (cover)
        {
            Bitmap shot = Picture(at);
            curtain = new Curtain(shot, at, to > Cfg.Team, S(70));
            curtain.FormClosed += delegate(object o, FormClosedEventArgs e) { if (curtain == o) curtain = null; };
            curtain.Show(this); curtain.Update();
        }
        WarmUp(to, 2);
        if (AllTeams) { Cfg.LastLayout = Cfg.TeamLayout; if (Cfg.Layout == "All") Cfg.Layout = Cfg.TeamLayout; }
        Cfg.Team = to; Cfg.Focused = to * 4 + Cfg.Focused % 4;
        // Closed games stay closed: opening them is up to the user.
        foreach (var t in Tiles) if (t.Away) t.SendAway(); else if (t.Running) drawn = true;
        trendVersion = -1; trendAt = DateTime.MinValue;
        Cfg.Save(); Arrange(); TryPresent();
        // Chrome needs a moment to draw a window that was hidden. Often it had that already, while the mouse came near.
        if (curtain != null) curtain.Lift(!drawn || PageOpen ? 60 : Math.Max(150, 700 - (int)(DateTime.Now - warmSince).TotalMilliseconds));
    }

    Bitmap Picture(Rectangle at)
    {
        var shot = new Bitmap(at.Width, at.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
#if PREVIEW
        // The preview is outside the screen, so it is asked for its own picture.
        Native.RECT r; Native.GetWindowRect(Handle, out r);
        using (var whole = new Bitmap(r.R - r.L, r.B - r.T))
        {
            using (var g = Graphics.FromImage(whole)) { IntPtr dc = g.GetHdc(); Native.PrintWindow(Handle, dc, 2); g.ReleaseHdc(dc); }
            using (var g = Graphics.FromImage(shot)) g.DrawImageUnscaled(whole, r.L - at.X, r.T - at.Y);
        }
#else
        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(at.Location, Point.Empty, at.Size);
#endif
        return shot;
    }

    bool AddTeam(int count)
    {
#if !PREVIEW
        if (MessageBox.Show(this, "This adds four more games, each with its own login. You log in once in each of them.\n\nWhile its games are open, a team takes about 2.5 GB of memory. You can choose fewer teams again in Settings; logins are kept.",
            "Add team " + count, MessageBoxButtons.OKCancel, MessageBoxIcon.None) != DialogResult.OK) return false;
#endif
        Cfg.TeamCount = count;
        if (PageOpen) Cfg.Layout = Cfg.LastLayout; // the games have to be seen to log in
        Cfg.Save();
        return true;
    }

    void RemoveTeams(int count)
    {
        if (Cfg.Team >= count) SwitchTeam(0); // its games are closed below
        ClearLine();
        for (int i = count * 4; i < Tiles.Length; i++) if (Tiles[i].Busy) Tiles[i].CloseGame();
        Cfg.TeamCount = count; Cfg.Save();
    }

    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        for (int i = 0; i < Cfg.TeamCount; i++) if (key == (Keys.Control | (Keys.D1 + i))) { SwitchTeam(i); return true; }
        return base.ProcessCmdKey(ref m, key);
    }

    CharacterView[] TeamOf(CharacterView[] all, int team) { return Array.FindAll(all, delegate(CharacterView c) { return c.Index / 4 == team; }); }

    // What is known best about everybody: an open game that was looked at since the last load, or else that load.
    static CharacterView[] Freshest(CharacterView[] kept, CharacterView[] all)
    {
        var best = new CharacterView[all.Length];
        for (int i = 0; i < best.Length; i++) best[i] = all[i].Open && all[i].Hunt != null && all[i].Hunt.Hunting && !all[i].InTown && (kept[i].Hunt == null || all[i].Hunt.At > kept[i].Hunt.At) ? all[i] : kept[i];
        return best;
    }

    // What was loaded last about a game that is closed now, or null.
    public CharacterView Loaded(int index) { return Tiles[index].Busy || loaded[index] == null || loaded[index].Hunt == null ? null : loaded[index]; }

    // When the hunt of a team ends because somebody else runs out first, or null.
    readonly DateTime?[] teamEnd = new DateTime?[Limits.Teams];
    public DateTime? TeamEnd(int index) { return teamEnd[index / 4]; }

    CharacterView[] ViewsOnShow(CharacterView[] all) { return Array.FindAll(all, delegate(CharacterView c) { return OnShow(c.Index); }); }

    // When the hunt of a team is over because one of its closed games runs out first.
    DateTime? PartyEnd(CharacterView[] kept, CharacterView[] all, int team)
    {
        return StillLoaded(kept, all, team) ? new Party(team, kept, all, Cfg.Planner, DateTime.Now).End : null;
    }

    // An open game is still in the hunt that was loaded, so what was loaded about the closed ones still holds.
    bool StillLoaded(CharacterView[] kept, CharacterView[] all, int team)
    {
        bool same = false;
        foreach (var c in TeamOf(all, team)) same |= c.Open && !c.InTown && c.EndsAt != null && kept[c.Index].EndsAt != null && Math.Abs((c.EndsAt.Value - kept[c.Index].EndsAt.Value).TotalMinutes) <= 12;
        return same;
    }

    // One open game stands for its team, but another member can run out of time or supplies first. So as long as the team is
    // surely in the hunt that was loaded, the closed ones are followed too, by their loaded numbers.
    CharacterView[] ForAlerts(CharacterView[] all, CharacterView[] kept)
    {
        CharacterView[] list = Views(); DateTime now = DateTime.Now;
        if (Cfg.TeamCount > 1) foreach (var c in list) c.Name += " (" + TeamName(c.Index / 4) + ")";
        for (int team = 0; team < Cfg.TeamCount; team++)
        {
            if (!StillLoaded(kept, all, team)) continue;
            var party = new Party(team, kept, all, Cfg.Planner, now);
            if (party.Shortest != null) { overAt[team] = party.End.Value; overBy[team] = party.Shortest.Name; }
            if (party.InTown || party.End == null || party.End <= now) continue; // from then on the open game tells it
            foreach (var c in TeamOf(list, team))
            {
                CharacterView k = kept[c.Index];
                if (c.Open || k.Hunt == null || party.Old(k)) continue;
                c.Open = true; c.Hunt = k.Hunt; c.EndsAt = k.EndsAt; c.SuppliesEndAt = k.SuppliesEndAt;
            }
        }
        return list;
    }
    readonly DateTime[] overAt = new DateTime[Limits.Teams]; readonly string[] overBy = new string[Limits.Teams]; // who runs out first, and when

    // Why a team is in town, when that is known: it was the moment that somebody ran out of hunting time.
    string WhyOver(int index)
    {
        int team = index / 4;
        return overBy[team] != null && Math.Abs((DateTime.Now - overAt[team]).TotalMinutes) <= 6 ? overBy[team] + " ran out of hunting time." : null;
    }

    int OpenOne(int index)
    {
        if (!Tiles[index].Running) foreach (var t in TeamTiles(index / 4)) if (t.Running) return t.Index;
        return index;
    }

    void PresentTeams(CharacterView[] all)
    {
        var texts = new string[Cfg.TeamCount]; var now = new bool[Cfg.TeamCount];
        CharacterView[] kept = LoadedViews(all);
        for (int i = 0; i < texts.Length; i++) { teamEnd[i] = PartyEnd(kept, all, i); bool closed = !Array.Exists(TeamOf(all, i), delegate(CharacterView c) { return c.Open; }); if (closed) teamEnd[i] = new Party(i, kept, all, Cfg.Planner, DateTime.Now).End; texts[i] = Team.Text(TeamOf(all, i), Cfg.Planner, DateTime.Now, teamEnd[i], out now[i]); }
        var open = new int[Cfg.TeamCount]; foreach (var c in all) if (c.Open) open[c.Index / 4]++;
        teams.Present(TeamNames, AllTeams ? -1 : Cfg.Team, texts, now, open);
    }

    public void ToggleFocus(int i)
    {
        if (Cfg.Layout == "Focus" && Cfg.Focused == i) { SetLayout(Cfg.LastLayout); return; }
        Tiles[i].Extra = false; Cfg.Focused = i; SetLayout("Focus");
        Tiles[i].SetMinimized(false);
    }

    public void OpenSettings(int selected)
    {
        using (var dlg = new SettingsDialog(this, selected))
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                TopMost = Cfg.AlwaysOnTop; Cfg.Save();
                if (dlg.WantsTeams > Cfg.TeamCount) SwitchTeam(dlg.WantsTeams - 1); else if (dlg.WantsTeams < Cfg.TeamCount) RemoveTeams(dlg.WantsTeams);
                presentedAt = DateTime.MinValue;
                foreach (var t in Tiles) t.RefreshLook();
            }
    }

    public void Warn(string msg) { MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

    public void PlaceAll()
    {
        foreach (var t in Tiles) if (t != null) t.Place();
    }

    // Called whenever a game's numbers were read.
    public void HuntSeen(int index, HuntSnapshot seen) { log.Add(index, Cfg.Accounts[index].Name, seen); }

    // Called in a load, when every supply could be read.
    public void SuppliesSeen(int index, HuntSnapshot seen) { supplies.Add(index, seen); }

    // ---- "Load info to overview" ----

    const string LoadText = "Load info to overview";
    Button loadButton; bool loadingTeam; DateTime loadTextUntil = DateTime.MaxValue;
    readonly List<int> loadMissing = new List<int>();
    CharacterView[] loaded = new CharacterView[Limits.Games]; // what the overview shows: only as last loaded

    // Kept in a file of its own, so the overview still shows them after a restart.
    static string LoadedPath { get { return Path.Combine(Config.Dir, "overview.xml"); } }

    void SaveLoaded()
    {
        try
        {
            string tmp = LoadedPath + ".tmp";
            using (var s = File.Create(tmp)) new XmlSerializer(typeof(CharacterView[])).Serialize(s, Array.FindAll(loaded, delegate(CharacterView c) { return c != null; }));
            SafeFile.Swap(tmp, LoadedPath);
        }
        catch (Exception ex) { Diary.Note("the overview numbers could not be saved: " + ex.Message); }
    }

    void ReadLoaded()
    {
        try
        {
            if (File.Exists(LoadedPath))
            {
                using (var s = File.OpenRead(LoadedPath))
                    foreach (CharacterView c in (CharacterView[])new XmlSerializer(typeof(CharacterView[])).Deserialize(s))
                        if (c != null && c.Index >= 0 && c.Index < loaded.Length) loaded[c.Index] = c;
                return;
            }
        }
        catch (Exception ex) { Diary.Note("the saved overview numbers could not be read: " + ex.Message); }
        // Nothing saved yet: the last reading in the history is the best there is. It has no level.
        for (int i = 0; i < loaded.Length; i++)
        {
            IList<HuntSnapshot> all = log.Recent(i, TimeSpan.FromDays(7));
            if (all.Count == 0) continue;
            HuntSnapshot h = all[all.Count - 1];
            loaded[i] = new CharacterView { Index = i, Hunt = h, EndsAt = h.MinutesLeft == null ? (DateTime?)null : h.At.AddMinutes(h.MinutesLeft.Value + 0.5) };
        }
    }

    void LoadTeam() { LoadGames(Meant); }

    void LoadGames(Tile[] games)
    {
        if (ReadingGames || reportTeam >= 0) return;
        Tile[] open = Array.FindAll(games, delegate(Tile t) { return t.Running && !t.Signing; });
        loadMissing.Clear();
        if (open.Length == 0) { SayLoad("No open games here"); return; }
        loadGames = open; loadingTeam = true; loadButton.Text = "Loading..."; loadTextUntil = DateTime.MaxValue;
        foreach (Tile t in open) t.Load();
    }

    // Called by each game when it was read, or could not be.
    public void LoadDone(int index, bool good)
    {
        if (good && index < Cfg.TeamCount * 4)
        {
            CharacterView v = Views()[index];
            CharacterView last = loaded[index];
            if (last != null)
            {
                if (v.Gold == null) v.Gold = last.Gold; // not read this time: the last amount stays
                // In town the game does not show the level, nor the numbers of the hunt that is over.
                if (v.Level == null) { v.Level = last.Level; v.LevelPercent = last.LevelPercent; v.LevelReadAt = last.LevelReadAt; }
                if (v.InTown && v.Hunt == null) v.Hunt = last.Hunt;
            }
            loaded[index] = v;
        }
        else loadMissing.Add(index);
        if (Array.Exists(Tiles, delegate(Tile t) { return t.Loading; })) return;
        loadingTeam = false; presentedAt = DateTime.MinValue; trendVersion = -1; trendAt = DateTime.MinValue;
        MendResets(); SaveLoaded();
        // The same press also gets the hunt stats of those that are hunting.
        Tile[] hunting = Array.FindAll(loadGames, delegate(Tile t) { return !loadMissing.Contains(t.Index) && t.Running && !t.Signing && !t.InTown && !t.HuntLost && t.Hunt != null; });
        if (hunting.Length > 0 && !closing) CountGames(hunting);
        if (loadMissing.Count == 0) { SayLoad("Loaded"); return; }
        var names = new List<string>(); foreach (int i in loadMissing) names.Add(Cfg.Accounts[i].Name);
        SayLoad("Not loaded: " + (names.Count == 1 ? names[0] : names.Count + " games"));
        var news = new List<AlertNews>();
        foreach (int i in loadMissing) news.Add(new AlertNews { Index = i, Name = Cfg.Accounts[i].Name, Color = Theme.Parse(Cfg.Accounts[i].Color), Text = "Its numbers could not be loaded. Is it logged in, and is no window of the game in the way?" });
        alerts.Tell(news);
    }

    // ---- "Update" ----
    // What the user otherwise does by hand: open and log in the closed games of a team, load the numbers of all four, take the
    // hunting time of those at home for the planner, and close again what was opened. In "All teams" it does one team after the
    // other. A team without an open game keeps one. A click on a character in the planner does the same for that one only.

    enum Updating { No, Opening, Loading, Recording, Closing }
    Updating updating = Updating.No;
    Tile[] batch = new Tile[0];              // what is being updated now: a team, or one character
    readonly Queue<Tile[]> toUpdate = new Queue<Tile[]>();
#if PREVIEW
    const int StayOpen = 12;
#else
    const int StayOpen = 45;                 // seconds; Chrome writes a renewed login to the disk about every half minute
#endif

    void ToggleUpdate()
    {
        if (updating != Updating.No)
        {
            // Stop here. What was opened for it still closes.
            toUpdate.Clear(); foreach (var t in batch) if (t.Extra && !t.Busy) t.Extra = false;
            ClearLine(); updating = Updating.Closing; ShowUpdate(); return;
        }
        for (int team = 0; team < Cfg.TeamCount; team++) if (AllTeams || team == Cfg.Team) WantUpdate(TeamTiles(team));
    }

    // Clicks in the planner can come faster than they are done: they wait for their turn.
    void WantUpdate(Tile[] games)
    {
        if (updating == Updating.No && (ReadingGames || toOpen.Count > 0)) return;
        foreach (var waits in toUpdate) if (Array.IndexOf(waits, games[0]) >= 0 && waits.Length >= games.Length) return;
        if (updating != Updating.No && updating != Updating.Closing && Array.IndexOf(batch, games[0]) >= 0) return;
        toUpdate.Enqueue(games);
        if (updating == Updating.No) NextUpdate(); else ShowUpdate();
    }

    Tile[] TeamTiles(int team) { var four = new Tile[4]; Array.Copy(Tiles, team * 4, four, 0, 4); return four; }

    void NextUpdate()
    {
        if (toUpdate.Count == 0) { updating = Updating.No; batch = new Tile[0]; ShowUpdate(); return; }
        batch = toUpdate.Dequeue(); updating = Updating.Opening; notIn = 0;
        bool one = batch.Length == 1, any = Array.Exists(batch, delegate(Tile t) { return t.Busy; });
        foreach (var t in batch)
        {
            if (t.InGame) continue;
            t.Extra = !t.Busy && (one || any || t.Index != lastOpen[t.Index / 4]);
            if (!toOpen.Contains(t.Index)) toOpen.Enqueue(t.Index);
        }
        foreach (var t in batch) t.RefreshLook();
        ShowUpdate();
    }

    void UpdateStep()
    {
        if (updating == Updating.No) return;
        bool reading = ReadingGames;
        if (updating == Updating.Opening)
        {
            if (reading || toOpen.Count > 0 || DateTime.Now < openAt || Array.Exists(batch, delegate(Tile t) { return t.Launching || t.Signing; })) { ShowUpdate(); return; }
            updating = Updating.Loading; LoadGames(batch);
        }
        else if (updating == Updating.Loading && !reading)
        {
            // In a hunt the planner counts with what was just loaded. At home it needs the time itself.
            updating = Updating.Recording; RecordGames(Array.FindAll(batch, delegate(Tile t) { return t.Running && t.InTown; }));
        }
        else if (updating == Updating.Recording && !reading) updating = Updating.Closing;
        else if (updating == Updating.Closing && !reading)
        {
            bool wait = false;
            foreach (var t in batch)
            {
                if (!t.Extra) continue;
                if (!t.Busy) t.Extra = false;
                else if (t.Running && !t.Signing && t.OpenFor > StayOpen) t.CloseGame(); else wait = true;
            }
            if (!wait) { NextUpdate(); return; }
        }
        ShowUpdate();
    }

    void ShowUpdate()
    {
        string text = AllTeams ? "Update all teams" : "Update " + TeamName(Cfg.Team);
        if (updating != Updating.No)
        {
            int left = 0; foreach (var t in batch) if (InLine(t.Index) || t.Launching || t.Signing) left++;
            text = (batch.Length == 1 ? Cfg.Accounts[batch[0].Index].Name : TeamName(batch[0].Index / 4))
                + (updating == Updating.Opening ? (Pausing ? ": goes on " + pauseUntil.ToString("HH:mm") : batch.Length == 1 ? ": opening" : ": opening, " + left + " left") : updating == Updating.Closing ? ": closing" : ": reading");
        }
        if (updateButton.Text == text) return;
        updateButton.Text = text; if (planner.Visible || shopping.Visible) presentedAt = DateTime.MinValue;
    }

    // What the planner says behind a name while something happens to that character, or null.
    string Doing(int index)
    {
        Tile t = Tiles[index];
        foreach (var waits in toUpdate) if (Array.IndexOf(waits, t) >= 0) return "waiting for its turn";
        if (updating == Updating.No || Array.IndexOf(batch, t) < 0) return t.Loading ? "reading..." : null;
        return updating == Updating.Opening ? (t.Launching || t.Signing ? "logging in..." : InLine(index) ? (Pausing ? "goes on at " + pauseUntil.ToString("HH:mm") : "waiting for its turn") : "open") : updating == Updating.Closing ? (t.Extra ? "updated, closing" : "updated") : "reading...";
    }
    // ---- "Save hunt report" on the places page ----

    readonly List<ReportMember> reportIn = new List<ReportMember>(); readonly List<string> reportPlaces = new List<string>(); int reportTeam = -1, reportWait; int? reportLong;

    bool CanReport(int team) { return Array.Exists(TeamTiles(team), delegate(Tile t) { return t.Running && !t.Signing && !t.InTown; }); }

    void AskReport()
    {
        if (reportTeam >= 0) return;
        if (ReadingGames || updating != Updating.No || toOpen.Count > 0) { places.Say2("Wait until the games are loaded, then try again."); return; }
        var can = new List<int>(); for (int i = 0; i < Cfg.TeamCount; i++) if (CanReport(i)) can.Add(i);
        if (can.Count == 0) { places.Say2("Open the games of a team that is hunting first."); return; }
        if (can.Count == 1) { MakeReport(can[0]); return; }
        var menu = new ContextMenuStrip(); foreach (int i in can) { int pick = i; menu.Items.Add(TeamName(i), null, delegate { MakeReport(pick); }); }
        menu.Show(Cursor.Position);
    }

    void MakeReport(int team)
    {
        if (reportTeam >= 0) return;
        Tile[] open = Array.FindAll(TeamTiles(team), delegate(Tile t) { return t.Running && !t.Signing && !t.Loading; }); if (open.Length == 0) return;
        reportTeam = team; reportWait = open.Length; reportIn.Clear(); reportPlaces.Clear(); reportLong = null;
        foreach (Tile t in TeamTiles(team)) if (Array.IndexOf(open, t) < 0) reportIn.Add(new ReportMember { Index = t.Index, Name = Cfg.Accounts[t.Index].Name, Trouble = "Its game was not open." });
        places.Saving = true; foreach (Tile t in open) t.Report();
    }

    public void ReportDone(ReportMember m, string place, int? minutes)
    {
        reportIn.Add(m); if (!string.IsNullOrEmpty(place)) reportPlaces.Add(place); if (minutes != null && (reportLong == null || minutes > reportLong)) reportLong = minutes;
        if (--reportWait > 0) return;
        int team = reportTeam; reportTeam = -1; places.Saving = false;
        if (closing) return;
        if (!reportIn.Exists(delegate(ReportMember x) { return x.XpHour != null || x.Code != "" || x.Items.Count > 0; })) { places.Say2("Nothing could be read. Is the team hunting, and is no window open in the game?"); return; }
        reportIn.Sort(delegate(ReportMember a, ReportMember b) { return a.Index.CompareTo(b.Index); });
        var r = new HuntReport { At = DateTime.Now, Team = team, TeamName = TeamName(team), Place = reportPlaces.Count > 0 ? reportPlaces[0] : "", Minutes = reportLong, Members = new List<ReportMember>(reportIn) };
        reports.Add(r); places.Say2("Saved."); ShowReports(r);
    }

    void ShowReports(HuntReport r)
    {
        if (reportsWindow == null || reportsWindow.IsDisposed) reportsWindow = new ReportsWindow(reports, S) { Icon = Icon };
        reportsWindow.ShowReport(r); if (!reportsWindow.Visible) reportsWindow.Show(this); else reportsWindow.Activate();
    }

    // ---- "Load hunt stats", on its page and in its small window ----

    readonly List<DamageMember> countIn = new List<DamageMember>(); int countWait; readonly string[] countAt = new string[Limits.Teams]; Tile[] loadGames = new Tile[0];
    bool ReadingGames { get { return loadingTeam || recordingTeam || countWait > 0; } }
    void TellStats(string text) { stats.Tell(text); statsWidget.Tell(text); }

    void LoadStats(int team)
    {
        if (countWait > 0) return;
        if (reportTeam >= 0 || ReadingGames || updating != Updating.No || toOpen.Count > 0) { TellStats("Wait until the games are loaded."); return; }
        Tile[] open = Array.FindAll(TeamTiles(team), delegate(Tile t) { return t.Running && !t.Signing && !t.Loading; });
        if (open.Length == 0) { TellStats("Open a game of this team first."); return; }
        CountGames(open);
    }

    // Also the last part of a load or an update, then for the games that are hunting.
    void CountGames(Tile[] games)
    {
        countWait = games.Length; countIn.Clear(); Array.Clear(countAt, 0, countAt.Length);
        stats.Loading = statsWidget.Loading = true; foreach (Tile t in games) t.Count();
    }

    public void CountDone(DamageMember m, string place)
    {
        m.At = DateTime.Now; countIn.Add(m); int at = m.Index / 4; if (string.IsNullOrEmpty(countAt[at])) countAt[at] = place; if (--countWait > 0) return;
        if (closing) return;
        stats.Loading = statsWidget.Loading = false; if (loadSaid != null) { string text = loadSaid; loadSaid = null; SayLoad(text); }
        bool any = false;
        for (int team = 0; team < Cfg.TeamCount; team++)
        {
            List<DamageMember> four = countIn.FindAll(delegate(DamageMember x) { return x.Index / 4 == team; });
            // What was there stays when nothing new could be read.
            if (!four.Exists(delegate(DamageMember x) { return x.Read; })) continue;
            foreach (Tile t in TeamTiles(team)) if (!four.Exists(delegate(DamageMember x) { return x.Index == t.Index; })) four.Add(new DamageMember { Index = t.Index, Name = Cfg.Accounts[t.Index].Name, Trouble = "Its game was not open." });
            damage.Put(new DamageReport { At = DateTime.Now, Team = team, Place = countAt[team] ?? "", Members = four }); any = true;
        }
        if (!any) TellStats("No hunt could be read."); presentedAt = DateTime.MinValue;
    }

    void ToggleStats()
    {
        if (statsWidget.Visible) statsWidget.Hide(); else { statsWidget.Choose(stats.Visible ? stats.Team : Cfg.Team); statsWidget.Present(TeamNames); statsWidget.Show(); }
        Cfg.Save();
    }

    // ---- "Record hunting time left" in the planner ----

    bool recordingTeam; int recordGood; readonly List<string> recordMissing = new List<string>();

    void RecordTeam()
    {
        if (ReadingGames || updating != Updating.No) return;
        recordGood = 0; recordMissing.Clear();
        if (!AllTeams) foreach (Tile t in Here) if (!t.Running) { planner.Take(t.Index, null, "Not open."); recordMissing.Add(Cfg.Accounts[t.Index].Name); }
        Tile[] open = Array.FindAll(Meant, delegate(Tile t) { return t.Running && !t.Signing; });
        if (open.Length == 0) { planner.Done("None of these games is open."); presentedAt = DateTime.MinValue; return; }
        recordingTeam = true; planner.Begin();
        foreach (Tile t in open) t.Record();
    }

    // The same as a part of an update, for games that are open.
    void RecordGames(Tile[] games)
    {
        recordGood = 0; recordMissing.Clear();
        if (games.Length == 0) return;
        recordingTeam = true; planner.Begin();
        foreach (Tile t in games) t.Record();
    }
    public void RecordDone(int index, int? minutes)
    {
        planner.Take(index, minutes, "Not read.");
        if (minutes != null) recordGood++; else recordMissing.Add(Cfg.Accounts[index].Name);
        if (Array.Exists(Tiles, delegate(Tile t) { return t.Loading; })) return;
        recordingTeam = false; presentedAt = DateTime.MinValue;
        if (recordGood > 0) Cfg.Save();
        planner.Done(recordMissing.Count == 0 ? (recordGood == 4 ? "Recorded all four." : "") : "Recorded " + recordGood + ". Missing: " + string.Join(", ", recordMissing) + ".");
    }

    // Games are only watched for the alerts, one closer look at a time, and never while numbers are being loaded.
    public bool Watches { get { return Cfg.Alerts.On && !closing; } }
    public bool MayGlance { get { return !ReadingGames && curtain == null && !Array.Exists(Tiles, delegate(Tile t) { return t.Glancing; }); } }

    // While the hunt stats are still being read, the button says so first.
    string loadSaid;
    void SayLoad(string text)
    {
        if (countWait > 0) { loadSaid = text; loadButton.Text = "Reading hunt stats..."; loadTextUntil = DateTime.MaxValue; return; }
        loadButton.Text = text; loadTextUntil = DateTime.Now.AddSeconds(5);
    }

    // When its supplies run out by its own use. Worked out again only after a new load. at: when the game said "6h+"; what says
    // something clearly shorter than that does not fit, and is left out.
    readonly DateTime?[] ownEnd = new DateTime?[Limits.Games]; int ownLoads = -1, ownHunts = -1;
    public DateTime? OwnSupplies(int index, DateTime at)
    {
        if (ownLoads != supplies.Version || ownHunts != log.Version)
        {
            ownLoads = supplies.Version; ownHunts = log.Version;
            for (int i = 0; i < ownEnd.Length; i++) ownEnd[i] = supplies.Until(i);
        }
        return ownEnd[index] > at.AddHours(5.5) ? ownEnd[index] : null;
    }

    CharacterView[] LoadedViews(CharacterView[] now)
    {
        var all = new CharacterView[now.Length];
        for (int i = 0; i < all.Length; i++)
        {
            // Name, colour and whether it is open are always as they are now.
            CharacterView c = loaded[i] ?? new CharacterView { Index = i };
            c.Name = now[i].Name; c.Color = now[i].Color; c.Open = now[i].Open; all[i] = c;
            c.SuppliesOwnEnd = c.InTown || c.Hunt == null || c.SuppliesEndAt != null || !c.Hunt.SupplyLong ? null : OwnSupplies(i, c.Hunt.At);
        }
        return all;
    }

    bool closing;

    string lastTrouble = "";

    // A mistake in the numbers or the alerts must never end the dashboard, because that would close the games.
    void TryPresent()
    {
        try { PresentNumbers(); }
        catch (Exception ex)
        {
            if (ex.Message != lastTrouble) Diary.Note("the numbers could not be shown: " + ex);
            lastTrouble = ex.Message;
        }
    }

    void PresentNumbers()
    {
        if ((DateTime.Now - presentedAt).TotalSeconds < 2) return;
        presentedAt = DateTime.Now;
        CharacterView[] all = Views(), here = ViewsOnShow(all);
        PresentTeams(all);
        if (DateTime.Now > loadTextUntil) { loadButton.Text = LoadText; loadTextUntil = DateTime.MaxValue; }
        ShowUpdate(); ShowMinimize();
        CharacterView[] kept = LoadedViews(all);
        // Under the overview the sums are over all teams, as far as they were loaded.
        if (Cfg.Layout == "All") totals.PresentTeams(kept, all, TeamNames);
        else if (overview.Visible) totals.Present(Array.FindAll(kept, delegate(CharacterView c) { return c.Hunt != null || c.InTown || OnShow(c.Index); }), all, TeamNames);
        else totals.Present(Array.FindAll(Freshest(kept, all), delegate(CharacterView c) { return AllTeams || PageOpen || c.Index / 4 == Cfg.Team; }), all, TeamNames);
        if (overview.Visible) { overview.TeamNames = TeamNames; overview.Present(kept, all); }
        if (planner.Visible) planner.Present(all, kept, TeamNames, AllTeams ? -1 : Cfg.Team);
        if (places.Visible) places.Present(TeamNames); if (reportsWindow != null && reportsWindow.Visible) reportsWindow.Present();
        if (summary.Visible) summary.Present(TeamNames, all);
        if (stats.Visible) stats.Present(TeamNames); if (statsWidget.Visible) statsWidget.Present(TeamNames);
        if (shopping.Visible || shopWidget.Visible) shopping.Present(kept, all, TeamNames, Cfg.Planner);
        if (shopWidget.Visible) shopWidget.Present();
        if (widget.Visible) widget.Present(here);
        // No alerts about the game you are playing right now.
        IntPtr front = Native.GetForegroundWindow();
        var lost = new bool[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            lost[i] = Tiles[i].HuntLost;
            if (front != IntPtr.Zero && Tiles[i].Window == front && Native.IdleSeconds() < 60) alerts.Snooze(i); // left in front, but you are away: tell it
        }
        alerts.Check(ForAlerts(all, kept), lost);
        if (Cfg.Alerts.Remind) alerts.Tell(reminder.Check(all, Cfg.Planner, DateTime.UtcNow, TimeZoneInfo.Local));
        if (log.Version != trendVersion && (DateTime.Now - trendAt).TotalSeconds > 60)
        {
            trendVersion = log.Version; trendAt = DateTime.Now;
            totals.ShowTrends(Together(delegate(HuntSnapshot h) { return h.XpHour; }), Together(delegate(HuntSnapshot h) { return h.ProfitHour; }));
        }
        log.SaveIfDue();
    }

    // The last hour in steps of two minutes, added up over the characters that were hunting then. Starts where as many
    // characters have numbers as now, so that a hunt that just began does not look like a rise.
    double[] Together(Func<HuntSnapshot, double?> pick)
    {
        const int steps = 30; DateTime now = DateTime.Now;
        var sum = new double[steps]; var count = new int[steps];
        bool everyone = overview.Visible;
        for (int i = 0; i < Cfg.TeamCount * 4; i++)
        {
            if (!everyone && !OnShow(i)) continue;
            const int fresh = 80;
            IList<HuntSnapshot> all = log.Recent(i, TimeSpan.FromMinutes(62 + fresh));
            for (int k = 0; k < steps; k++)
            {
                DateTime at = now.AddMinutes(-2 * (steps - 1 - k)); double? v = null;
                foreach (var h in all) if (h.At <= at && (at - h.At).TotalMinutes < fresh && pick(h) != null) v = pick(h);
                if (v != null) { sum[k] += v.Value; count[k]++; }
            }
        }
        int first = steps - 1; while (first > 0 && count[first - 1] == count[steps - 1] && count[first - 1] > 0) first--;
        var found = new double[steps - first]; Array.Copy(sum, first, found, 0, found.Length);
        return found;
    }

    public void TestAlert() { alerts.Test(); }

    void ComeForward()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized;
        Activate();
    }

    // Opens one game large, from an alert, the widget or the overview.
    void ShowGame(int index)
    {
        ComeForward();
        if (!OnShow(index)) { SwitchTeam(index / 4); if (!OnShow(index)) return; }
        if (Cfg.Layout != "Focus" || Cfg.Focused != index) ToggleFocus(index);
    }

    // The small shopping list begins with the team that is in town, or else the one that comes home first.
    void ToggleShopping()
    {
        if (shopWidget.Visible) { shopWidget.Hide(); Cfg.Save(); return; }
        CharacterView[] all = Views(), kept = LoadedViews(all); int team = 0; DateTime first = DateTime.MaxValue;
        for (int i = 0; i < Cfg.TeamCount; i++)
        {
            var p = new Party(i, kept, all, Cfg.Planner, DateTime.Now); bool home = p.InTown || Array.Exists(TeamTiles(i), delegate(Tile t) { return t.Running && t.InTown; });
            DateTime end = home ? DateTime.MinValue : p.End ?? DateTime.MaxValue; if (end < first) { first = end; team = i; }
        }
        ShowShopping(team);
    }

    void ShowShopping(int team)
    {
        CharacterView[] all = Views();
        shopping.Present(LoadedViews(all), all, TeamNames, Cfg.Planner); shopWidget.Choose(team); shopWidget.Present(); if (!shopWidget.Visible) shopWidget.Show();
        Cfg.Save();
    }

    void ToggleWidget()
    {
        if (widget.Visible) widget.Hide();
        else { widget.Present(ViewsOnShow(Views())); widget.Show(); }
        Cfg.Save();
    }

    static Rectangle? ReadPlace(string s)
    {
        string[] n = (s ?? "").Split(',');
        int x, y, w, h;
        if (n.Length == 4 && int.TryParse(n[0], out x) && int.TryParse(n[1], out y) && int.TryParse(n[2], out w) && int.TryParse(n[3], out h)) return new Rectangle(x, y, w, h);
        return null;
    }

    void MoreMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings: names, colours, sizes and sound", null, delegate { OpenSettings(Cfg.Team * 4); });
        var small = (ToolStripMenuItem)menu.Items.Add("Small window with the numbers", null, delegate { ToggleWidget(); });
        small.Checked = widget.Visible;
        ((ToolStripMenuItem)menu.Items.Add("Small window with the shopping list", null, delegate { ToggleShopping(); })).Checked = shopWidget.Visible;
        ((ToolStripMenuItem)menu.Items.Add("Small window with the hunt stats", null, delegate { ToggleStats(); })).Checked = statsWidget.Visible;
        var eco = (ToolStripMenuItem)menu.Items.Add("Drawing speed of games you only watch");
        if (!FramePacer.Available) { eco.Text += " (not available on this version of Windows)"; eco.Enabled = false; }
        else foreach (int fps in new[] { 0, 15, 10, 5 })
        {
            int pick = fps;
            string text = fps == 0 ? "Off: smoothest, most CPU" : fps == 15 ? "15 fps: light saving" : fps == 10 ? "10 fps: good saving" : "5 fps: least CPU";
            var item = (ToolStripMenuItem)eco.DropDownItems.Add(text, null, delegate { Cfg.EcoFps = pick; Cfg.Save(); PlaceAll(); });
            item.Checked = Cfg.EcoFps == fps;
        }
        menu.Items.Add(new ToolStripSeparator());
        string[] links =
        {
            "Harmonia wiki", "https://wiki.harmoniaidle.com/", "Highscores", "https://harmoniaidle.com/highscores.html",
            "Patch notes", "https://harmoniaidle.com/patch-notes.html"
        };
        for (int i = 0; i < links.Length; i += 2)
        {
            string url = links[i + 1];
            menu.Items.Add(links[i], null, delegate { try { Process.Start(url); } catch (Exception ex) { Warn("Could not open the browser: " + ex.Message); } });
        }
        menu.Show(more, new Point(0, more.Height));
    }
    // One button for both: it does what can still be done.
    bool AllMinimized { get { bool any = false; foreach (var t in Here) if (t.Running) { any = true; if (!t.Minimized) return false; } return any; } }
    void ShowMinimize() { string text = AllMinimized ? "Show all" : "Minimize all"; if (minimizeButton.Text != text) minimizeButton.Text = text; }

    void LightButtons()
    {
        foreach (var kv in layoutButtons) Light(kv.Value, kv.Key == Cfg.Layout || kv.Key == "Shopping" && shopWidget != null && shopWidget.Visible);
    }

    static void Light(Button b, bool on) { b.BackColor = on ? Theme.Gold : Theme.Btn; b.ForeColor = on ? Color.Black : Theme.Text; }

    // With what was earned before its statistics were reset. The same reading always gives the same answer, because others compare them.
    readonly HuntSnapshot[] read = new HuntSnapshot[Limits.Games], whole = new HuntSnapshot[Limits.Games]; readonly int[] wholeAt = new int[Limits.Games];
    HuntSnapshot Whole(int i, HuntSnapshot h)
    {
        if (h == null) return null;
        if (read[i] != h || wholeAt[i] != log.Version) { read[i] = h; wholeAt[i] = log.Version; HuntSnapshot w = log.Whole(i, h); if (whole[i] == null || whole[i].At != w.At || whole[i].TotalXp != w.TotalXp) whole[i] = w; }
        return whole[i];
    }

    // After a load, when all of a team were read, it shows whether somebody's statistics were reset in the middle of a hunt.
    void MendResets()
    {
        for (int team = 0; team < Limits.Teams; team++)
            foreach (int i in log.FindResets(team)) Diary.Note("game " + (i + 1) + ": its statistics were reset, the hunt goes on");
        for (int i = 0; i < loaded.Length; i++) if (loaded[i] != null && loaded[i].Hunt != null) loaded[i].Hunt = log.Whole(i, loaded[i].Hunt);
    }

    public CharacterView[] Views()
    {
        var all = new CharacterView[Cfg.TeamCount * 4];
        for (int i = 0; i < all.Length; i++)
            all[i] = new CharacterView
            {
                Index = i, Name = Cfg.Accounts[i].Name, Color = Theme.Parse(Cfg.Accounts[i].Color), Open = Tiles[i].Running,
                Minimized = Tiles[i].Minimized, Hunt = Whole(i, Tiles[i].Hunt), EndsAt = Tiles[i].EndsAt, SuppliesEndAt = Tiles[i].SuppliesEndAt,
                Gold = Tiles[i].Gold, Blessed = Tiles[i].Blessed, Level = Tiles[i].Level, LevelPercent = Tiles[i].LevelPercent, LevelReadAt = Tiles[i].LevelReadAt,
                HuntLost = Tiles[i].HuntLost, InTown = Tiles[i].InTown, StoredMinutes = Tiles[i].StoredMinutes, StoredAt = Tiles[i].StoredAt
            };
        return all;
    }

    // True once other programs have hidden the whole dashboard for 5 seconds. Nobody can see the games then, so they
    // stop drawing; they start again as soon as any part of the dashboard is visible.
    public bool Covered { get; private set; }
    DateTime seenAt = DateTime.Now;

    void LookIfCovered()
    {
        if (WindowState != FormWindowState.Minimized)
        {
            Rectangle r = RectangleToScreen(ClientRectangle);
            const int across = 12, down = 8;
            for (int i = 0; i < across * down; i++)
            {
                IntPtr at = Native.WindowAt(r.X + (2 * (i % across) + 1) * r.Width / (2 * across), r.Y + (2 * (i / across) + 1) * r.Height / (2 * down));
                bool ours = at == Handle;
                foreach (var t in Tiles) if (at != IntPtr.Zero && at == t.Window) ours = true;
                if (ours) { seenAt = DateTime.Now; break; }
            }
        }
        Covered = (DateTime.Now - seenAt).TotalSeconds > 5;
#if PREVIEW
        Covered = false;
#endif
    }

    void Arrange()
    {
        if (WindowState == FormWindowState.Minimized || area.Width < 10) return;
        // Beside a large game and under a page, games wait behind the dashboard, so it has to cover the full screen.
        bool full = (PageOpen || Cfg.Layout == "Focus") && WindowState == FormWindowState.Normal;
#if PREVIEW
        full = false;
#endif
        if (full)
        {
            BeginInvoke((Action)delegate { if ((PageOpen || Cfg.Layout == "Focus") && WindowState == FormWindowState.Normal) WindowState = FormWindowState.Maximized; });
            return;
        }
        if (AllTeams) Gather();
        int g = S(4), W = area.Width, H = area.Height;
        foreach (var t in Tiles) t.Visible = !t.Away && !PageOpen;
        overview.Bounds = planner.Bounds = shopping.Bounds = area.ClientRectangle; shopping.Visible = Cfg.Layout == "Shopping"; places.Bounds = area.ClientRectangle; places.Visible = Cfg.Layout == "Places"; summary.Bounds = area.ClientRectangle; summary.Visible = Cfg.Layout == "Summary"; stats.Bounds = area.ClientRectangle; stats.Visible = Cfg.Layout == "Stats";
        overview.Visible = Cfg.Layout == "Overview"; planner.Visible = Cfg.Layout == "Planner";
        presentedAt = DateTime.MinValue; // fill a page the moment it opens
        Tile[] on = Here; int small = 0, many = on.Length;
        if (!OnShow(Cfg.Focused)) Cfg.Focused = on[0].Index;
        // Side by side as long as each game is wide enough, then in two or three rows.
        int down = many <= 4 ? 1 : many <= 8 ? 2 : 3, across = (many + down - 1) / down;
        for (int i = 0; i < many; i++)
        {
            Rectangle r;
            if (Cfg.Layout == "All") r = Rectangle.FromLTRB(i % across * W / across, i / across * H / down, (i % across + 1) * W / across, (i / across + 1) * H / down);
            else if (Cfg.Layout == "Focus")
            {
                int rows = Math.Max(2, many - 1);
                int big = W * 70 / 100;
                r = on[i].Index == Cfg.Focused ? new Rectangle(0, 0, big, H) : new Rectangle(big, small++ * H / rows, W - big, H / rows);
            }
            else r = new Rectangle(i % 2 * W / 2, i / 2 * H / 2, W / 2, H / 2);
            r.Inflate(-g / 2, -g / 2);
            on[i].Bounds = r; on[i].RefreshLook();
        }
        LightButtons();
        PlaceAll();
    }

    [STAThread]
    static void Main()
    {
        bool first;
        using (new Mutex(true, "HarmoniaDashboard.SingleInstance", out first))
        {
#if PREVIEW
            first = true;
#endif
            if (!first) { MessageBox.Show("Harmonia Dashboard is already open.", "Harmonia Dashboard"); return; }
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Dashboard());
        }
    }
}
