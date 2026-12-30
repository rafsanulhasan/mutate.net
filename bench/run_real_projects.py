#!/usr/bin/env python3
"""Runs mutate.net on the known open-source projects of bench/real-projects.json, each at a fixed revision, and says whether it loads them,
finds their tests, finishes, and gives the same verdicts twice. Mutato and Stryker.NET can run on the same projects, for their times.

    python3 bench/run_real_projects.py --results FILE [--only Polly ...] [--tools mutate mutato stryker] [--runs 2] [--concurrency 4]

One JSON line is appended for each run: time, CPU and memory of the whole process tree (bench/measure_run.py), the mutant counts and, from
mutate.net's second run on, the mutants whose verdict differs from the first run's. Killed by a test in one run and stopped by a limit in the
other is the same verdict: both count as killed (docs/loop-detection.md). Needs git, the .NET SDKs that the projects name, a Release build of
src/Mutate.Tool (or MUTATE_TOOL, the path of an installed dotnet-mutate) and, for the other tools, mutato and dotnet-stryker on PATH.
The clones and reports go to MUTATE_BENCH_WORK, or ~/mutate-real.
"""
import argparse
import collections
import json
import os
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOL = os.environ.get("MUTATE_TOOL", f"{REPO}/src/Mutate.Tool/bin/Release/net11.0/dotnet-mutate")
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
    return folder


def command(tool, project, folder, report, concurrency):
    framework = project["framework"]
    if tool == "mutate":
        return folder, [TOOL, "run", "--project", project["project"], "-t", project["tests"], "--framework", framework, "--concurrency", str(concurrency),
                        "--output", report, "--no-cache", "--no-result-cache", "--no-code-coverage", "--reporter", "json", "--timings"]
    if tool == "mutato":
        return folder, ["bash", "-c", "find . -type d \\( -path '*/obj/mutato' -o -path '*/bin/mutato-*' \\) -prune -exec rm -rf {} +; "
                        f"mkdir -p {report}; exec mutato --project {project['project']} --test-project {project['tests']} --target-framework {framework} "
                        f"--workers {concurrency} --plain --no-history --no-html --json {report}/report.json"]
    return os.path.dirname(f"{folder}/{project['tests']}"), ["dotnet-stryker", "--skip-version-check", "-p", os.path.basename(project["project"]),
                                                            "--target-framework", framework, "--concurrency", str(concurrency), "-r", "json", "-O", report]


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


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--results", required=True)
    parser.add_argument("--only", nargs="*")
    parser.add_argument("--tools", nargs="*", default=["mutate"], choices=["mutate", "mutato", "stryker"])
    parser.add_argument("--runs", type=int, default=2)
    parser.add_argument("--concurrency", type=int, default=os.cpu_count())
    args = parser.parse_args()
    for project in json.load(open(f"{REPO}/bench/real-projects.json", encoding="utf-8")):
        if args.only and project["name"] not in args.only:
            continue
        for tool in args.tools:
            folder = clone(project, tool)
            first = None
            for run in range(1, args.runs + 1):
                report = f"{WORK}/reports/{project['name']}-{tool}-{run}"
                directory, line = command(tool, project, folder, report, args.concurrency)
                os.makedirs(report, exist_ok=True)
                # Straight into a file, so that a long run can be followed.
                with open(f"{report}/output.txt", "w", encoding="utf-8") as file:
                    measured = subprocess.run([sys.executable, f"{REPO}/bench/measure_run.py", "--cwd", directory, "--", *line], stdout=subprocess.PIPE, stderr=file, text=True, check=True)
                result = json.loads(measured.stdout.strip().splitlines()[-1])
                output = open(f"{report}/output.txt", encoding="utf-8", errors="replace").read()
                entry = {"project": project["name"], "revision": project["revision"], "tool": tool, "run": run, "concurrency": args.concurrency, **result}
                try:
                    found = verdicts(tool, report)
                except (OSError, ValueError, KeyError) as error:
                    entry["failed"] = output.strip().splitlines()[-1] if output.strip() else repr(error)
                else:
                    entry["counts"] = collections.Counter(found.values())
                    first = first or found
                    if run > 1:
                        same = {k: "found" if v in FOUND else v for k, v in found.items()}
                        before = {k: "found" if v in FOUND else v for k, v in first.items()}
                        entry["differ"] = {k: [before.get(k), same.get(k)] for k in sorted(before.keys() | same.keys()) if before.get(k) != same.get(k)}
                print(f"{project['name']} {tool} run {run}: {result['wallMs'] / 1000:.0f} s, {result['cpuMs'] / 1000:.0f} s CPU, {result['peakPssMb']:.0f} MB, exit {result['exitCode']}, "
                      f"{entry.get('failed') or dict(entry['counts'])}{', ' + str(len(entry['differ'])) + ' differ' if 'differ' in entry else ''}", flush=True)
                with open(args.results, "a", encoding="utf-8") as f:
                    f.write(json.dumps(entry) + "\n")


if __name__ == "__main__":
    main()
