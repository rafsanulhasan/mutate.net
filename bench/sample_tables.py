#!/usr/bin/env python3
"""Writes the tables of docs/benchmarks.md and docs/comparison.md from the results of run_sample_benchmarks.py.

    python3 bench/sample_tables.py results.jsonl [--cores 4]
    python3 bench/sample_tables.py results.jsonl --readme                          # the table of the README
    python3 bench/sample_tables.py results.jsonl --kinds                           # one project, every kind of .NET test
    python3 bench/sample_tables.py results.jsonl --reports ~/mutate-bench/reports  # what the integration tests kill, and the kinds of mutants

One rule for every tool, the score rule of mutate.net: a timeout and a hit limit count as killed. Compile errors, runtime errors and
mutants without a clear answer are outside the score. Time per mutant is wall time x cores / mutants that ran, so tools that
make more mutants and tools that use the machine better can be compared.
"""
import argparse
import collections
import json
import os
import statistics

LANGUAGES = [("csharp", "C#"), ("fsharp", "F#"), ("typescript", "TypeScript"), ("rust", "Rust"), ("go", "Go"), ("python", "Python"),
             ("java", "Java"), ("c", "C"), ("cpp", "C++"), ("php", "PHP")]
TOOLS = {"mutate": "**mutate.net**", "stryker": "Stryker.NET 5.2.0", "mutato": "Mutato 0.9.15", "strykerjs": "StrykerJS 10.2.0",
         "cargo-mutants": "cargo-mutants 27.1.0", "gremlins": "Gremlins 0.9.2", "mutmut": "mutmut 3.10.0", "pit": "PIT 1.24.0",
         "infection": "Infection 0.35.16", "mull": "Mull 0.40.0"}
BLIND = {"mull", "infection"}  # They leave out mutants that no test covers, and do not say how many.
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


def details(row, tool):
    """One cell of the README's table."""
    survived = f"{row.killed:,} killed, {row.survived:,} survived" + ("" if tool in BLIND else f", {row.uncovered:,} not covered")
    limits = f"<br>{row.limits:,} of the kills by a time or hit limit" if row.limits else ""
    errors = [f"{row.counts[key]:,} {name}{'' if row.counts[key] == 1 else 's'}" for key, name in (("compileError", "compile error"), ("runtimeError", "runtime error")) if row.counts.get(key)]
    return (f"{duration(row.wall)}<br>{row.cpu / 1000:,.0f} s CPU<br>{row.memory / 1024:.2f} GB peak<br>{row.mutants:,} mutants: {survived}{limits}"
            + (f"<br>apart: {', '.join(errors)}" if errors else ""))


def readme(rows):
    print("| Sample | mutate.net | The language's own tool | mutate.net's speed |")
    print("| --- | ---: | ---: | ---: |")
    for sample in ("calculator", "bank"):
        for language, title in LANGUAGES:
            for part, of, suffix in PARTS:
                own = rows.get(f"{language}-{part}-all-mutate")
                if of != sample or own is None or part in ("bank-domain", "bank-infrastructure"):
                    continue
                tool, other = next(((t, rows[f"{language}-{part}-all-{t}"]) for t in TOOLS if t != "mutate" and f"{language}-{part}-all-{t}" in rows), (None, None))
                cells = f"{TOOLS[tool]}: {details(other, tool)} | **{other.wall / own.wall:.1f}×**" if other else " | "
                print(f"| {sample.capitalize()}, {title}{suffix} | {details(own, 'mutate')} | {cells} |")


def kinds(rows):
    names = {"xunit-v3-mtp": "`Bank.Domain`, xUnit v3 on Microsoft.Testing.Platform", "tunit-mtp": "`Bank.Domain`, TUnit on Microsoft.Testing.Platform",
             "xunit-v2-vstest": "`Bank.Domain`, xUnit v2 on VSTest", "nunit-vstest": "`Bank.Domain`, NUnit on VSTest", "xunit-v3-vstest": "`Bank.Domain`, xUnit v3 on VSTest",
             "bunit": "`Bank.Operations` (Blazor), bUnit", "il": "`Bank.Contracts`, IL tests with `--il generated`", "architecture": "`Bank.Application`, architecture tests"}
    print("| Project and tests | Runs | Mutants | Killed | of them by a limit | Survived | No coverage | Score | Wall time | CPU time | Peak memory |")
    print("| --- |" + " ---: |" * 10)
    for kind, title in names.items():
        row = rows[f"csharp-bank-kind-{kind}-mutate"]
        print(f"| {title} | {row.runs} | {row.mutants:,} | {row.killed:,} | {row.limits:,} | {row.survived:,} | {row.uncovered:,} | {row.score} "
              f"| {duration(row.wall)} | {row.cpu / 1000:,.0f} s | {row.memory / 1024:.2f} GB |")


