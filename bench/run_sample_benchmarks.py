#!/usr/bin/env python3
"""Mutates the Bank and Calculator samples in every language on Linux, with mutate.net and with each language's own tool,
and appends one JSON line per measured run to the results file: time, CPU and memory of the whole process tree
(bench/measure_run.py) and the mutant counts from the tool's report.

    python3 bench/run_sample_benchmarks.py --results FILE [--runs 3] [--only 'csharp-*' ...] [--list]

Scenario names are <language>-<sample>-<suite>-<tool>. The suites are `unit`, `all` (unit and integration tests) and,
for F#, `property` (all plus the FsCheck tests); `kind-*` are the C# Bank's other test projects. mutate.net runs the Calculator once to warm up and then
--runs times. The Bank and the other tools take minutes to hours and run once.
Every project is copied first; a unit suite is a copy without the integration tests.

Needs a Release build of src/Mutate.Tool (or MUTATE_TOOL, the path of an installed dotnet-mutate) after npm ci in js, npm ci in the TypeScript samples, and on PATH: dotnet with
dotnet-stryker and mutato, cargo with cargo-mutants, go with gremlins, and python with pytest and mutmut (or MUTATE_PYTHON). The
@stryker-mutator packages are installed into the copies.
"""
import argparse
import collections
import fnmatch
import glob
import json
import os
import re
import shutil
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAMPLES = f"{REPO}/samples"
TOOL = os.environ.get("MUTATE_TOOL", f"{REPO}/src/Mutate.Tool/bin/Release/net11.0/dotnet-mutate")
WORK = os.environ.get("MUTATE_BENCH_WORK", os.path.expanduser("~/mutate-bench"))
PYTHON = os.environ.get("MUTATE_PYTHON", sys.executable)
BUILD_OUTPUT = shutil.ignore_patterns("bin", "obj", "target", "dist", ".mutate", ".angular", "mutants", "__pycache__", "*_cache", "StrykerOutput")

# Keeps the assemblies that mutate.net and Mutato compiled ahead of time in the run before, as a user's second run finds them.
WARM = bool(os.environ.get("MUTATE_BENCH_WARM"))
BANK_RUNS = int(os.environ.get("MUTATE_BENCH_BANK_RUNS", "1"))

Scenario = collections.namedtuple("Scenario", "name directory command counts runs")


def skip(folder, names):
    return [] if "node_modules" in folder else BUILD_OUTPUT(folder, names)


def copy(sample, language, suite, tool, part=""):
    """A copy of a sample's folder, without its integration tests for the unit suite."""
    target = f"{WORK}/{language}-{sample}-{suite}-{tool}{part.replace('/', '-')}"
    if os.path.exists(target):
        return target
    shutil.copytree(f"{SAMPLES}/{sample}/{language}{part}", target, symlinks=True, ignore=skip)
    if suite == "unit":
        for path in glob.glob(f"{target}/**/*integration*", recursive=True):
            if "node_modules" not in path and "Integration" not in path:
                shutil.rmtree(path) if os.path.isdir(path) else os.remove(path)
    return target


def mutate_counts(report):
    def read(_output, _directory):
        score = json.load(open(f"{report}/mutate-report.json", encoding="utf-8"))["score"]
        names = dict(killed="killed", survived="survived", noCoverage="noCoverage", timeout="timeout", hitLimit="hitLimit",
                     compileError="compileError", runtimeError="runtimeError")
        return {name: score.get(key, 0) for name, key in names.items()}

    return read


def architecture_counts(report):
    """Only the arch.* mutants: the other ones are not for architecture tests to kill."""
    def read(_output, _directory):
        projects = json.load(open(f"{report}/mutate-report.json", encoding="utf-8"))["projects"]
        found = collections.Counter(m["status"][0].lower() + m["status"][1:] for p in projects for f in p["files"] for m in f["mutants"]
                                    if m["mutatorId"].startswith("arch."))
        return dict(found)

    return read


def stryker_counts(pattern):
    """The mutation-testing-elements report that Stryker.NET and StrykerJS write."""
    def read(_output, directory):
        report = max(glob.glob(f"{directory}/{pattern}", recursive=True), key=os.path.getmtime)
        found = collections.Counter(m["status"] for f in json.load(open(report, encoding="utf-8"))["files"].values() for m in f["mutants"])
        names = dict(Killed="killed", Survived="survived", NoCoverage="noCoverage", Timeout="timeout", CompileError="compileError",
                     RuntimeError="runtimeError", Ignored="ignored")
        return {names.get(status, status): count for status, count in found.items()}

    return read


