using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Skua.Core.Utils;

public static class MemoryUtils
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, UIntPtr minimumWorkingSetSize, UIntPtr maximumWorkingSetSize);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public static long GetWorkingSetMB()
    {
        try
        {
            using Process proc = Process.GetCurrentProcess();
            return proc.WorkingSet64 / (1024 * 1024);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Releases unused managed and native working-set pages to keep multi-client RAM footprint flat.
    /// </summary>
    public static void TrimWorkingSet(bool aggressive = false)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                if (aggressive)
                {
                    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: true);
                }
                else
                {
                    GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
                }

                IntPtr handle = GetCurrentProcess();
                EmptyWorkingSet(handle);
                SetProcessWorkingSetSize(handle, UIntPtr.MaxValue, UIntPtr.MaxValue);
            }
        }
        catch
        {
            // Suppress errors if run on non-Windows platforms or insufficient privileges
        }
    }
}
