using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

// Reads the computer's numbers by asking the operating system directly: no program is started for any of them and no
// network drive is asked anything. null = could not be read. Used by the window and by chilli-cli.
static class SystemReader
{
    public static SystemNow Now((long Busy, long Total)? cpuBefore, (long Busy, long Total)? cpuNow)
    {
        var s = new SystemNow
        {
            Cores = Environment.ProcessorCount,
            CpuPercent = SystemStats.CpuPercent(cpuBefore, cpuNow),
            Processor = Processor(),
        };
        Try(() => Memory(s));
        Try(() => s.Disks = Disks());
        Try(() => Battery(s));
        return s;
    }

    // charge in percent, null = unknown
    public static int? BatteryNow()
    {
        var s = new SystemNow();
        Try(() => Battery(s));
        return s.BatteryPercent;
    }

    static void Try(Action read)
    {
        try
        {
            read();
        }
        catch { } // what cannot be read is left out
    }

    static T Or<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch
        {
            return default;
        }
    }

#if MAC
    const string Startup = "Startup disk";
    const int MaxDiskName = 60;

    public static (long Busy, long Total)? CpuTicks()
    {
        return Or<(long, long)?>(() => MacNative.chilli_cpu(out long busy, out long total) == 0 ? (busy, total) : null);
    }

    static void Memory(SystemNow s)
    {
        long total = MacNative.chilli_number("hw.memsize");
        var v = new long[4];
        if (total > 0)
            s.MemoryTotal = total;
        if (MacNative.chilli_vm(v) == 0)
            s.MemoryUsed = SystemStats.MacUsed(v[0], v[1], v[2], v[3]);
        s.Pressure = SystemStats.PressureName(MacNative.chilli_number("kern.memorystatus_vm_pressure_level"));
        if (MacNative.chilli_swap(out long used, out long swap) == 0)
            (s.SwapUsed, s.SwapTotal) = (used, swap);
    }

    static List<DiskNow> Disks()
    {
        var list = new List<DiskNow>();
        foreach (var d in MacNative.Disks())
        {
            string name = d.Mount == "/" ? Startup : TextClean.Clean(Path.GetFileName(d.Mount), MaxDiskName);
            string plain = d.Mount == "/" ? Startup : "Disk " + (list.Count + 1);
            list.Add(new DiskNow(name, plain, d.Total, Math.Max(0, d.Total - d.Free)));
        }
        return list;
    }

    static void Battery(SystemNow s)
    {
        if (MacNative.chilli_battery(out int percent, out int state) != 0)
            return;
        s.BatteryPercent = Math.Clamp(percent, 0, 100);
        s.BatteryState =
            state == 1 ? "charging"
            : state == 2 ? "plugged in"
            : "on battery";
    }

    public static LowMemory.Level MemoryLevel()
    {
        return Or(() => (LowMemory.Level?)LowMemory.Mac(MacNative.chilli_number("kern.memorystatus_vm_pressure_level")))
            ?? LowMemory.Level.Between;
    }

    public static ProcTime Time(int pid)
    {
        return Or(
            () =>
                MacNative.chilli_usage(pid, out long cpu, out long start) == 0
                    ? new ProcTime(cpu, DateTime.UnixEpoch.AddTicks(start * 10))
                    : null
        );
    }

    public static string Processor()
    {
        return Or(() => MacNative.SystemText("machdep.cpu.brand_string"));
    }

    public static string OsName()
    {
        string v = Or(() => MacNative.SystemText("kern.osproductversion"));
        return v == null ? "macOS" : "macOS " + v;
    }

    public static string Model()
    {
        return Or(() => MacNative.Model() ?? MacNative.SystemText("hw.model"));
    }

    // on Apple silicon the graphics processor is part of the chip
    public static string Graphics()
    {
        int cores = Or(MacNative.chilli_gpu_cores);
        string chip = Processor();
        return cores > 0 && chip != null ? chip + " (" + cores + " cores)" : null;
    }

    public static TimeSpan? Uptime()
    {
        long seconds = Or<long?>(() => MacNative.chilli_uptime()) ?? -1;
        return seconds < 0 ? null : TimeSpan.FromSeconds(seconds);
    }