def mutato_counts(report):
    """Mutato writes a hang as Killed: without a test in killedBy, or with its own timeout exception as the reason. Here a hang
    is a timeout, as for every other tool."""
    def read(_output, _directory):
        found = collections.Counter()
        for file in json.load(open(report, encoding="utf-8"))["files"].values():
            for mutant in file["mutants"]:
                hang = mutant["status"] == "Killed" and (not mutant.get("killedBy") or "MutationTimeoutException" in (mutant.get("statusReason") or ""))
                found["timeout" if hang else mutant["status"][0].lower() + mutant["status"][1:]] += 1
        return dict(found)

    return read


def cargo_mutants_counts(_output, directory):
    outcomes = json.load(open(f"{directory}/mutants.out/outcomes.json", encoding="utf-8"))
    return dict(killed=outcomes["caught"], survived=outcomes["missed"], timeout=outcomes["timeout"], compileError=outcomes["unviable"])


def gremlins_counts(output, _directory):
    names = {"Killed": "killed", "Lived": "survived", "Not covered": "noCoverage", "Timed out": "timeout", "Not viable": "compileError"}
    return {name: int(m[1]) for label, name in names.items() if (m := re.search(rf"{label}: (\d+)", output))}


def mutmut_counts(output, _directory):
    icons = {"\U0001f389": "killed", "\U0001fae5": "noCoverage", "\u23f0": "timeout", "\U0001f641": "survived", "\U0001f914": "suspicious"}
    line = [text for text in re.split(r"[\r\n]", output) if "\U0001f389" in text][-1]
    return {name: int(m[1]) for icon, name in icons.items() if (m := re.search(rf"{icon} (\d+)", line))}


