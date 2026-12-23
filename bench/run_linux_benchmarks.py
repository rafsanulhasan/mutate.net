#!/usr/bin/env python3
"""Runs the whole-run benchmarks on Linux, mutate.net next to each language's own mutation tool, and appends one JSON
line per measured run to the results file. Every run goes through bench/measure_run.py.

    python3 bench/run_linux_benchmarks.py [--runs 5] [--only 'rust-*' ...] [--results FILE]

Expects, in the repository this script sits in: a Release build of the tool and the engines (see
docs/benchmarks.md#linux), npm ci in js, samples/js-calculator and samples/jest-calculator. Tools: dotnet-stryker at
~/tools/stryker, cargo-mutants and Gremlins on PATH, mutmut in ~/mm/venv (with pytest), and the projects below:
strsim 0.11.1 in the cargo registry, go-udiff 0.4.2 in the Go module cache, more-itertools 11.2.1 in ~/oss.
StrykerJS runs in copies of the samples with @stryker-mutator/core and the runner plugin installed (STRYKERJS_DIR).
"""
import argparse
import fnmatch
import glob
import json
import os
import shutil
import subprocess
import sys
import time

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
HOME = os.path.expanduser("~")
TOOL = f"{REPO}/src/Mutate.Tool/bin/Release/net11.0/dotnet-mutate"
MEASURE = f"{REPO}/bench/measure_run.py"
WORK = "/tmp/mutate-bench"
PYTHON = f"{HOME}/mm/venv/bin/python"
STRYKER_NET = f"{HOME}/tools/stryker/dotnet-stryker"
STRYKERJS = os.environ.get("STRYKERJS_DIR", f"{HOME}/mb/strykerjs")
JS_ENV = {"MUTATE_JS_ENGINE": f"{REPO}/js/src/cli.mjs"}
RUST_CORE = f"{REPO}/rust/mutate-js-core/target/release/mutate-js-core"


def fresh_copy(source, name):
    target = f"{WORK}/{name}"
    if not os.path.exists(target):
        shutil.copytree(source, target, symlinks=True)
        subprocess.run(["chmod", "-R", "u+w", target], check=True)
    return target


def mutate(project, out, *extra):
    return [TOOL, "run", "--project", project, "--output", f"{WORK}/{out}", "--no-result-cache", *extra]


