// Chrome puts itself in front when it starts, also when its window is outside the screen. The keyboard would then go to a
// game nobody sees. For a game that is opened out of sight, this gives it back at once to the window that was in use.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static class Front
{
    delegate void Changed(IntPtr hook, uint ev, IntPtr h, int part, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint from, uint to, IntPtr module, Changed call, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool LockSetForegroundWindow(uint how);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool on);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    const uint Foreground = 3, OutOfContext = 0, Lock = 1, Unlock = 2;

    static readonly Dictionary<uint, DateTime> quiet = new Dictionary<uint, DateTime>(); // process, and until when it may not come forward
    static readonly Changed call = Noticed;  // kept here, or it would be cleaned up while Windows still uses it
    static IntPtr hook = IntPtr.Zero, inUse = IntPtr.Zero;
    static bool locked;
    public static int GivenBack { get; private set; }

    // Just before a game is started out of sight. Call from the window thread: Windows reports the changes there.
    public static void Before()
    {
        if (hook == IntPtr.Zero) hook = SetWinEventHook(Foreground, Foreground, IntPtr.Zero, call, 0, 0, OutOfContext);
        IntPtr now = GetForegroundWindow(); if (now != IntPtr.Zero && !IsQuiet(now)) inUse = now;
        // Often Windows lets us forbid it altogether, for example when the dashboard itself is in front.
        if (!locked) locked = LockSetForegroundWindow(Lock);
    }

    public static void Started(uint pid) { quiet[pid] = DateTime.Now.AddSeconds(60); }

    // The user asked for this game after all, or it is closed.
    public static void Free(uint pid) { quiet.Remove(pid); }

    // From the timer: takes the lock away again once the game has had time to start.
    public static void Tick(bool starting)
    {
        if (locked && !starting) { LockSetForegroundWindow(Unlock); locked = false; }
        if (IsQuiet(GetForegroundWindow())) GiveBack(); // in case a change was not reported
    }

    static bool IsQuiet(IntPtr h)
    {
        uint pid; DateTime until;
        if (h == IntPtr.Zero || quiet.Count == 0) return false;
        GetWindowThreadProcessId(h, out pid);
        return quiet.TryGetValue(pid, out until) && DateTime.Now < until;
    }

    static void Noticed(IntPtr hook, uint ev, IntPtr h, int part, int child, uint thread, uint time)
    {
        if (IsQuiet(h)) GiveBack(); else if (h != IntPtr.Zero) inUse = h;
    }

    static void GiveBack()
    {
        if (!IsWindow(inUse)) return;
        IntPtr thief = GetForegroundWindow();
        if (!IsQuiet(thief)) return;
        if (locked) { LockSetForegroundWindow(Unlock); locked = false; } // it holds for us too
        SetForegroundWindow(inUse);
        if (GetForegroundWindow() == thief)
        {
            // Windows only allows this to the program in front, so join that one for a moment.
            uint pid, them = GetWindowThreadProcessId(thief, out pid), us = GetCurrentThreadId();
            if (AttachThreadInput(us, them, true)) { SetForegroundWindow(inUse); AttachThreadInput(us, them, false); }
        }
        if (GetForegroundWindow() != thief) GivenBack++;
    }
}