def scenarios(runs):
    found = []

    def add(name, directory, command, counts):
        found.append(Scenario(name, directory, command, counts, runs if "-calculator-" in name and name.endswith(("-mutate", "-mutato")) else BANK_RUNS))

    def mutate(name, directory, project, *options):
        report = f"{WORK}/reports/{name}"
        add(name, directory, [TOOL, "run", "--project", project, *options, "--output", report, "--no-cache", "--no-result-cache", "--timings"],
            mutate_counts(report))

    # In .NET the mutated unit is a project, so the Bank is three runs; the other languages mutate it in one.
    for language, extension in ("csharp", "csproj"), ("fsharp", "fsproj"):
        def tests(*names):
            return [option for name in names for option in ("-t", f"{name}/{name.split('/')[-1]}.{extension}")]

        def dotnet(name, sample, project, suites):
            for suite, projects in suites.items():
                mutate(f"{language}-{name}-{suite}-mutate", lambda l=language: copy(sample, l, "all", "mutate"),
                       f"{project}/{project.split('/')[-1]}.{extension}", *tests(*projects))

        calculator = ["Calculator.UnitTests", "Calculator.IntegrationTests"]
        domain = "tests/Bank.Domain.XunitV3.Tests" if language == "csharp" else "tests/Bank.Domain.UnitTests"
        unit, integration, properties = "tests/Bank.Application.UnitTests", "tests/Bank.Application.IntegrationTests", "tests/Bank.PropertyTests"
        dotnet("calculator", "Calculator", "Calculator", {"unit": calculator[:1], "all": calculator})
        dotnet("bank-application", "Bank", "src/Bank.Application", {"unit": [unit], "all": [unit, integration]})
        dotnet("bank-domain", "Bank", "src/Bank.Domain", {"unit": [domain], "all": [domain, unit, integration]})
        dotnet("bank-infrastructure", "Bank", "src/Bank.Infrastructure", {"all": [integration]})
        if language == "fsharp":
            dotnet("calculator", "Calculator", "Calculator", {"property": [*calculator, "Calculator.PropertyTests"]})
            dotnet("bank-application", "Bank", "src/Bank.Application", {"property": [unit, integration, properties]})
            dotnet("bank-domain", "Bank", "src/Bank.Domain", {"property": [domain, unit, integration, properties]})

    # Mutato, with what mutate.net's --no-cache and --no-result-cache leave out removed first: its own build output, its
    # precompiled assemblies and its history. The crossgen2 that it downloads once stays.
    clean = f"find . -type d \\( -path '*/obj/mutato' -o -path '*/bin/mutato-*' \\) -prune -exec rm -rf {{}} +; rm -rf .mutato{'' if WARM else ' ~/.cache/mutato/precompile/images'}; "
    for name, language, sample, project, suites in (
            ("calculator", "csharp", "Calculator", "Calculator", {"unit": ["Calculator.UnitTests"], "all": ["Calculator.UnitTests", "Calculator.IntegrationTests"]}),
            ("calculator", "fsharp", "Calculator", "Calculator", {"all": ["Calculator.UnitTests", "Calculator.IntegrationTests"]}),
            ("bank-application", "csharp", "Bank", "src/Bank.Application",
             {"unit": ["tests/Bank.Application.UnitTests"], "all": ["tests/Bank.Application.UnitTests", "tests/Bank.Application.IntegrationTests"]}),
            ("bank-domain", "csharp", "Bank", "src/Bank.Domain",
             {"all": ["tests/Bank.Domain.XunitV3.Tests", "tests/Bank.Application.UnitTests", "tests/Bank.Application.IntegrationTests"]})):
        extension = "csproj" if language == "csharp" else "fsproj"
        for suite, projects in suites.items():
            scenario = f"{language}-{name}-{suite}-mutato"
            report = f"{WORK}/reports/{scenario}.json"
            options = " ".join(f"--test-project {p}/{p.split('/')[-1]}.{extension}" for p in projects)
            add(scenario, lambda s=sample, l=language: copy(s, l, "all", "mutato"),
                ["bash", "-c", f"{clean} mkdir -p {WORK}/reports; exec mutato --project {project}/{project.split('/')[-1]}.{extension} {options} "
                               f"--plain --no-history --json {report}"], mutato_counts(report))

    # The C# Bank has a test project of every framework and platform, with the same tests for its domain.
    for kind, project, options in (("xunit-v3-mtp", "Bank.Domain", ["-t", "tests/Bank.Domain.XunitV3.Tests"]),
                                   ("tunit-mtp", "Bank.Domain", ["-t", "tests/Bank.Domain.TUnit.Tests"]),
                                   ("xunit-v2-vstest", "Bank.Domain", ["-t", "tests/VSTest/Bank.Domain.XunitV2.Tests"]),
                                   ("nunit-vstest", "Bank.Domain", ["-t", "tests/VSTest/Bank.Domain.NUnit.Tests"]),
                                   ("xunit-v3-vstest", "Bank.Domain", ["-t", "tests/VSTest/Bank.Domain.XunitV3.VSTest.Tests"]),
                                   ("bunit", "Bank.Operations", ["-t", "tests/Bank.Operations.Tests"]),
                                   ("il", "Bank.Contracts", ["-t", "tests/Bank.Contracts.IL.Tests", "--il", "generated"]),
                                   ("architecture", "Bank.Application", ["-t", "tests/Bank.Architecture.Tests"])):
        mutate(f"csharp-bank-kind-{kind}-mutate", lambda: copy("Bank", "csharp", "all", "mutate"), f"src/{project}", *options)
        if kind == "architecture":
            found[-1] = found[-1]._replace(counts=architecture_counts(f"{WORK}/reports/csharp-bank-kind-{kind}-mutate"))

    for name, sample, project, folder, tests_folder in (("calculator", "Calculator", "Calculator", "Calculator", ".."),
                                                       ("bank-application", "Bank", "Bank.Application", "src/Bank.Application", "../../tests")):
        # Stryker.NET 5.2 stops without a word when it starts in the solution's folder, so it starts in the project's.
        add(f"csharp-{name}-all-stryker", lambda s=sample, f=folder: f"{copy(s, 'csharp', 'all', 'stryker')}/{f}",
            ["dotnet-stryker", "--test-runner", "mtp", "--skip-version-check", "-r", "json",
             *(o for kind in ("Unit", "Integration") for o in ("-tp", f"{tests_folder}/{project}.{kind}Tests/{project}.{kind}Tests.csproj"))],
            stryker_counts("StrykerOutput/**/mutation-report.json"))

    for name, sample, language, part, runner in (("typescript-calculator", "Calculator", "typescript", "", "vitest"),
                                                 ("typescript-react", "Bank", "csharp", "/web/payments", "vitest"),
                                                 ("typescript-angular", "Bank", "csharp", "/web/lending", None)):
        for suite in "unit", "all":
            mutate(f"{name}-{suite}-mutate", lambda a=(sample, language, suite, "mutate", part): copy(*a), ".")
        if runner:
            add(f"{name}-all-strykerjs", lambda a=(sample, language, "all", "strykerjs", part), r=runner: with_strykerjs(copy(*a), r),
                ["npx", "stryker", "run"], stryker_counts("reports/mutation/mutation.json"))

    for sample in "Calculator", "Bank":
        for language in "rust", "go", "python":
            name = f"{language}-{sample.lower()}"
            fixtures = ["--mutate", "!**/internal/banktest/**"] if (language, sample) == ("go", "Bank") else []
            for suite in "unit", "all":
                mutate(f"{name}-{suite}-mutate", lambda a=(sample, language, suite, "mutate"): copy(*a), ".", *fixtures)
        lower = sample.lower()
        add(f"rust-{lower}-all-cargo-mutants", lambda s=sample: copy(s, "rust", "all", "cargo-mutants"),
            ["cargo", "mutants", "-j", str(os.cpu_count())], cargo_mutants_counts)
        add(f"go-{lower}-all-gremlins", lambda s=sample: copy(s, "go", "all", "gremlins"), ["gremlins", "unleash"], gremlins_counts)
        add(f"python-{lower}-all-mutmut", lambda s=sample: with_mutmut(copy(s, "python", "all", "mutmut"), s.lower()),
            ["bash", "-c", f"rm -rf mutants && {PYTHON} -m mutmut run"], mutmut_counts)
    return found


