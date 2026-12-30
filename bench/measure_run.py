#!/usr/bin/env python3
"""Linux counterpart of Measure-Run.ps1: runs a command and reports what its whole process tree used.

    python3 bench/measure_run.py [--cwd DIR] [--env K=V ...] -- command args...

Prints one JSON line on stdout after the command's own output (which goes to stderr, or is discarded with
--discard-output, or is kept with --keep-output and returned in the JSON as "output"):

- wallMs: wall time.
- cpuMs: user plus system time of every process the run started, from getrusage(RUSAGE_CHILDREN). This script makes
  itself a child subreaper, so orphaned grandchildren (build servers, test hosts) are re-parented to it; whatever is
  still alive when the command exits is killed and reaped, so its CPU time is counted too.
- peakRssMb: the largest sum of resident memory over all live processes of the tree, sampled every 20 ms.
- peakPssMb: the same sum, but with memory that processes share counted once (PSS), sampled about every 100 ms. Forks of one
  process share most of theirs, and peakRssMb counts that again for each of them. Memory shared with processes outside
  the tree is split with them, so nothing else of the same runtime (such as a .NET build server) may run beside it.
Both samplers rest for ten times as long as a sample takes, so that they use a tenth of a core each at most, however many processes run.
- processes: distinct processes seen in those samples (short-lived processes can be missed, so this is a floor).
- machineCpuMs, avgCores, peakCores: machine-wide, from /proc/stat: CPU time every core spent busy during the run,
  less what the machine used while idle in the second before it; average cores (machineCpuMs / wall) and the
  busiest 240 ms window, in cores.
"""
import argparse
import ctypes
import json
import os
import resource
import signal
import subprocess
import sys
import threading
import time

PAGE = os.sysconf("SC_PAGE_SIZE")
TICK = os.sysconf("SC_CLK_TCK")


def rest(stop, seconds, started):
    """Waits for the next sample, longer when the last one took long."""
    stop.wait(max(seconds, 10 * (time.monotonic() - started)))


def busy_ticks():
    with open("/proc/stat") as f:
        parts = f.readline().split()[1:]
    values = [int(v) for v in parts]
    idle = values[3] + values[4]  # idle + iowait
    return sum(values[:8]) - idle  # leave out guest time, already counted in user


def tree(root):
    """Every live descendant of root, as {pid: (starttime, rss pages)}."""
    children = {}
    info = {}
    for name in os.listdir("/proc"):
        if not name.isdigit():
            continue
        try:
            with open(f"/proc/{name}/stat") as f:
                stat = f.read()
        except OSError:
            continue
        rest = stat[stat.rfind(")") + 2:].split()
        pid, ppid = int(name), int(rest[1])
        children.setdefault(ppid, []).append(pid)
        info[pid] = (rest[19], int(rest[21]))  # starttime, rss
    found = {}
    stack = list(children.get(root, []))
    while stack:
        pid = stack.pop()
        if pid in info:
            found[pid] = info[pid]
        stack.extend(children.get(pid, []))
    return found


def shared_once(pids):
    """The memory of these processes in kB, with what they share counted once."""
    total = 0
    for pid in pids:
        try:
            with open(f"/proc/{pid}/smaps_rollup") as f:
                total += next((int(line.split()[1]) for line in f if line.startswith("Pss:")), 0)
        except OSError:
            continue
    return total


class PssSampler(threading.Thread):
    """Apart from the other one, since reading it takes the kernel much longer."""

    def __init__(self):
        super().__init__(daemon=True)
        self.stop = threading.Event()
        self.peak = 0

    def run(self):
        while not self.stop.is_set():
            started = time.monotonic()
            self.peak = max(self.peak, shared_once(tree(os.getpid())))
            rest(self.stop, 0.1, started)


class Sampler(threading.Thread):
    def __init__(self):
        super().__init__(daemon=True)
        self.stop = threading.Event()
        self.peak_rss = 0
        self.seen = set()
        self.window = []
        self.peak_cores = 0.0

    def run(self):
        me = os.getpid()
        last_busy, last_time = busy_ticks(), time.monotonic()
        while not self.stop.is_set():
            started = time.monotonic()
            procs = tree(me)
            self.seen.update((pid, start) for pid, (start, _) in procs.items())
            rss = sum(pages for _, pages in procs.values()) * PAGE
            self.peak_rss = max(self.peak_rss, rss)
            now, b = time.monotonic(), busy_ticks()
            self.window.append((now, b))
            while self.window and now - self.window[0][0] > 0.24:
                start = self.window.pop(0)
                cores = (b - start[1]) / TICK / (now - start[0])
                self.peak_cores = max(self.peak_cores, cores)
            rest(self.stop, 0.02, started)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--cwd")
    parser.add_argument("--env", action="append", default=[])
    parser.add_argument("--discard-output", action="store_true")
    parser.add_argument("--keep-output", action="store_true")
    parser.add_argument("command", nargs=argparse.REMAINDER)
    args = parser.parse_args()
    command = args.command[1:] if args.command[:1] == ["--"] else args.command

    libc = ctypes.CDLL(None, use_errno=True)
    libc.prctl(36, 1, 0, 0, 0)  # PR_SET_CHILD_SUBREAPER

    env = dict(os.environ)
    for item in args.env:
        key, _, value = item.partition("=")
        env[key] = value

    before = busy_ticks()
    time.sleep(1)
    baseline = (busy_ticks() - before) / TICK  # cores busy while idle

    sampler = Sampler()
    pss = PssSampler()
    sampler.start()
    pss.start()
    start_busy, start = busy_ticks(), time.monotonic()
    stdout = subprocess.PIPE if args.keep_output else (subprocess.DEVNULL if args.discard_output else sys.stderr)
    process = subprocess.Popen(command, cwd=args.cwd, env=env, stdout=stdout, stderr=subprocess.STDOUT)
    output = process.communicate()[0] if args.keep_output else None
    if not args.keep_output:
        process.wait()
    wall = time.monotonic() - start
    end_busy = busy_ticks()
    sampler.stop.set()
    pss.stop.set()
    sampler.join()
    pss.join()

    for pid in tree(os.getpid()):
        try:
            os.kill(pid, signal.SIGKILL)
        except OSError:
            pass
    while True:
        try:
            os.waitpid(-1, 0)
        except ChildProcessError:
            break

    usage = resource.getrusage(resource.RUSAGE_CHILDREN)
    machine = max(0.0, (end_busy - start_busy) / TICK - baseline * wall)
    result = {
        "wallMs": round(wall * 1000, 1),
        "cpuMs": round((usage.ru_utime + usage.ru_stime) * 1000, 1),
        "peakRssMb": round(sampler.peak_rss / 1048576, 1),
        "peakPssMb": round(pss.peak / 1024, 1),
        "processes": len(sampler.seen),
        "machineCpuMs": round(machine * 1000, 1),
        "baselineCores": round(baseline, 2),
        "avgCores": round(machine / wall, 2) if wall else 0,
        "peakCores": round(sampler.peak_cores, 2),
        "exitCode": process.returncode,
    }
    if args.keep_output:
        result["output"] = output.decode("utf-8", "replace")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
