#!/usr/bin/env python3
"""Runs mutate.net on the known open-source projects of bench/real-projects.json, each at a fixed revision, and says whether it loads them,
finds their tests, finishes, and gives the same verdicts twice. Mutato and Stryker.NET can run on the same projects, for their times.

    python3 bench/run_real_projects.py --results FILE [--only Polly ...] [--tools mutate mutato stryker] [--runs 2] [--concurrency 4]
    python3 bench/run_real_projects.py --results FILE --table        (writes the table of docs/real-projects.md from the results, runs nothing)
    python3 bench/run_real_projects.py --results FILE --compare      (the same for the table of the three tools)

One JSON line is appended for each run: time, CPU and memory of the whole process tree (bench/measure_run.py, or Measure-Run.ps1 on Windows), the mutant counts and, from
mutate.net's second run on, the mutants whose verdict differs from the first run's. Killed by a test in one run and stopped by a limit in the
other is the same verdict: both count as killed (docs/loop-detection.md). Needs git, PowerShell 7 on Windows, the .NET SDKs that the projects name, a Release build of
src/Mutate.Tool (or MUTATE_TOOL, the path of an installed dotnet-mutate) and, for the other tools, mutato and dotnet-stryker on PATH.
The clones and reports go to MUTATE_BENCH_WORK, or ~/mutate-real.
"""
import argparse
import collections
import datetime
import json
import os
import re
import shutil
import statistics
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOL = os.environ.get("MUTATE_TOOL", f"{REPO}/src/Mutate.Tool/bin/Release/net11.0/dotnet-mutate{'.exe' if os.name == 'nt' else ''}")
WORK = os.environ.get("MUTATE_BENCH_WORK", os.path.expanduser("~/mutate-real"))
FOUND = {"Killed", "Timeout", "HitLimit"}


def clone(project, tool):
    """A clone for each tool: every one of them leaves build output behind."""
    folder = f"{WORK}/{tool}/{project['name']}"
    if not os.path.exists(f"{folder}/.git"):
        os.makedirs(folder)
        for arguments in ["init", "-q"], ["remote", "add", "origin", project["repository"]]:
            subprocess.run(["git", *arguments], cwd=folder, check=True)
    subprocess.run(["git", "fetch", "-q", "--depth", "1", "origin", project["revision"]], cwd=folder, check=True)
    subprocess.run(["git", "checkout", "-q", "--force", project["revision"]], cwd=folder, check=True)
    for path in project.get("submodules", []):
        subprocess.run(["git", "submodule", "update", "-q", "--init", "--depth", "1", path], cwd=folder, check=True)
    if "sdkRollForward" in project:
        # Any SDK of the same major version, where the project insists on one that few machines have.
        with open(f"{folder}/global.json", encoding="utf-8-sig") as file:
            settings = json.load(file)
        settings["sdk"]["rollForward"] = project["sdkRollForward"]
        with open(f"{folder}/global.json", "w", encoding="utf-8") as file:
            json.dump(settings, file)
    for path, line in project.get("thisYear", {}).items():
        # Examples in the project's documentation that its tests compare with today's date, and that only pass in the year they were written.
        with open(f"{folder}/{path}", encoding="utf-8", newline="") as file:
            text = file.read()
        with open(f"{folder}/{path}", "w", encoding="utf-8", newline="") as file:
            file.write(re.sub(f"^{line}(?=\\r?$)", str(datetime.date.today().year), text, flags=re.MULTILINE))
    if "quiet" in project:
        # Hints that only a newer SDK has, and that the project makes errors of.
        with open(f"{folder}/.editorconfig", "a", encoding="utf-8") as file:
            file.write("\n[*.cs]\n" + "".join(f"dotnet_diagnostic.{rule}.severity = none\n" for rule in project["quiet"]))
    return folder


