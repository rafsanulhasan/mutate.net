#!/usr/bin/env python3
"""Prints the median of each scenario in a results file written by run_linux_benchmarks.py (or the Windows runs),
with the mutant counts read from the tool's own output.

    python3 bench/summarize_results.py results.jsonl
"""
import collections
import json
import re
import statistics
import sys


def counts(record):
    text = "\n".join(record.get("summary", [])) + "\n" + record.get("tail", "").replace("\r", "\n")
    m = re.search(r"Mutants\s+\d+:[^\n]*", text)
    if m:
        return m.group(0)
    m = re.search(r"\d+ mutants tested[^\n]*", text)
    if m:
        return m.group(0)
    m = re.search(r"Killed: [^\n]*\n[^\n]*", text)
    if m:
        return m.group(0).replace("\n", "; ")
    progress = [line for line in text.split("\n") if "\U0001f389" in line]
    if progress:
        return progress[-1].strip()
    m = re.findall(r"final mutation score is[^\n]*", text)
    return m[-1] if m else ""


def main():
    rows = collections.defaultdict(list)
    for line in open(sys.argv[1], encoding="utf-8-sig"):
        record = json.loads(line)
        rows[record["name"]].append(record)
    for name, runs in rows.items():
        def med(key):
            values = [r[key] for r in runs if r.get(key) is not None]
            return statistics.median(values) if values else 0
        memory = med("peakRssMb") or med("peakWorkingSetMb")
        print(f"{name:36} n={len(runs)} wall {med('wallMs'):9.0f} cpu {med('cpuMs'):9.0f} machine {med('machineCpuMs'):9.0f} "
              f"mem {memory:6.0f} procs {med('processes'):5.0f} cores {med('avgCores'):.1f}/{med('peakCores'):.1f} "
              f"exit {runs[-1]['exitCode']} | {counts(runs[-1])}")


if __name__ == "__main__":
    main()
