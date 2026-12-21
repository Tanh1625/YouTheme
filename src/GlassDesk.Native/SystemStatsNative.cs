using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace GlassDesk.Native;

/// <summary>
/// Lightweight Win32/CLR telemetry reader for CPU, clock speed, memory, battery, and network throughput.
/// </summary>
public sealed class SystemStatsNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint CallNtPowerInformation(
        int InformationLevel,
        IntPtr InputBuffer,
        int InputBufferLength,
        [Out] PROCESSOR_POWER_INFORMATION[] OutputBuffer,
        int OutputBufferLength);

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevCpu;

    private long _prevRxBytes;
    private long _prevTxBytes;
    private DateTime _prevNetSampleUtc;
    private bool _hasPrevNet;

    public double ReadCpuUsagePercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return 0;
        }

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasPrevCpu)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasPrevCpu = true;
            return 0;
        }

        ulong deltaIdle = idle - _prevIdle;
        ulong deltaKernel = kernel - _prevKernel;
        ulong deltaUser = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong totalSys = deltaKernel + deltaUser;
        if (totalSys == 0)
        {
            return 0;
        }

        double busy = totalSys > deltaIdle ? (double)(totalSys - deltaIdle) / totalSys * 100.0 : 0.0;
        return Math.Clamp(busy, 0.0, 100.0);
    }

    public double ReadCpuClockGHz()
    {
        try
        {
            int count = Math.Max(1, Environment.ProcessorCount);
            var buffer = new PROCESSOR_POWER_INFORMATION[count];
            int byteSize = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>() * count;
            uint status = CallNtPowerInformation(11, IntPtr.Zero, 0, buffer, byteSize);
            if (status == 0 && buffer[0].CurrentMhz > 0)
            {
                double avgMhz = 0;
                for (int i = 0; i < count; i++)
                {
                    avgMhz += buffer[i].CurrentMhz;
                }
                return Math.Round((avgMhz / count) / 1000.0, 2);
            }
        }
        catch
        {
            // Ignore fallback.
        }

        return 0;
    }

    public (double UsedGb, double TotalGb, double Percent) ReadMemory()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
        {
            return (0, 0, 0);
        }

        const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
        double total = mem.ullTotalPhys / bytesPerGb;
        double used = (mem.ullTotalPhys - mem.ullAvailPhys) / bytesPerGb;
        return (Math.Round(used, 1), Math.Round(total, 1), mem.dwMemoryLoad);
    }

    public (bool HasBattery, int Percent, bool IsCharging) ReadBattery()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            return (false, 0, false);
        }

        // 128 means no system battery; 255 means unknown.
        if ((status.BatteryFlag & 128) != 0 || status.BatteryLifePercent == 255)
        {
            return (false, 0, false);
        }

        bool isCharging = status.ACLineStatus == 1 || (status.BatteryFlag & 8) != 0;
        return (true, Math.Clamp((int)status.BatteryLifePercent, 0, 100), isCharging);
    }

    public (double DownKbps, double UpKbps) ReadNetworkKbps()
    {
        long totalRx = 0;
        long totalTx = 0;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var stats = nic.GetIPStatistics();
                totalRx += stats.BytesReceived;
                totalTx += stats.BytesSent;
            }
            catch
            {
                // Skip transient adapters.
            }
        }

        var now = DateTime.UtcNow;
        if (!_hasPrevNet)
        {
            _prevRxBytes = totalRx;
            _prevTxBytes = totalTx;
            _prevNetSampleUtc = now;
            _hasPrevNet = true;
            return (0, 0);
        }

        double elapsedSec = (now - _prevNetSampleUtc).TotalSeconds;
        if (elapsedSec <= 0.05)
        {
            return (0, 0);
        }

        double downKbps = Math.Max(0, (totalRx - _prevRxBytes) / 1024.0 / elapsedSec);
        double upKbps = Math.Max(0, (totalTx - _prevTxBytes) / 1024.0 / elapsedSec);

        _prevRxBytes = totalRx;
        _prevTxBytes = totalTx;
        _prevNetSampleUtc = now;

        return (downKbps, upKbps);
    }
}
