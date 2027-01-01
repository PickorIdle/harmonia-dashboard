// Limits how often a Chrome window draws, from the outside and without touching the web page.
//
// Chrome's gpu-process tells the page when to draw. Pausing only that process between pictures slows the drawing
// down, while the page's own timers, network and script keep running normally. The pause uses the state-change object
// of Windows 11: Windows undoes it by itself when our handle closes, so not even a crash of this program can leave a
// game frozen. Whatever goes wrong, the answer is always the same: let go, so the game runs at normal speed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class FramePacer
{
    // How long the gpu-process may run for each picture (all times in ms, measured with Chrome 159 at 60 Hz).
    // Chrome sends the page one draw signal the moment it is woken, and the next one at a later screen refresh: the
    // very next refresh normally, the second next with Chrome's energy saver. So every wake comes right after a
    // refresh and lasts almost until the next one, about 14 ms: exactly one signal gets out.
    //   At the end of that time a light picture is finished, the process is quiet, and it is paused.
    //   A heavy picture is not finished yet. Then only the thread that waits for the screen refresh is held, which
    // stops further signals, and the rest of the process goes on until it has been quiet for two looks in a row,
    // however long that takes. This is how the awake time adapts to the game without letting a second picture through.
    //   Should a future Chrome no longer have a thread by that name, the whole process is paused after 31 ms at the
    // latest. That still is one picture with the energy saver on, but can be two or three with it off.
    const string SignalThread = "GpuVSyncThread";
    const double AfterRefresh = 1, BeforeRefresh = 1.5, ShortestRun = 8, LongestBlindRun = 31, LookEvery = 2;
    const double LatestWake = 9; // a wake that comes later than this after a refresh waits for the next one
    // Processor cycles in one look below which the process counts as quiet: under a tenth of one core. A gpu-process
    // that is drawing uses 10 times more, a waiting one next to nothing.
    const ulong QuietCycles = 300000;
    const double FirstRetry = 1000, LastRetry = 60000;

    class Target
    {
        public uint Browser, GpuPid;
        public int Fps, Slot, Quiet, Skipped;
        public IntPtr BrowserHandle, Gpu, State;    // Gpu and State are set together, or both zero
        public IntPtr Signal, SignalState;          // the thread that waits for the screen refresh; zero if not found
        public bool Resting, Paused, Held, Looking, Dropped; // Resting: waiting for the next wake
        public double Due, WokeAt, HoldAt, EndAt, NextWake, LimitedSince, Retry = FirstRetry, Awake;
        public ulong Cycles;
        public string Problem;
    }

    // What the dashboard asked for: browser and speed. Has its own lock, held for a moment only, so that Set never
    // waits for the pacing thread.
    static readonly Dictionary<uint, int> wanted = new Dictionary<uint, int>();
    static volatile bool wantedChanged;

    // Guards everything below. Only held for a few quick system calls, never while searching for a process.
    // Where both locks are needed, this one is taken first.
    static readonly object gate = new object();
    static readonly Dictionary<uint, Target> targets = new Dictionary<uint, Target>();
    static readonly AutoResetEvent changed = new AutoResetEvent(false);
    static readonly List<Target> round = new List<Target>();
    static Thread pacer;
    static readonly bool available = CheckAvailable();

    public static bool Available { get { return available; } }

    static bool CheckAvailable()
    {
        try
        {
            IntPtr ntdll = GetModuleHandle("ntdll.dll");
            if (GetProcAddress(ntdll, "NtCreateProcessStateChange") == IntPtr.Zero || GetProcAddress(ntdll, "NtChangeProcessState") == IntPtr.Zero
                || GetProcAddress(ntdll, "NtCreateThreadStateChange") == IntPtr.Zero || GetProcAddress(ntdll, "NtChangeThreadState") == IntPtr.Zero) return false;
            IntPtr timer = CreateWaitableTimerEx(IntPtr.Zero, null, HighResolution, TimerAccess);
            if (timer == IntPtr.Zero) return false;
            CloseHandle(timer);
            return true;
        }
        catch (Exception) { return false; }
    }

    // Limits one browser to this many pictures per second; 0, or 30 and up, means no limit.
    public static void Set(uint browserPid, int fps)
    {
        if (!available || browserPid == 0) return;
        if (fps <= 0 || fps >= 30) fps = 0;
        lock (wanted)
        {
            int before;
            wanted.TryGetValue(browserPid, out before); // 0 when unknown
            if (before == fps) return;
            if (fps == 0) wanted.Remove(browserPid); else wanted[browserPid] = fps;
            wantedChanged = true;
            if (pacer == null)
            {
                // Above normal, because a late wake is a late picture; it needs well under 1% of the processor.
                pacer = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Frame pacer" };
                pacer.Start();
            }
        }
        changed.Set();
    }

    // Stops limiting one browser. Its gpu-process is running again when this returns. Call it before the window is
    // closed or captured; afterwards Set starts from the beginning.
    public static void Release(uint browserPid)
    {
        lock (wanted) { wanted.Remove(browserPid); wantedChanged = true; }
        // The pacing thread holds the gate for microseconds. Should the PC be too overloaded even for that, do not hold
        // up the caller any longer: the pacing thread sees the new order itself as soon as it gets a turn.
        if (!Monitor.TryEnter(gate, 300)) { changed.Set(); return; }
        try { TakeOrders(); } finally { Monitor.Exit(gate); }
    }

    public static void ReleaseAll()
    {
        lock (wanted) wanted.Clear();
        Release(0); // nothing is wanted any more, so this lets go of all of them
    }

    // Short state in plain words, for diagnostics.
    public static string Describe(uint browserPid)
    {
        if (!available) return "not supported by this Windows version";
        lock (gate)
        {
            TakeOrders();
            Target t;
            if (!targets.TryGetValue(browserPid, out t)) return "no limit";
            if (t.State != IntPtr.Zero)
                return t.Fps + " fps, gpu-process " + t.GpuPid + " runs " + t.Awake.ToString("0") + " of every " + (RefreshesPerPicture(t.Fps) * refresh).ToString("0") + " ms"
                    + (t.Signal == IntPtr.Zero ? ", refresh thread not found" : "");
            return t.Fps + " fps wanted, running normally: " + (t.Problem ?? "looking for the gpu-process");
        }
    }

    // Everything below that touches a Target is called with the gate held.

    // Brings the targets in line with what the dashboard asked for since the last time.
    static void TakeOrders()
    {
        if (!wantedChanged) return;
        lock (wanted)
        {
            wantedChanged = false;
            foreach (Target t in new List<Target>(targets.Values))
            {
                int fps;
                if (wanted.TryGetValue(t.Browser, out fps)) t.Fps = fps; else Drop(t); // a new speed starts at the next wake
            }
            foreach (var w in wanted)
                if (!targets.ContainsKey(w.Key)) targets.Add(w.Key, new Target { Browser = w.Key, Fps = w.Value, Slot = FreeSlot() });
        }
    }

    static int FreeSlot()
    {
        int slot = 0;
        while (true)
        {
            bool taken = false;
            foreach (Target t in targets.Values) if (t.Slot == slot) taken = true;
            if (!taken) return slot;
            slot++;
        }
    }

    static void Drop(Target t)
    {
        t.Dropped = true;
        LetGo(t); Close(ref t.BrowserHandle);
        targets.Remove(t.Browser);
    }

    // Closing the state objects also wakes everything; waking it first makes that certain and immediate.
    static void LetGo(Target t)
    {
        if (t.Held) NtChangeThreadState(t.SignalState, t.Signal, Resume, IntPtr.Zero, UIntPtr.Zero, 0);
        if (t.Paused) NtChangeProcessState(t.State, t.Gpu, Resume, IntPtr.Zero, UIntPtr.Zero, 0);
        Close(ref t.SignalState); Close(ref t.Signal); Close(ref t.State); Close(ref t.Gpu);
        t.GpuPid = 0; t.Resting = t.Paused = t.Held = false;
    }

    static void Close(ref IntPtr h)
    {
        if (h != IntPtr.Zero) CloseHandle(h);
        h = IntPtr.Zero;
    }

    // Leaves the browser running normally and tries again later, waiting twice as long after every failure.
    static void Fail(Target t, string problem, double now)
    {
        LetGo(t);
        t.Problem = problem; t.Due = now + t.Retry;
        t.Retry = Math.Min(t.Retry * 2, LastRetry);
    }

    static double Now { get { return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; } }

    // The screen refreshes, numbered: number refreshCount came at refreshAt, and one follows every "refresh" ms.
    static double refresh = 1000.0 / 60, refreshAt, refreshReadAt = double.MinValue;
    static long refreshCount;

    static void ReadRefresh(double now)
    {
        if (now - refreshReadAt < 1000) return;
        refreshReadAt = now;
        var info = new TimingInfo { Size = (uint)Marshal.SizeOf(typeof(TimingInfo)) };
        if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref info) != 0) return; // no screen right now: go on counting
        double length = info.RefreshPeriod * 1000.0 / Stopwatch.Frequency, at = info.LastRefresh * 1000.0 / Stopwatch.Frequency;
        if (length < 2 || length > 50 || Math.Abs(at - now) > 1000) return;
        refreshCount += (long)Math.Round((at - refreshAt) / refresh);
        refreshAt = at; refresh = length;
    }

    static long RefreshBefore(double time) { return refreshCount + (long)Math.Floor((time - refreshAt) / refresh); }
    static double TimeOf(long number) { return refreshAt + (number - refreshCount) * refresh; }

    // Rounded up, so that it is a limit; the 0.1 forgives a screen that runs at 59.9 Hz.
    static int RefreshesPerPicture(int fps) { return Math.Max(2, (int)Math.Ceiling(1000.0 / fps / refresh - 0.1)); }

    // The one thread that paces all browsers: does what is due, then sleeps until the next thing is.
    static void Run()
    {
        IntPtr timer = CreateWaitableTimerEx(IntPtr.Zero, null, HighResolution, TimerAccess);
        var wait = new IntPtr[] { changed.SafeWaitHandle.DangerousGetHandle(), timer };
        while (true)
        {
            double next = double.MaxValue;
            ReadRefresh(Now);
            lock (gate)
            {
                TakeOrders();
                round.Clear(); round.AddRange(targets.Values); // Step may remove targets
                foreach (Target t in round)
                {
                    double now = Now;
                    try { if (t.Due <= now) Step(t, now); }
                    catch (Exception ex) { Fail(t, ex.Message, now); } // never take the dashboard down
                    if (!t.Dropped) next = Math.Min(next, t.Due);
                }
            }
            if (next == double.MaxValue) { changed.WaitOne(); continue; }
            double ms = next - Now;
            if (ms <= 0) continue;
            long due = -(long)(ms * 10000); // negative: from now, in units of 100 ns
            SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
            // The time limit is only a safety net, should the timer ever fail.
            WaitForMultipleObjects(2, wait, false, (uint)ms + 100);
        }
    }

    static void Step(Target t, double now)
    {
        if (t.State == IntPtr.Zero)
        {
            t.Due = double.MaxValue;
            if (t.Looking) return;
            t.Looking = true;
            ThreadPool.QueueUserWorkItem(delegate { Search(t); });
            return;
        }
        if (t.Resting) Wake(t, now); else Look(t, now);
    }

    static void Wake(Target t, double now)
    {
        long passed = RefreshBefore(now);
        if (now - TimeOf(passed) > LatestWake && t.Skipped < 2)
        {
            // The PC was too busy to let us run in time. Waking now would let two signals out.
            t.Skipped++; t.Due = TimeOf(passed + 1) + AfterRefresh;
            return;
        }
        t.Skipped = 0;
        int e = 0;
        if (t.Held) e = NtChangeThreadState(t.SignalState, t.Signal, Resume, IntPtr.Zero, UIntPtr.Zero, 0);
        if (t.Paused && e == 0) e = NtChangeProcessState(t.State, t.Gpu, Resume, IntPtr.Zero, UIntPtr.Zero, 0);
        if (Ended(t, now)) return;
        if (e != 0) { Fail(t, "could not wake the gpu-process, error " + e.ToString("X"), now); return; }
        t.Resting = t.Paused = t.Held = false;
        t.WokeAt = now; t.Quiet = -1; // the first look only reads the counter

        // Wakes lie on a fixed grid of refreshes, so small delays never add up. Each browser has its own quarter of
        // the grid, so that four games do not all draw at the same moment.
        int every = RefreshesPerPicture(t.Fps);
        long next = passed + 2, offset = every * (t.Slot % 4) / 4;
        next += ((offset - next) % every + every) % every;
        t.NextWake = TimeOf(next) + AfterRefresh;
        t.HoldAt = TimeOf(passed + (long)Math.Ceiling(ShortestRun / refresh)) - BeforeRefresh;
        t.EndAt = t.Signal == IntPtr.Zero ? Math.Min(TimeOf(passed) + LongestBlindRun, t.NextWake - LookEvery) : t.NextWake - LookEvery;
        t.Due = t.HoldAt - 2 * LookEvery;
        if (now - t.LimitedSince > 10000) t.Retry = FirstRetry; // it works, so forget earlier failures
    }

    static void Look(Target t, double now)
    {
        ulong cycles;
        if (Ended(t, now)) return;
        if (!QueryProcessCycleTime(t.Gpu, out cycles)) { Fail(t, "could not read the gpu-process", now); return; }
        t.Quiet = t.Quiet < 0 || cycles - t.Cycles >= QuietCycles ? 0 : t.Quiet + 1;
        t.Cycles = cycles;

        bool signalled = now >= t.HoldAt - 0.3, over = now >= t.EndAt;
        int e = 0;
        if (signalled && t.Quiet >= 2 || over && t.Signal == IntPtr.Zero)
        {
            e = NtChangeProcessState(t.State, t.Gpu, Pause, IntPtr.Zero, UIntPtr.Zero, 0);
            t.Paused = t.Resting = e == 0;
        }
        else if (signalled && !t.Held && t.Signal != IntPtr.Zero)
        {
            e = NtChangeThreadState(t.SignalState, t.Signal, Pause, IntPtr.Zero, UIntPtr.Zero, 0);
            t.Held = e == 0;
        }
        if (e != 0) { Fail(t, "could not pause the gpu-process, error " + e.ToString("X"), now); return; }
        if (over) t.Resting = true; // still busy: leave it running, the next wake only lets the next signal out
        if (t.Resting) { t.Awake += (now - t.WokeAt - t.Awake) / 8; t.Due = t.NextWake; }
        else t.Due = now < t.HoldAt ? Math.Min(now + LookEvery, t.HoldAt) : now + LookEvery;
    }

    static bool Ended(Target t, double now)
    {
        if (WaitForSingleObject(t.Gpu, 0) != 0) return false;
        // While its browser goes on, the game has lost its picture and says so. Noted, to find out why.
        if (t.BrowserHandle != IntPtr.Zero && WaitForSingleObject(t.BrowserHandle, 0) != 0) Diary.Note("the graphics process of Chrome " + t.Browser + " ended while its game was on show (" + t.Fps + " pictures a second, " + (t.Paused ? "paused" : t.Held ? "held" : "running") + ")");
        t.Retry = FirstRetry; // Chrome starts a new one by itself; look for it soon
        Fail(t, "the gpu-process ended", now);
        return true;
    }

    // Finds the gpu-process on a worker thread, as this can take a while on a busy PC.
    static void Search(Target t)
    {
        IntPtr browser = IntPtr.Zero, gpu = IntPtr.Zero, state = IntPtr.Zero, signal = IntPtr.Zero, signalState = IntPtr.Zero;
        uint gpuPid = 0; string problem = null; bool gone = false;
        try
        {
            browser = OpenProcess(Synchronize | QueryLimited, false, t.Browser);
            if (browser == IntPtr.Zero)
            {
                gone = Marshal.GetLastWin32Error() == InvalidParameter; // how Windows says there is no such process
                problem = "no access to the browser";
            }
            else if (WaitForSingleObject(browser, 0) == 0) gone = true;
            else
            {
                gpu = FindGpuProcess(t.Browser, browser, out gpuPid, out problem);
                if (gpu != IntPtr.Zero)
                {
                    int e = NtCreateProcessStateChange(out state, AllAccess, IntPtr.Zero, gpu, 0);
                    if (e != 0) { state = IntPtr.Zero; problem = "no permission to pause, error " + e.ToString("X"); }
                    signal = FindSignalThread(gpuPid);
                    if (signal != IntPtr.Zero && NtCreateThreadStateChange(out signalState, AllAccess, IntPtr.Zero, signal, 0) != 0)
                    {
                        signalState = IntPtr.Zero; Close(ref signal);
                    }
                    // Probably Chrome is still starting. Give it a few seconds at full speed before doing without.
                    if (signal == IntPtr.Zero && t.Retry <= 2 * FirstRetry) { Close(ref state); problem = "the gpu-process is still starting"; }
                }
            }
        }
        catch (Exception ex) { problem = ex.Message; Close(ref state); }

        lock (gate)
        {
            t.Looking = false;
            double now = Now;
            if (t.Dropped) { }                     // released while we were searching
            else if (gone) { lock (wanted) wanted.Remove(t.Browser); Drop(t); }
            else if (state == IntPtr.Zero) Fail(t, problem, now);
            else
            {
                Close(ref t.BrowserHandle);
                t.BrowserHandle = browser; t.Gpu = gpu; t.State = state; t.Signal = signal; t.SignalState = signalState; t.GpuPid = gpuPid;
                t.Problem = null; t.LimitedSince = now; t.Awake = 0;
                t.Resting = true; t.Due = now; // "resting" without being paused: the first wake starts the rhythm
                browser = gpu = state = signal = signalState = IntPtr.Zero; // the target owns them now
            }
        }
        Close(ref signalState); Close(ref signal); Close(ref state); Close(ref gpu); Close(ref browser);
        changed.Set();
    }

    // Returns an open handle to the thread that waits for the screen refresh, or zero. Chrome names its threads.
    static IntPtr FindSignalThread(uint gpuPid)
    {
        IntPtr list = CreateToolhelp32Snapshot(4, 0);
        if (list == new IntPtr(-1)) return IntPtr.Zero;
        try
        {
            var e = new ThreadEntry(); e.Size = (uint)Marshal.SizeOf(typeof(ThreadEntry));
            for (bool more = Thread32First(list, ref e); more; more = Thread32Next(list, ref e))
            {
                if (e.Process != gpuPid) continue;
                IntPtr h = OpenThread(ThreadQueryLimited | ThreadSuspendResume | ThreadSetInformation, false, e.Id), name;
                if (h == IntPtr.Zero) continue;
                if (GetProcessIdOfThread(h) == gpuPid && GetThreadDescription(h, out name) >= 0)
                {
                    bool right = Marshal.PtrToStringUni(name) == SignalThread;
                    LocalFree(name);
                    if (right) return h;
                }
                CloseHandle(h);
            }
        }
        finally { CloseHandle(list); }
        return IntPtr.Zero;
    }

    // Returns an open handle to the chrome.exe gpu-process started by this browser, or zero. Everything is checked on
    // the opened process itself, because a process id from the list may belong to another program a moment later.
    static IntPtr FindGpuProcess(uint browserPid, IntPtr browser, out uint gpuPid, out string problem)
    {
        gpuPid = 0; problem = "no gpu-process found, or no access to it";
        long browserBorn, unused1, unused2, unused3;
        if (!GetProcessTimes(browser, out browserBorn, out unused1, out unused2, out unused3)) { problem = "no access to the browser"; return IntPtr.Zero; }

        IntPtr best = IntPtr.Zero; long bestBorn = long.MaxValue;
        foreach (uint pid in ChromeChildren(browserPid))
        {
            IntPtr h = OpenProcess(Synchronize | QueryLimited, false, pid);
            if (h == IntPtr.Zero) continue;
            long born;
            // Chrome now and then starts a second, short-lived gpu-process to examine the graphics card; the
            // oldest one is the one that draws.
            bool right = GetProcessTimes(h, out born, out unused1, out unused2, out unused3) && born >= browserBorn && born < bestBorn
                && WaitForSingleObject(h, 0) != 0 && ParentOf(h) == browserPid && IsChrome(h) && IsGpuProcess(CommandLine(h));
            CloseHandle(h);
            if (!right) continue;
            h = OpenProcess(Synchronize | QueryLimited | SetInformation | SuspendResume, false, pid);
            if (h == IntPtr.Zero) { problem = "no access to the gpu-process, error " + Marshal.GetLastWin32Error(); continue; }
            long bornAgain;
            if (!GetProcessTimes(h, out bornAgain, out unused1, out unused2, out unused3) || bornAgain != born) { CloseHandle(h); continue; }
            if (best != IntPtr.Zero) CloseHandle(best);
            best = h; bestBorn = born; gpuPid = pid;
        }
        return best;
    }

    static List<uint> ChromeChildren(uint parent)
    {
        var pids = new List<uint>();
        IntPtr list = CreateToolhelp32Snapshot(2, 0);
        if (list == new IntPtr(-1)) return pids;
        try
        {
            var e = new ProcessEntry(); e.Size = (uint)Marshal.SizeOf(typeof(ProcessEntry));
            for (bool more = Process32First(list, ref e); more; more = Process32Next(list, ref e))
                if (e.Parent == parent && string.Equals(e.Name, "chrome.exe", StringComparison.OrdinalIgnoreCase)) pids.Add(e.Pid);
        }
        finally { CloseHandle(list); }
        return pids;
    }

    static uint ParentOf(IntPtr process)
    {
        BasicInfo info = new BasicInfo(); int size = Marshal.SizeOf(typeof(BasicInfo)), got;
        return NtQueryInformationProcess(process, 0, ref info, size, out got) == 0 ? (uint)info.Parent.ToInt64() : 0;
    }

    static bool IsChrome(IntPtr process)
    {
        var path = new StringBuilder(1024); uint length = 1024;
        return QueryFullProcessImageName(process, 0, path, ref length) && path.ToString().EndsWith("\\chrome.exe", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsGpuProcess(string commandLine)
    {
        const string kind = "--type=";
        int at = commandLine.IndexOf(kind, StringComparison.Ordinal);
        return at >= 0 && (commandLine + " ").Substring(at + kind.Length).StartsWith("gpu-process ", StringComparison.Ordinal);
    }

    static string CommandLine(IntPtr process)
    {
        const int size = 70000; // a command line has at most 32767 letters
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            int got;
            if (NtQueryInformationProcess(process, 60, buffer, size, out got) != 0) return "";
            int bytes = (ushort)Marshal.ReadInt16(buffer);          // a UNICODE_STRING: length, then a pointer to the text
            IntPtr text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            return text == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text, bytes / 2);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    const int Pause = 0, Resume = 1, InvalidParameter = 87;
    const uint Synchronize = 0x100000, QueryLimited = 0x1000, SuspendResume = 0x800, SetInformation = 0x200;
    const uint ThreadQueryLimited = 0x800, ThreadSuspendResume = 2, ThreadSetInformation = 0x20;
    const uint HighResolution = 2, TimerAccess = 0x1F0003, AllAccess = 0x1F0001;

    [StructLayout(LayoutKind.Sequential)]
    struct BasicInfo { public int ExitStatus; public IntPtr Peb, Affinity; public int Priority; public IntPtr Pid, Parent; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry
    {
        public uint Size, Usage, Pid; public IntPtr Heap; public uint Module, Threads, Parent; public int Priority; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ThreadEntry { public uint Size, Usage, Id, Process; public int Priority, Change; public uint Flags; }
    // The start of DWM_TIMING_INFO; the rest is not used. Times are in Stopwatch ticks.
    [StructLayout(LayoutKind.Explicit, Size = 292)]
    struct TimingInfo { [FieldOffset(0)] public uint Size; [FieldOffset(12)] public long RefreshPeriod; [FieldOffset(28)] public long LastRefresh; }

    [DllImport("ntdll.dll")] static extern int NtCreateProcessStateChange(out IntPtr state, uint access, IntPtr attributes, IntPtr process, ulong reserved);
    [DllImport("ntdll.dll")] static extern int NtChangeProcessState(IntPtr state, IntPtr process, int action, IntPtr extra, UIntPtr extraSize, ulong reserved);
    [DllImport("ntdll.dll")] static extern int NtCreateThreadStateChange(out IntPtr state, uint access, IntPtr attributes, IntPtr thread, ulong reserved);
    [DllImport("ntdll.dll")] static extern int NtChangeThreadState(IntPtr state, IntPtr thread, int action, IntPtr extra, UIntPtr extraSize, ulong reserved);
    [DllImport("dwmapi.dll")] static extern int DwmGetCompositionTimingInfo(IntPtr window, ref TimingInfo info);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int kind, ref BasicInfo info, int size, out int got);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int kind, IntPtr buffer, int size, out int got);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr process, out long created, out long ended, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint length);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint what, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32First(IntPtr list, ref ProcessEntry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32Next(IntPtr list, ref ProcessEntry e);
    [DllImport("kernel32.dll")] static extern bool Thread32First(IntPtr list, ref ThreadEntry e);
    [DllImport("kernel32.dll")] static extern bool Thread32Next(IntPtr list, ref ThreadEntry e);
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern uint GetProcessIdOfThread(IntPtr thread);
    [DllImport("kernel32.dll")] static extern int GetThreadDescription(IntPtr thread, out IntPtr name);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerEx(IntPtr security, string name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr call, IntPtr arg, bool wakePc);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint ms);
}
