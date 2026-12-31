<#
.SYNOPSIS
  Runs a command inside a Windows job object and reports what the whole process tree used: wall time, CPU time
  (user and kernel, every child process included), peak committed memory, peak working set (sampled every 20 ms)
  and the number of processes. The command's output is returned too, so callers can read the tool's own phases.
  It also samples the whole machine: CPU time all cores spent busy during the run, less what the machine used while
  idle in the second before it (MachineCpuMs; this also counts work outside the job, such as a WSL 2 VM or Store
  Python test hosts), average cores in use (AvgCores = MachineCpuMs / wall time), the busiest 240 ms window in cores
  (PeakCores) and the average clock speed of the busy cores (AvgClockMhz, from the % Processor Performance counter
  times the base clock).
.EXAMPLE
  ./bench/Measure-Run.ps1 -FilePath dotnet-mutate.exe -ArgumentList 'run','--project','.' -WorkingDirectory samples/Calculator/csharp/Calculator
#>
param(
    [Parameter(Mandatory)] [string] $FilePath,
    [string[]] $ArgumentList = @(),
    [string] $WorkingDirectory = (Get-Location).Path,
    [hashtable] $Environment = @{},
    # Read stdout and throw it away (large outputs); stderr is still returned.
    [switch] $DiscardOutput
)