def scenarios():
    strsim = glob.glob(f"{HOME}/.cargo/registry/src/*/strsim-0.11.1")[0]
    udiff = f"{HOME}/go/pkg/mod/github.com/aymanbagabas/go-udiff@v0.4.2"
    more_itertools = f"{HOME}/oss/more_itertools-11.2.1"
    s = []

    def add(name, command, cwd=None, env=None, runs=None, warmup=True, prepare=None):
        s.append(dict(name=name, command=command, cwd=cwd, env=env or {}, runs=runs, warmup=warmup, prepare=prepare))

    # C#
    add("csharp-calculator-mutate", mutate("Calculator.csproj", "cs", "--no-cache"), cwd=f"{REPO}/samples/Calculator")
    add("csharp-calculator-stryker", [STRYKER_NET, "--test-runner", "mtp", "--skip-version-check", "-r", "json", "-O", f"{WORK}/sn1"],
        cwd=f"{REPO}/samples/Calculator.Tests")
    add("csharp-core-mutate", mutate("src/Mutate.Core/Mutate.Core.csproj", "core", "--test-project",
        "tests/Mutate.Core.Tests/Mutate.Core.Tests.csproj", "--property", "TargetFramework=net11.0"), cwd=REPO)
    add("csharp-core-stryker", [STRYKER_NET, "--test-runner", "mtp", "--skip-version-check", "-r", "json", "-O", f"{WORK}/sn2"],
        cwd=f"{REPO}/tests/Mutate.Core.Tests")

    # JavaScript/TypeScript
    for sample in "js-calculator", "jest-calculator":
        directory = f"{REPO}/samples/{sample}"
        add(f"js-{sample}-babel", mutate(".", f"{sample}-babel"), cwd=directory, env={**JS_ENV, "MUTATE_JS_CORE": "babel"})
        add(f"js-{sample}-rust", mutate(".", f"{sample}-rust"), cwd=directory, env={**JS_ENV, "MUTATE_JS_CORE": RUST_CORE})
        add(f"js-{sample}-strykerjs", ["npx", "stryker", "run"], cwd=f"{STRYKERJS}/{sample}")

    # Rust
    rc = f"{REPO}/samples/rust-calculator"
    add("rust-calculator-mutate", mutate(f"{WORK}/rc-mutate", "rc-out"), prepare=lambda: fresh_copy(rc, "rc-mutate"))
    add("rust-calculator-cargo-mutants-j8", ["cargo", "mutants", "-j", "8"], cwd=f"{WORK}/rc-cm",
        prepare=lambda: fresh_copy(rc, "rc-cm"))
    add("rust-calculator-cargo-mutants-j1", ["cargo", "mutants"], cwd=f"{WORK}/rc-cm1",
        prepare=lambda: fresh_copy(rc, "rc-cm1"))
    add("rust-strsim-mutate", mutate(f"{WORK}/strsim-mutate", "strsim-out"), prepare=lambda: fresh_copy(strsim, "strsim-mutate"))
    add("rust-strsim-cargo-mutants-j8", ["cargo", "mutants", "-j", "8"], cwd=f"{WORK}/strsim-cm", runs=1,
        prepare=lambda: fresh_copy(strsim, "strsim-cm"))

    # Go
    gc = f"{REPO}/samples/go-calculator"
    add("go-calculator-mutate", mutate(f"{WORK}/gc-mutate", "gc-out"), prepare=lambda: fresh_copy(gc, "gc-mutate"))
    add("go-calculator-gremlins", ["gremlins", "unleash"], cwd=f"{WORK}/gc-gremlins", prepare=lambda: fresh_copy(gc, "gc-gremlins"))
    add("go-udiff-mutate", mutate(f"{WORK}/udiff-mutate", "udiff-out"), prepare=lambda: fresh_copy(udiff, "udiff-mutate"))
    add("go-udiff-gremlins", ["gremlins", "unleash"], cwd=f"{WORK}/udiff-gremlins", runs=1, warmup=False,
        prepare=lambda: fresh_copy(udiff, "udiff-gremlins"))

    # Python
    pc = f"{REPO}/samples/python-calculator"
    for mode in "monitoring", "switch":
        add(f"python-calculator-{mode}", mutate(f"{WORK}/pc-{mode}", f"pc-{mode}-out", "--python-coverage", mode),
            env={"MUTATE_PYTHON": PYTHON}, prepare=lambda mode=mode: fresh_copy(pc, f"pc-{mode}"))
    add("python-calculator-mutmut", ["bash", "-c", f"rm -rf mutants && {HOME}/mm/venv/bin/mutmut run"], cwd=f"{HOME}/mm/sample")
    for mode in "monitoring", "switch":
        add(f"python-more-itertools-{mode}", mutate(f"{WORK}/mi-{mode}", f"mi-{mode}-out", "--python-coverage", mode),
            env={"MUTATE_PYTHON": PYTHON}, runs=1, warmup=False, prepare=lambda mode=mode: fresh_copy(more_itertools, f"mi-{mode}"))
    add("python-more-itertools-mutmut", ["bash", f"{HOME}/oss/run-mm.sh"], runs=1, warmup=False)
    return s


def measure(scenario):
    command = [sys.executable, MEASURE, "--keep-output"]
    if scenario["cwd"]:
        command += ["--cwd", scenario["cwd"]]
    for key, value in scenario["env"].items():
        command += ["--env", f"{key}={value}"]
    result = subprocess.run(command + ["--"] + scenario["command"], capture_output=True, text=True)
    return json.loads(result.stdout.strip().splitlines()[-1])


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--runs", type=int, default=5)
    parser.add_argument("--only", nargs="*", default=[])
    parser.add_argument("--results", default=f"{HOME}/mb/linux-results.jsonl")
    args = parser.parse_args()
    os.makedirs(WORK, exist_ok=True)
    os.makedirs(os.path.dirname(args.results), exist_ok=True)
    env_path = f"{HOME}/.dotnet:{HOME}/.cargo/bin:{HOME}/go-sdk/bin:{HOME}/go/bin:{HOME}/node/bin:{os.environ['PATH']}"
    os.environ.update(PATH=env_path, DOTNET_ROOT=f"{HOME}/.dotnet", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    for scenario in scenarios():
        if args.only and not any(fnmatch.fnmatch(scenario["name"], p) for p in args.only):
            continue
        if scenario["prepare"]:
            scenario["prepare"]()
        runs = scenario["runs"] or args.runs
        for i in range(0 if scenario["warmup"] else 1, runs + 1):
            r = measure(scenario)
            output = r.pop("output")
            print(f"{time.strftime('%H:%M:%S')} {scenario['name']} run {i}: {r['wallMs']:.0f} ms wall, "
                  f"{r['cpuMs']:.0f} ms CPU, {r['peakRssMb']:.0f} MB, exit {r['exitCode']}", flush=True)
            if i == 0:
                continue
            with open(args.results, "a") as f:
                # The tool's summary sits above its list of survivors, which can be long: keep its lines whole.
                summary = [line for line in output.splitlines() if line.startswith(("Mutants ", "Not counted ", "Score ", "Python coverage"))]
                f.write(json.dumps({"name": scenario["name"], "run": i, **r, "summary": summary, "tail": output[-4000:]}) + "\n")


if __name__ == "__main__":
    main()
