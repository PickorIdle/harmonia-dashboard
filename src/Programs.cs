// Which Chrome programs run, and with what command line. Asked from each program directly: the usual service for this (WMI)
// is slow, and sometimes does not answer for minutes, while the dashboard would stand still.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

static class Programs
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr buffer, int size, out int used);
    const uint LimitedInformation = 0x1000;
    const int CommandLine = 60;              // from Windows 8.1 on

    // The main programs only, not Chrome's helpers.
    public static List<KeyValuePair<uint, string>> Chromes()
    {
        var found = new List<KeyValuePair<uint, string>>();
        foreach (Process p in Process.GetProcessesByName("chrome"))
            using (p)
            {
                string line = LineOf((uint)p.Id);
                if (line != null && line.IndexOf("--type=") < 0) found.Add(new KeyValuePair<uint, string>((uint)p.Id, line));
            }
        return found;
    }

    static string LineOf(uint pid)
    {
        IntPtr process = OpenProcess(LimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null; // just ended, or not ours
        IntPtr buffer = IntPtr.Zero;
        try
        {
            int size; NtQueryInformationProcess(process, CommandLine, IntPtr.Zero, 0, out size);
            if (size <= 0 || size > 1 << 20) return null;
            buffer = Marshal.AllocHGlobal(size);
            if (NtQueryInformationProcess(process, CommandLine, buffer, size, out size) != 0) return null;
            // A length in bytes, and then where the text is.
            int bytes = (ushort)Marshal.ReadInt16(buffer); IntPtr text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            return text == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text, bytes / 2);
        }
        finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); CloseHandle(process); }
    }
}