def verdicts(reports, name):
    """Every mutant of a run that has a place in the score: found, survived or not covered."""
    names = {"Killed": "found", "Timeout": "found", "HitLimit": "found", "Survived": "survived", "NoCoverage": "uncovered"}
    path = os.path.join(reports, name, "mutate-report.json")
    if not os.path.exists(path):
        return None
    found = {}
    for project in json.load(open(path, encoding="utf-8"))["projects"]:
        for file in project["files"]:
            for mutant in file["mutants"]:
                if mutant["status"] in names:
                    key = (file["path"], json.dumps(mutant["location"]), mutant["mutatorId"], mutant.get("replacementText"))
                    while key in found:
                        key = (*key, 1)
                    found[key] = names[mutant["status"]]
    return found


def suites(reports):
    """What the integration tests kill of what the unit tests let through, and which kinds of mutants each language has."""
    print("| Sample | Killed, before | Survived | No coverage | Score | Killed, after | Survived | No coverage | Score | Survivors killed | Uncovered mutants killed |")
    print("| --- |" + " ---: |" * 10)
    every = {}
    for sample in ("calculator", "bank"):
        for language, title in LANGUAGES:
            for part, of, suffix in PARTS:
                if of != sample:
                    continue
                after = verdicts(reports, f"{language}-{part}-all-mutate")
                if after:
                    every.setdefault((sample, language), []).append(after)
                for first, second, note in ("unit", "all", ""), ("all", "property", ", integration then FsCheck"):
                    one, two = (verdicts(reports, f"{language}-{part}-{suite}-mutate") for suite in (first, second))
                    if not one or not two:
                        continue
                    a, b = collections.Counter(one.values()), collections.Counter(two.values())
                    cells = [f"{c['found']:,} | {c['survived']:,} | {c['uncovered']:,} | {c['found'] / sum(c.values()):.1%}" for c in (a, b)]
                    gained = [f"{sum(two.get(k) == 'found' for k, v in one.items() if v == was):,} of {a[was]:,}" for was in ("survived", "uncovered")]
                    print(f"| {sample.capitalize()}, {title}{suffix}{note} | {cells[0]} | {cells[1]} | {gained[0]} | {gained[1]} |")

    print("\n| Language | Calculator | Next to C# | Bank | Next to C# |\n| --- | ---: | ---: | ---: | ---: |")
    total = {key: sum(map(len, runs)) for key, runs in every.items()}
    for language, title in LANGUAGES:
        cells = []
        for sample in ("calculator", "bank"):
            count = 0 if (sample, language) == ("bank", "typescript") else total.get((sample, language), 0)
            cells += [f"{count:,}", f"{count / total[sample, 'csharp']:.0%}"] if count else ["", ""]
        print(f"| {title} | {' | '.join(cells)} |")

    languages = [(key, title) for key, title in LANGUAGES if key != "typescript" and ("bank", key) in every]
    print(f"\n| Kind | {' | '.join(title for _, title in languages)} |\n| --- |{' ---: |' * len(languages)}")
    for title, groups in ("Comparisons (`rel`, `eq`, and `identity` in PHP)", ("rel", "eq", "identity")), ("Arithmetic (`arith`)", ("arith",)), ("Logic (`logic`)", ("logic",)):
        counts = [sum(mutant[2].split(".")[0] in groups[:2 if key != "php" else 3] for run in every["bank", key] for mutant in run) for key, _ in languages]
        print(f"| {title} | {' | '.join(f'{count:,}' for count in counts)} |")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("results")
    parser.add_argument("--cores", type=int, default=4)
    parser.add_argument("--suite", default="all", help="unit, all or property")
    parser.add_argument("--readme", action="store_true")
    parser.add_argument("--kinds", action="store_true")
    parser.add_argument("--reports")
    arguments = parser.parse_args()
    records = collections.defaultdict(list)
    for line in open(arguments.results, encoding="utf-8-sig"):
        record = json.loads(line)
        if "counts" in record:
            records[record["name"]].append(record)
    rows = {name: Row(runs, arguments.cores) for name, runs in records.items()}
    if arguments.reports:
        return suites(arguments.reports)
    if arguments.readme:
        return readme(rows)
    if arguments.kinds:
        return kinds(rows)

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
                    print(f"| {title}{suffix} | {TOOLS[tool]} | {row.runs} | {row.mutants:,} | {row.killed:,} | {row.limits:,} | {row.survived:,} | {'n/a' if tool in BLIND else f'{row.uncovered:,}'} | {row.score} "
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
