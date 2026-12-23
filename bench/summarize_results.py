#!/usr/bin/env python3
"""Prints the median of each scenario in a results file, with the mutant counts.

    python3 bench/summarize_results.py results.jsonl               # any results file; older ones hold the tool's own output
    python3 bench/summarize_results.py results.jsonl --markdown    # tables of a file from run_sample_benchmarks.py
"""
import collections
import json
import re
import statistics
import sys


def counts(record):
    if "counts" in record:
        return ", ".join(f"{name} {count}" for name, count in record["counts"].items() if count)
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


def markdown(rows):
    """One table line per scenario. Timeouts, hit limits and compile errors are no mutants, so they stand apart."""
    print("| Scenario | Runs | Mutants | Killed | Survived | No coverage | Score | Timeouts | Hit limits | Compile errors | Runtime errors "
          "| Wall time | CPU time | Peak memory |")
    print("| --- |" + " ---: |" * 13)
    for name, runs in rows.items():
        def med(value):
            return statistics.median(value(r) for r in runs)

        # A verdict can move between runs (a hit limit or a timeout); the counts shown are the median run's.
        c = sorted(runs, key=lambda r: r["wallMs"])[len(runs) // 2]["counts"]
        killed, survived, uncovered = (c.get(key, 0) for key in ("killed", "survived", "noCoverage"))
        total = killed + survived + uncovered
        score = f"{killed / total:.1%}" if total else "did not finish"
        apart = " | ".join(f"{c[key]:,}" if key in c else "" for key in ("timeout", "hitLimit", "compileError", "runtimeError"))
        print(f"| {name} | {len(runs)} | {total:,} | {killed:,} | {survived:,} | {uncovered:,} | {score} | {apart} "
              f"| {med(lambda r: r['wallMs']) / 1000:,.1f} s | {med(lambda r: r['cpuMs']) / 1000:,.0f} s | {med(lambda r: r['peakRssMb']) / 1024:.2f} GB |")


def main():
    rows = collections.defaultdict(list)
    for line in open(sys.argv[1], encoding="utf-8-sig"):
        record = json.loads(line)
        rows[record["name"]].append(record)
    if "--markdown" in sys.argv:
        markdown(rows)
        return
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