if (-not ('MutateBench.JobRunner' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MutateBench
{
    public sealed class RunResult
    {
        public double WallMs, UserCpuMs, KernelCpuMs, PeakCommitMb, PeakProcessCommitMb, PeakWorkingSetMb;
        // Machine-wide: CPU time every core spent busy during the run, minus what the machine used while idle just
        // before it (so it also counts work outside the job, such as a WSL 2 VM or Store Python test hosts); the busiest
        // 250 ms window, in cores; the average clock speed of the busy cores.
        public double MachineCpuMs, BaselineCores, AvgCores, PeakCores, AvgClockMhz, BaseClockMhz;
        public int LogicalProcessors;
        public int Processes, ExitCode;
        public string Output;
    }

    /// <summary>Samples GetSystemTimes every 20 ms and the processor performance counter every 250 ms.</summary>
    public sealed class MachineSampler : IDisposable
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);
        [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);

        [StructLayout(LayoutKind.Explicit)]
        struct CounterValue { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }

        static long Busy() { long idle, kernel, user; GetSystemTimes(out idle, out kernel, out user); return kernel + user - idle; }

        readonly Thread thread;
        volatile bool stop;
        long startBusy, endBusy;
        readonly Stopwatch watch = new Stopwatch();
        double peakCores, clockWeighted, clockWeight;
        IntPtr query, performance, utility;

        public static double BaseMhz()
        {
            object mhz = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null);
            return mhz == null ? 0 : Convert.ToDouble(mhz);
        }

        /// <summary>Cores the machine keeps busy with nothing measured running, over <paramref name="ms"/>.</summary>
        public static double Baseline(int ms)
        {
            long before = Busy();
            var w = Stopwatch.StartNew();
            Thread.Sleep(ms);
            return (Busy() - before) / 10000.0 / w.Elapsed.TotalMilliseconds;
        }

        public MachineSampler()
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) == 0)
            {
                PdhAddEnglishCounter(query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out performance);
                PdhAddEnglishCounter(query, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out utility);
                PdhCollectQueryData(query);
            }
            else query = IntPtr.Zero;
            startBusy = Busy();
            watch.Start();
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        void Loop()
        {
            long windowBusy = startBusy;
            double windowStart = 0;
            int tick = 0;
            while (!stop)
            {
                Thread.Sleep(20);
                if (++tick % 12 != 0) continue; // 240 ms windows
                long busy = Busy();
                double now = watch.Elapsed.TotalMilliseconds;
                double cores = (busy - windowBusy) / 10000.0 / (now - windowStart);
                if (cores > peakCores) peakCores = cores;
                windowBusy = busy;
                windowStart = now;
                if (query != IntPtr.Zero && PdhCollectQueryData(query) == 0)
                {
                    CounterValue perf, util;
                    if (PdhGetFormattedCounterValue(performance, 0x200, IntPtr.Zero, out perf) == 0 &&
                        PdhGetFormattedCounterValue(utility, 0x200, IntPtr.Zero, out util) == 0 && perf.Status == 0)
                    {
                        // Weight each window's clock by how busy the machine was, so idle windows don't pull it down.
                        double weight = Math.Max(cores, 0.01);
                        clockWeighted += perf.Value * weight;
                        clockWeight += weight;
                    }
                }
            }
        }

        public void Finish(RunResult result, double baselineCores)
        {
            stop = true;
            thread.Join();
            endBusy = Busy();
            watch.Stop();
            double ms = watch.Elapsed.TotalMilliseconds;
            double busyMs = (endBusy - startBusy) / 10000.0;
            result.BaselineCores = baselineCores;
            result.MachineCpuMs = Math.Max(0, busyMs - baselineCores * ms);
            result.AvgCores = result.MachineCpuMs / ms;
            result.PeakCores = Math.Max(0, peakCores - baselineCores);
            result.BaseClockMhz = BaseMhz();
            result.AvgClockMhz = clockWeight > 0 ? result.BaseClockMhz * clockWeighted / clockWeight / 100.0 : 0;
            result.LogicalProcessors = Environment.ProcessorCount;
        }

        public void Dispose() { if (query != IntPtr.Zero) PdhCloseQuery(query); query = IntPtr.Zero; }
    }

    public static class JobRunner
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BasicAccounting { public long TotalUserTime, TotalKernelTime, ThisPeriodUserTime, ThisPeriodKernelTime; public uint TotalPageFaults, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses; }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimit { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }

        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong a, b, c, d, e, f; }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimit { public BasicLimit Basic; public IoCounters Io; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int infoClass, out BasicAccounting info, int length, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int infoClass, out ExtendedLimit info, int length, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int infoClass, IntPtr info, int length, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
        [DllImport("psapi.dll", EntryPoint = "GetProcessMemoryInfo")] static extern bool GetMemoryInfo(IntPtr process, out MemoryCounters counters, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryCounters { public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage; }

        static List<uint> Pids(IntPtr job)
        {
            const int size = 8 + 4096 * 8;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            var pids = new List<uint>();
            try
            {
                if (QueryInformationJobObject(job, 3, buffer, size, IntPtr.Zero))
                {
                    int count = Marshal.ReadInt32(buffer, 4);
                    for (int i = 0; i < count; i++) pids.Add((uint)Marshal.ReadIntPtr(buffer, 8 + i * IntPtr.Size).ToInt64());
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return pids;
        }

        static long WorkingSet(IntPtr job)
        {
            long total = 0;
            foreach (uint pid in Pids(job))
            {
                IntPtr handle = OpenProcess(0x1000 | 0x0010, false, pid); // QUERY_LIMITED_INFORMATION | VM_READ
                if (handle == IntPtr.Zero) continue;
                MemoryCounters counters;
                if (GetMemoryInfo(handle, out counters, Marshal.SizeOf(typeof(MemoryCounters)))) total += (long)counters.WorkingSetSize.ToUInt64();
                CloseHandle(handle);
            }
            return total;
        }

        public static RunResult Run(ProcessStartInfo info, bool discardOutput)
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            var output = new System.Text.StringBuilder();
            double baselineCores = MachineSampler.Baseline(1000);
            var machine = new MachineSampler();
            var watch = Stopwatch.StartNew();
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.Start();
                AssignProcessToJobObject(job, process.Handle);
                System.Threading.Tasks.Task discarding = null;
                if (discardOutput) discarding = process.StandardOutput.BaseStream.CopyToAsync(System.IO.Stream.Null);
                else process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                long peakWorkingSet = 0;
                while (!process.WaitForExit(20)) peakWorkingSet = Math.Max(peakWorkingSet, WorkingSet(job));
                watch.Stop();
                // A process that the tool leaves behind can hold the output open: its time is not the tool's, so this wait is short.
                System.Threading.Tasks.Task.Run(() => process.WaitForExit()).Wait(2000);
                if (discarding != null) discarding.Wait(2000);
                // Children the tool left to shut down on their own still count; wait for them briefly.
                for (int i = 0; i < 250 && Pids(job).Count > 0; i++) { peakWorkingSet = Math.Max(peakWorkingSet, WorkingSet(job)); Thread.Sleep(20); }
                BasicAccounting accounting;
                QueryInformationJobObject(job, 1, out accounting, Marshal.SizeOf(typeof(BasicAccounting)), IntPtr.Zero);
                ExtendedLimit limits;
                QueryInformationJobObject(job, 9, out limits, Marshal.SizeOf(typeof(ExtendedLimit)), IntPtr.Zero);
                CloseHandle(job);
                string text;
                lock (output) text = output.ToString();
                var result = new RunResult
                {
                    WallMs = watch.Elapsed.TotalMilliseconds,
                    UserCpuMs = accounting.TotalUserTime / 10000.0,
                    KernelCpuMs = accounting.TotalKernelTime / 10000.0,
                    PeakCommitMb = limits.PeakJobMemoryUsed.ToUInt64() / 1048576.0,
                    PeakProcessCommitMb = limits.PeakProcessMemoryUsed.ToUInt64() / 1048576.0,
                    PeakWorkingSetMb = peakWorkingSet / 1048576.0,
                    Processes = (int)accounting.TotalProcesses,
                    ExitCode = process.ExitCode,
                    Output = text,
                };
                machine.Finish(result, baselineCores);
                machine.Dispose();
                return result;
            }
        }
    }
}
'@
}

$info = [System.Diagnostics.ProcessStartInfo]::new($FilePath)
foreach ($argument in $ArgumentList) { $info.ArgumentList.Add($argument) }
$info.WorkingDirectory = (Resolve-Path $WorkingDirectory).Path
foreach ($key in $Environment.Keys) {
    if ($null -eq $Environment[$key]) { $info.Environment.Remove($key) | Out-Null } else { $info.Environment[$key] = [string]$Environment[$key] }
}

[MutateBench.JobRunner]::Run($info, $DiscardOutput.IsPresent)