#else
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength,
            dwMemoryLoad;
        public ulong ullTotalPhys,
            ullAvailPhys,
            ullTotalPageFile,
            ullAvailPageFile,
            ullTotalVirtual,
            ullAvailVirtual,
            ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus,
            BatteryFlag,
            BatteryLifePercent,
            SystemStatusFlag;
        public int BatteryLifeTime,
            BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ENUM_PAGE_FILE_INFORMATION
    {
        public uint cb,
            Reserved;
        public UIntPtr TotalSize,
            TotalInUse,
            PeakUsage;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    delegate bool PageFileCallback(IntPtr context, ref ENUM_PAGE_FILE_INFORMATION info, IntPtr name);

    [DllImport("kernel32")]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [DllImport("kernel32")]
    static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32")]
    static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("psapi", EntryPoint = "EnumPageFilesW")]
    static extern bool EnumPageFiles(PageFileCallback callback, IntPtr context);

    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    static extern bool EnumDisplayDevices(string device, int index, ref DISPLAY_DEVICE info, int flags);

    const int PrimaryDisplay = 4,
        NoBattery = 128,
        UnknownByte = 255,
        Charging = 8,
        Windows11Build = 22000;

    public static (long Busy, long Total)? CpuTicks()
    {
        // the kernel's time includes the idle time
        return Or<(long, long)?>(
            () => GetSystemTimes(out long idle, out long kernel, out long user) ? (kernel + user - idle, kernel + user) : null
        );
    }

    static MEMORYSTATUSEX? Status()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? m : null;
    }

    static void Memory(SystemNow s)
    {
        if (Status() is MEMORYSTATUSEX m)
        {
            s.MemoryTotal = (long)m.ullTotalPhys;
            s.MemoryUsed = (long)(m.ullTotalPhys - m.ullAvailPhys);
            s.CommitLimit = (long)m.ullTotalPageFile;
            s.Committed = (long)(m.ullTotalPageFile - m.ullAvailPageFile);
        }
        long used = 0,
            total = 0,
            page = Environment.SystemPageSize;
        bool read = EnumPageFiles(
            (IntPtr context, ref ENUM_PAGE_FILE_INFORMATION info, IntPtr name) =>
            {
                total += (long)info.TotalSize.ToUInt64() * page;
                used += (long)info.TotalInUse.ToUInt64() * page;
                return true;
            },
            IntPtr.Zero
        );
        if (read)
            (s.SwapUsed, s.SwapTotal) = (used, total);
    }

    static List<DiskNow> Disks()
    {
        var list = new List<DiskNow>();
        foreach (var d in DriveInfo.GetDrives())
            Try(() =>
            {
                // the type is asked first: it is known without reaching a mapped network drive, which is never touched
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable || !d.IsReady || d.TotalSize <= 0)
                    return;
                string name = d.Name.TrimEnd('\\');
                list.Add(new DiskNow(name, name, d.TotalSize, d.TotalSize - d.TotalFreeSpace));
            });
        return list;
    }

    static void Battery(SystemNow s)
    {
        if (
            !GetSystemPowerStatus(out var p)
            || p.BatteryFlag == UnknownByte
            || (p.BatteryFlag & NoBattery) != 0
            || p.BatteryLifePercent > 100
        )
            return;
        s.BatteryPercent = p.BatteryLifePercent;
        s.BatteryState =
            (p.BatteryFlag & Charging) != 0 ? "charging"
            : p.ACLineStatus == 1 ? "plugged in"
            : p.ACLineStatus == 0 ? "on battery"
            : null;
    }

    public static LowMemory.Level MemoryLevel()
    {
        return Or(
                () =>
                    Status() is MEMORYSTATUSEX m
                        ? (LowMemory.Level?)
                            LowMemory.Windows(
                                (long)m.ullAvailPhys,
                                (long)m.ullTotalPhys,
                                (long)(m.ullTotalPageFile - m.ullAvailPageFile),
                                (long)m.ullTotalPageFile
                            )
                        : null
            ) ?? LowMemory.Level.Between;
    }

    public static ProcTime Time(int pid)
    {
        return Or(() =>
        {
            using (var p = Process.GetProcessById(pid))
                return new ProcTime(p.TotalProcessorTime.Ticks * 100, p.StartTime.ToUniversalTime());
        });
    }

    static string Registry(string key, string value)
    {
        return Or(() => (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, value, null) as string)?.Trim());
    }

    public static string Processor()
    {
        return Registry(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
    }

    public static string OsName()
    {
        var v = Environment.OSVersion.Version;
        return (v.Build >= Windows11Build ? "Windows 11" : "Windows " + v.Major) + " (build " + v.Build + ")";
    }

    public static string Model()
    {
        const string Bios = @"HARDWARE\DESCRIPTION\System\BIOS";
        string maker = Registry(Bios, "SystemManufacturer"),
            product = Registry(Bios, "SystemProductName");
        return product == null ? null
            : maker == null || product.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? product
            : maker + " " + product;
    }

    public static string Graphics()
    {
        return Or(() =>
        {
            var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (int i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
                if ((d.StateFlags & PrimaryDisplay) != 0)
                    return d.DeviceString;
            return null;
        });
    }

    public static TimeSpan? Uptime()
    {
        return TimeSpan.FromMilliseconds(Environment.TickCount64);
    }
#endif
}
