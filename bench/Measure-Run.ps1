<#
.SYNOPSIS
  Runs a command inside a Windows job object and reports what the whole process tree used: wall time, CPU time
  (user and kernel, every child process included), peak committed memory, peak working set (sampled every 20 ms)
  and the number of processes. The command's output is returned too, so callers can read the tool's own phases.
.EXAMPLE
  ./bench/Measure-Run.ps1 -FilePath dotnet-mutate.exe -ArgumentList 'run','--project','.' -WorkingDirectory samples/Calculator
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
        public int Processes, ExitCode;
        public string Output;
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
                process.WaitForExit();
                watch.Stop();
                if (discarding != null) discarding.Wait();
                // Children the tool left to shut down on their own still count; wait for them briefly.
                for (int i = 0; i < 250 && Pids(job).Count > 0; i++) { peakWorkingSet = Math.Max(peakWorkingSet, WorkingSet(job)); Thread.Sleep(20); }
                BasicAccounting accounting;
                QueryInformationJobObject(job, 1, out accounting, Marshal.SizeOf(typeof(BasicAccounting)), IntPtr.Zero);
                ExtendedLimit limits;
                QueryInformationJobObject(job, 9, out limits, Marshal.SizeOf(typeof(ExtendedLimit)), IntPtr.Zero);
                CloseHandle(job);
                return new RunResult
                {
                    WallMs = watch.Elapsed.TotalMilliseconds,
                    UserCpuMs = accounting.TotalUserTime / 10000.0,
                    KernelCpuMs = accounting.TotalKernelTime / 10000.0,
                    PeakCommitMb = limits.PeakJobMemoryUsed.ToUInt64() / 1048576.0,
                    PeakProcessCommitMb = limits.PeakProcessMemoryUsed.ToUInt64() / 1048576.0,
                    PeakWorkingSetMb = peakWorkingSet / 1048576.0,
                    Processes = (int)accounting.TotalProcesses,
                    ExitCode = process.ExitCode,
                    Output = output.ToString(),
                };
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
