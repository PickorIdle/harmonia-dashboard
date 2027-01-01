using System;
using System.Drawing;
using System.Runtime.InteropServices;

// Clicks one spot in a Chrome window that may be outside the screen, without touching the mouse or the keyboard.
static class Clicker
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll")] static extern bool LockSetForegroundWindow(uint how);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    const uint WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, LOCK = 1, UNLOCK = 2, ABORTIFHUNG = 2;

    // inPicture: a point in a picture of the whole window, as PrintWindow makes it. True means the click was sent, not
    // that the page did something with it: look at the next picture for that. Takes a few ms, at most 2 s with a busy Chrome.
    public static bool At(IntPtr window, Point inPicture)
    {
        RECT whole, page;
        // The page of a hidden window ignores clicks, so do not pretend.
        if (!IsWindow(window) || !IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out whole)) return false;
        if (inPicture.X < 0 || inPicture.Y < 0 || inPicture.X >= whole.R - whole.L || inPicture.Y >= whole.B - whole.T) return false;
        // Chrome keeps the page in a child window of its own, so a click there can never land on the title bar.
        IntPtr child = IntPtr.Zero;
        do { child = FindWindowEx(window, child, "Chrome_RenderWidgetHostHWND", null); }
        while (child != IntPtr.Zero && !IsWindowVisible(child));
        if (child == IntPtr.Zero || !GetWindowRect(child, out page)) return false;
        int x = whole.L + inPicture.X - page.L, y = whole.T + inPicture.Y - page.T;
        if (x < 0 || y < 0 || x >= page.R - page.L || y >= page.B - page.T) return false;
        IntPtr spot = (IntPtr)(y << 16 | x), answer;

        // Chrome brings its window to the front on every click. Windows refuses that while someone is typing, but not
        // when the PC was left alone for a while or the dashboard itself is in front. The lock closes that gap.
        IntPtr front = GetForegroundWindow();
        bool locked = LockSetForegroundWindow(LOCK);
        try
        {
            // Sent, not posted: when these return, Chrome has tried to come to the front, and the lock can go.
            SendMessageTimeout(child, WM_MOUSEMOVE, IntPtr.Zero, spot, ABORTIFHUNG, 500, out answer);
            bool taken = SendMessageTimeout(child, WM_LBUTTONDOWN, (IntPtr)1, spot, ABORTIFHUNG, 1000, out answer) != IntPtr.Zero;
            if (!taken) return PostMessage(child, WM_LBUTTONUP, IntPtr.Zero, spot); // it may still get the press later, so never leave the button down
            if (SendMessageTimeout(child, WM_LBUTTONUP, IntPtr.Zero, spot, ABORTIFHUNG, 500, out answer) == IntPtr.Zero) PostMessage(child, WM_LBUTTONUP, IntPtr.Zero, spot);
            return true;
        }
        finally
        {
            if (locked) LockSetForegroundWindow(UNLOCK);
            // Should Chrome get through after all, give the keyboard back at once.
            if (front != window && front != IntPtr.Zero && GetForegroundWindow() == window) SetForegroundWindow(front);
        }
    }
}