def command(tool, project, folder, report, concurrency):
    framework = project["framework"]
    # A class of tests that never run the project's own code, but take longer than all others.
    without = project.get("withoutTestClass")
    if tool == "mutate":
        return folder, [TOOL, "run", "--project", project["project"], "-t", project["tests"], "--framework", framework, "--concurrency", str(concurrency),
                        "--output", report, "--no-cache", "--no-result-cache", "--no-code-coverage", "--reporter", "json", "--timings",
                        *(["--test-filter", f"FullyQualifiedName!~{without}"] if without else [])]
    if tool == "mutato":
        # What its last run left; verdicts must not come from there.
        for directory, folders, _ in os.walk(folder):
            for name in [n for n in folders if os.path.basename(directory) == "obj" and n == "mutato" or os.path.basename(directory) == "bin" and n.startswith("mutato-")]:
                folders.remove(name)
                shutil.rmtree(f"{directory}/{name}")
        return folder, ["mutato", "--project", project["project"], "--test-project", project["tests"], "--target-framework", framework,
                        "--workers", str(concurrency), "--plain", "--no-history", "--no-html", "--json", f"{report}/report.json",
                        *(["--exclude-test-class", without] if without else [])]
    settings = []
    if without:
        with open(f"{report}/stryker-config.json", "w", encoding="utf-8") as file:
            json.dump({"stryker-config": {"test-case-filter": f"FullyQualifiedName!~{without}"}}, file)
        settings = ["-f", f"{report}/stryker-config.json"]
    if project.get("testingPlatform"):
        # Stryker.NET uses VSTest unless told otherwise, and then finds no tests in such a project.
        settings += ["--test-runner", "mtp"]
    return os.path.dirname(f"{folder}/{project['tests']}"), ["dotnet-stryker", "--skip-version-check", "-p", os.path.basename(project["project"]),
                                                            "--target-framework", framework, "--concurrency", str(concurrency), "-r", "json", "-O", report, *settings]


def measure(directory, line, output, settings):
    """Runs a command with its output in a file and these environment variables added, and returns what its processes used."""
    environment = {**os.environ, **settings}
    line = [shutil.which(line[0]) or line[0], *line[1:]]
    if os.name != "nt":
        # Straight into the file, so that a long run can be followed.
        with open(output, "w", encoding="utf-8") as file:
            done = subprocess.run([sys.executable, f"{REPO}/bench/measure_run.py", "--cwd", directory, "--", *line], stdout=subprocess.PIPE, stderr=file, text=True, check=True, env=environment)
        return json.loads(done.stdout.strip().splitlines()[-1])
    script = ("$c = $env:MUTATE_BENCH_LINE | ConvertFrom-Json; $r = & $c.script -FilePath $c.line[0] -ArgumentList @($c.line | Select-Object -Skip 1) -WorkingDirectory $c.directory; "
              "[IO.File]::WriteAllText($c.output, $r.Output); $r | Select-Object * -ExcludeProperty Output | ConvertTo-Json -Compress")
    call = json.dumps({"script": f"{REPO}/bench/Measure-Run.ps1", "line": line, "directory": directory, "output": output})
    done = subprocess.run(["pwsh", "-NoProfile", "-Command", script], stdout=subprocess.PIPE, text=True, check=True, env={**environment, "MUTATE_BENCH_LINE": call})
    r = json.loads(done.stdout.strip().splitlines()[-1])
    return {"wallMs": round(r["WallMs"], 1), "cpuMs": round(r["UserCpuMs"] + r["KernelCpuMs"], 1), "peakRssMb": round(r["PeakWorkingSetMb"], 1), "peakCommitMb": round(r["PeakCommitMb"], 1),
            "processes": r["Processes"], "machineCpuMs": round(r["MachineCpuMs"], 1), "baselineCores": round(r["BaselineCores"], 2), "avgCores": round(r["AvgCores"], 2),
            "peakCores": round(r["PeakCores"], 2), "exitCode": r["ExitCode"], "os": "Windows"}