def with_strykerjs(directory, runner):
    if not os.path.exists(f"{directory}/stryker.config.json"):
        subprocess.run(["npm", "install", "--no-save", "@stryker-mutator/core@10.2.0", f"@stryker-mutator/{runner}-runner@10.2.0"],
                       cwd=directory, check=True, capture_output=True)
        config = {"testRunner": runner, "coverageAnalysis": "perTest", "reporters": ["json"], "allowEmpty": True}
        json.dump(config, open(f"{directory}/stryker.config.json", "w", encoding="utf-8"))
    return directory


def with_mutmut(directory, package):
    text = open(f"{directory}/pyproject.toml", encoding="utf-8").read()
    if "[tool.mutmut]" not in text:
        with open(f"{directory}/pyproject.toml", "a", encoding="utf-8") as f:
            f.write(f'\n[tool.mutmut]\nsource_paths = ["{package}"]\n')
    return directory


# Where mutate.net keeps what it compiled ahead of time. It is emptied before every run, as Mutato's is, unless
# MUTATE_BENCH_WARM is set; the compiler stays.
PRECOMPILED = f"{os.environ.get('XDG_DATA_HOME') or os.path.expanduser('~/.local/share')}/mutate.net/precompiled"


def measure(scenario, directory):
    for assembly in [] if WARM else glob.glob(f"{PRECOMPILED}/*.dll"):
        os.remove(assembly)
    command = [sys.executable, f"{REPO}/bench/measure_run.py", "--keep-output", "--cwd", directory, "--env", f"MUTATE_PYTHON={PYTHON}", "--"]
    result = subprocess.run(command + scenario.command, capture_output=True, text=True, check=True)
    return json.loads(result.stdout.strip().splitlines()[-1])


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--runs", type=int, default=3)
    parser.add_argument("--only", nargs="*", default=["*"])
    parser.add_argument("--results")
    parser.add_argument("--list", action="store_true")
    args = parser.parse_args()
    os.makedirs(WORK, exist_ok=True)
    for props in glob.glob(f"{SAMPLES}/Directory.*"):
        shutil.copy(props, WORK)
    for scenario in scenarios(args.runs):
        if not any(fnmatch.fnmatch(scenario.name, pattern) for pattern in args.only):
            continue
        if args.list:
            print(scenario.name)
            continue
        directory = scenario.directory()
        for run in range(0 if scenario.runs > 1 else 1, scenario.runs + 1):
            result = measure(scenario, directory)
            output = result.pop("output")
            try:
                result["counts"] = scenario.counts(output, directory)
            except (OSError, ValueError, IndexError, KeyError) as error:
                sys.exit(f"{scenario.name} wrote no report ({error!r}):\n{output[-1500:]}")
            print(f"{scenario.name} run {run}: {result['wallMs'] / 1000:.1f} s wall, {result['cpuMs'] / 1000:.0f} s CPU, "
                  f"{result['peakRssMb']:.0f} MB, exit {result['exitCode']}, {result['counts']}", flush=True)
            if run > 0 and args.results:
                with open(args.results, "a", encoding="utf-8") as f:
                    f.write(json.dumps({"name": scenario.name, "run": run, **result}) + "\n")


if __name__ == "__main__":
    main()
