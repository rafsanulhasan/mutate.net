#!/usr/bin/env python3
"""Writes the tables of docs/benchmarks.md and docs/comparison.md from the results of run_sample_benchmarks.py.

    python3 bench/sample_tables.py results.jsonl [--cores 4]

One rule for every tool, the score rule of mutate.net: a timeout and a hit limit count as killed. Compile errors, runtime errors and
mutants without a clear answer are outside the score. Time per mutant is wall time x cores / mutants that ran, so tools that
make more mutants and tools that use the machine better can be compared.
"""
import argparse
import collections
import json
import statistics

LANGUAGES = [("csharp", "C#"), ("fsharp", "F#"), ("typescript", "TypeScript"), ("rust", "Rust"), ("go", "Go"), ("python", "Python"),
             ("java", "Java"), ("c", "C"), ("cpp", "C++"), ("php", "PHP")]
TOOLS = {"mutate": "**mutate.net**", "stryker": "Stryker.NET 5.2.0", "mutato": "Mutato 0.9.15", "strykerjs": "StrykerJS 10.2.0",
         "cargo-mutants": "cargo-mutants 27.1.0", "gremlins": "Gremlins 0.9.2", "mutmut": "mutmut 3.10.0", "pit": "PIT 1.24.0",
         "infection": "Infection 0.35.16", "mull": "Mull 0.40.0"}
PARTS = [("calculator", "calculator", ""), ("bank-application", "bank", " `Bank.Application`"), ("bank-domain", "bank", " `Bank.Domain`"),
         ("bank-infrastructure", "bank", " `Bank.Infrastructure`"), ("bank", "bank", ""), ("react", "bank", " React module"), ("angular", "bank", " Angular module")]


def duration(ms):
    seconds = ms / 1000
    return f"{seconds:.1f} s" if seconds < 100 else f"{int(round(seconds)) // 60} min {int(round(seconds)) % 60} s"


class Row:
    def __init__(self, runs, cores):
        self.runs = len(runs)
        self.wall = statistics.median(r["wallMs"] for r in runs)
        self.spread = (min(r["wallMs"] for r in runs), max(r["wallMs"] for r in runs))
        self.cpu = statistics.median(r["cpuMs"] for r in runs)
        self.memory = statistics.median(r.get("peakPssMb") or r["peakRssMb"] for r in runs)
        # A verdict can move between runs; the counts shown are the median run's.
        c = sorted(runs, key=lambda r: r["wallMs"])[len(runs) // 2]["counts"]
        self.counts = c
        self.limits = c.get("timeout", 0) + c.get("hitLimit", 0)
        self.killed = c.get("killed", 0) + self.limits
        self.survived, self.uncovered = c.get("survived", 0), c.get("noCoverage", 0)
        self.mutants = self.killed + self.survived + self.uncovered
        self.errors = c.get("compileError", 0) + c.get("runtimeError", 0)
        self.score = f"{self.killed / self.mutants:.1%}" if self.mutants else "did not finish"
        ran = self.killed + self.survived
        self.each = f"{self.wall * cores / ran:,.0f} ms" if ran else ""


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("results")
    parser.add_argument("--cores", type=int, default=4)
    parser.add_argument("--suite", default="all", help="unit, all or property")
    arguments = parser.parse_args()
    records = collections.defaultdict(list)
    for line in open(arguments.results, encoding="utf-8-sig"):
        record = json.loads(line)
        if "counts" in record:
            records[record["name"]].append(record)
    rows = {name: Row(runs, arguments.cores) for name, runs in records.items()}

    compared = []
    for sample in ("calculator", "bank"):
        print(f"\n{sample.capitalize()}\n")
        print("| Project | Tool | Runs | Mutants | Killed | of them by a limit | Survived | No coverage | Score | Errors | Wall time | Range | CPU time | Peak memory | Core time per mutant | mutate.net's speed |")
        print("| --- | --- |" + " ---: |" * 14)
        for language, title in LANGUAGES:
            for part, of, suffix in PARTS:
                prefix = f"{language}-{part}-{arguments.suite}-"
                own = rows.get(prefix + "mutate")
                if of != sample or own is None:
                    continue
                others = [(tool, rows[prefix + tool]) for tool in TOOLS if tool != "mutate" and prefix + tool in rows]
                for tool, row in [("mutate", own), *others]:
                    speed = f"**{row.wall / own.wall:.1f}×**" if tool != "mutate" else ""
                    print(f"| {title}{suffix} | {TOOLS[tool]} | {row.runs} | {row.mutants:,} | {row.killed:,} | {row.limits:,} | {row.survived:,} | {row.uncovered:,} | {row.score} "
                          f"| {row.errors:,} | {duration(row.wall)} | {duration(row.spread[0])} to {duration(row.spread[1])} | {row.cpu / 1000:,.0f} s | {row.memory / 1024:.2f} GB | {row.each} | {speed} |")
                compared += [(sample.capitalize(), title + suffix, tool, own, row) for tool, row in others]

    print("\nCompared\n")
    print("| Sample | Other tool | mutate.net | Other tool's time | Speed | Mutants, mutate.net | Other tool | Score, mutate.net | Other tool | Core time per mutant, mutate.net | Other tool |")
    print("| --- | --- |" + " ---: |" * 9)
    for sample, title, tool, own, other in compared:
        print(f"| {sample}, {title} | {TOOLS[tool]} | {duration(own.wall)} | {duration(other.wall)} | **{other.wall / own.wall:.1f}×** | {own.mutants:,} | {other.mutants:,} "
              f"| {own.score} | {other.score} | {own.each} | {other.each} |")


if __name__ == "__main__":
    main()