def verdicts(tool, report):
    """The status of each mutant, by file, place and change; equal keys get a number."""
    path = {"mutate": f"{report}/mutate-report.json", "mutato": f"{report}/report.json", "stryker": f"{report}/reports/mutation-report.json"}[tool]
    data = json.load(open(path, encoding="utf-8-sig"))
    files = [(f["path"], f["mutants"]) for p in data["projects"] for f in p["files"]] if tool == "mutate" else [(n, f["mutants"]) for n, f in data["files"].items()]
    found, seen = {}, collections.Counter()
    for name, mutants in files:
        for m in mutants:
            key = json.dumps([name, m.get("key") or m.get("location"), m.get("mutatorId") or m.get("mutatorName"), m.get("replacement")], sort_keys=True)
            seen[key] += 1
            found[f"{key}#{seen[key]}"] = m["status"]
    return found


def table(results):
    """The table of docs/real-projects.md: what mutate.net's runs of each project did."""
    runs = collections.defaultdict(list)
    for line in open(results, encoding="utf-8"):
        entry = json.loads(line)
        if entry["tool"] == "mutate":
            runs[entry["project"]].append(entry)
    print("| Project | Revision | Loads | Tests found | Mutants | Finishes | Same verdicts twice | Score | Time | CPU time | Memory |")
    print("| --- | --- | --- | ---: | ---: | --- | --- | ---: | ---: | ---: | ---: |")
    for project in json.load(open(f"{REPO}/bench/real-projects.json", encoding="utf-8")):
        done = [r for r in runs[project["name"]] if "counts" in r and r["exitCode"] == 0]
        link = f"[{project['name']}]({project['repository']})"
        if not done:
            print(f"| {link} | `{project['revision'][:7]}` | {'failed' if runs[project['name']] else 'not run'} | | | | | | | | |")
            continue
        counts = done[-1]["counts"]
        found = sum(counts.get(status, 0) for status in FOUND)
        scored = found + counts.get("Survived", 0) + counts.get("NoCoverage", 0)
        differ = [len(r["differ"]) for r in done if "differ" in r]
        same = "not checked" if not differ else "yes" if max(differ) == 0 else f"no: {max(differ)} differ"
        middle = lambda key: statistics.median(r[key] for r in done if key in r)
        seconds, cpu = middle("wallMs") / 1000, middle("cpuMs") / 1000
        memory = middle("peakPssMb" if "peakPssMb" in done[0] else "peakRssMb")
        print(f"| {link} | `{project['revision'][:7]}` | yes | {done[-1]['tests']:,} | {sum(counts.values()):,} | {len(done)} of {len(runs[project["name"]])} runs | {same} | {found / scored:.1%} "
              f"| {seconds // 60:.0f} min {seconds % 60:.0f} s | {cpu:,.0f} s | {memory:,.0f} MB |")


def compare(results):
    """The table of the three tools: the same projects, revisions and number of processes."""
    runs = collections.defaultdict(list)
    for line in open(results, encoding="utf-8"):
        entry = json.loads(line)
        runs[entry["project"], entry["tool"]].append(entry)
    print("| Project | Tool | Runs | Mutants | Mutants that ran | Score | Time | Core time per mutant | CPU time | Memory | Verdicts that differ from the first run |")
    print("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |")
    for project in json.load(open(f"{REPO}/bench/real-projects.json", encoding="utf-8")):
        for tool, name in (("mutate", "**mutate.net**"), ("mutato", "Mutato"), ("stryker", "Stryker.NET")):
            every = runs[project["name"], tool]
            done = [r for r in every if "counts" in r and r["exitCode"] == 0]
            if not done:
                if every:
                    print(f"| {project['name']} | {name} | {len(every)} | | | did not finish | | | | | |")
                continue
            middle = lambda key: statistics.median(r[key] for r in done if key in r)
            counts = done[-1]["counts"]
            found = sum(counts.get(status, 0) for status in FOUND)
            ran = found + counts.get("Survived", 0)
            scored = ran + counts.get("NoCoverage", 0)
            seconds = middle("wallMs") / 1000
            differ = [str(len(r["differ"])) for r in done if "differ" in r]
            print(f"| {project['name']} | {name} | {len(done)} | {scored:,} | {ran:,} | {found / scored:.1%} | {seconds // 60:.0f} min {seconds % 60:.0f} s | {seconds * 1000 * done[-1]['concurrency'] / ran:,.0f} ms "
                  f"| {middle('cpuMs') / 1000:,.0f} s | {middle('peakPssMb' if 'peakPssMb' in done[0] else 'peakRssMb') / 1024:.1f} GB | {' and '.join(differ) or 'not checked'} |")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--results", required=True)
    parser.add_argument("--only", nargs="*")
    parser.add_argument("--tools", nargs="*", default=["mutate"], choices=["mutate", "mutato", "stryker"])
    parser.add_argument("--runs", type=int, default=2)
    parser.add_argument("--start", type=int, default=1, help="the first run to do, when the report of run 1 is still there")
    parser.add_argument("--concurrency", type=int, default=os.cpu_count())
    parser.add_argument("--table", action="store_true")
    parser.add_argument("--compare", action="store_true")
    args = parser.parse_args()
    if args.table:
        return table(args.results)
    if args.compare:
        return compare(args.results)
    for project in json.load(open(f"{REPO}/bench/real-projects.json", encoding="utf-8")):
        if args.only and project["name"] not in args.only:
            continue
        for tool in args.tools:
            folder = clone(project, tool)
            first = verdicts(tool, f"{WORK}/reports/{project['name']}-{tool}-1") if args.start > 1 else None
            for run in range(args.start, args.runs + 1):
                report = f"{WORK}/reports/{project['name']}-{tool}-{run}"
                # An old report would pass for the one of a run that crashed.
                shutil.rmtree(report, ignore_errors=True)
                os.makedirs(report)
                directory, line = command(tool, project, folder, report, args.concurrency)
                # Polly: with MinVer, the copy that Stryker.NET builds gets another assembly version than the tests ask for, and every test process crashes. Polly's own CI turns it off too.
                settings = project.get("strykerEnvironment", {}) if tool == "stryker" else {}
                result = measure(directory, line, f"{report}/output.txt", settings)
                output = open(f"{report}/output.txt", encoding="utf-8", errors="replace").read()
                entry = {"project": project["name"], "revision": project["revision"], "tool": tool, "run": run, "concurrency": args.concurrency, **result}
                try:
                    found = verdicts(tool, report)
                except (OSError, ValueError, KeyError) as error:
                    entry["failed"] = output.strip().splitlines()[-1] if output.strip() else repr(error)
                else:
                    entry["counts"] = collections.Counter(found.values())
                    if tool == "mutate" and (tests := re.search(r"^Tests +(\d+)", output, re.MULTILINE)):
                        entry["tests"] = int(tests[1])
                    first = first or found
                    if run > 1:
                        same = {k: "found" if v in FOUND else v for k, v in found.items()}
                        before = {k: "found" if v in FOUND else v for k, v in first.items()}
                        entry["differ"] = {k: [before.get(k), same.get(k)] for k in sorted(before.keys() | same.keys()) if before.get(k) != same.get(k)}
                print(f"{project['name']} {tool} run {run}: {result['wallMs'] / 1000:.0f} s, {result['cpuMs'] / 1000:.0f} s CPU, {result.get('peakPssMb', result['peakRssMb']):.0f} MB, exit {result['exitCode']}, "
                      f"{entry.get('failed') or dict(entry['counts'])}{', ' + str(len(entry['differ'])) + ' differ' if 'differ' in entry else ''}", flush=True)
                with open(args.results, "a", encoding="utf-8") as f:
                    f.write(json.dumps(entry) + "\n")


if __name__ == "__main__":
    main()
