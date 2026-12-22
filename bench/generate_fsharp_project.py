#!/usr/bin/env python3
"""Writes a larger F# library with tests: samples/fsharp-calculator repeated, every copy in a namespace of its own.

    python3 bench/generate_fsharp_project.py <folder> [copies, default 25]
    dotnet mutate run --project <folder>/Calculator
"""
import re
import shutil
import sys
from pathlib import Path

samples = Path(__file__).resolve().parent.parent / "samples"
target = Path(sys.argv[1])
copies = int(sys.argv[2]) if len(sys.argv) > 2 else 25

target.mkdir(parents=True)
for name in ("Directory.Build.props", "Directory.Packages.props"):
    shutil.copy(samples / name, target / name)

for project in ("Calculator", "Calculator.Tests"):
    source = samples / "fsharp-calculator" / project
    (target / project).mkdir()
    for path in source.glob("*.fs"):
        for copy in range(1, copies + 1):
            text = path.read_text(encoding="utf-8").replace("FsCalculator", f"FsCalculator{copy}")
            (target / project / f"{path.stem}{copy}.fs").write_text(text, encoding="utf-8")

    text = (source / f"{project}.fsproj").read_text(encoding="utf-8")
    repeated = re.sub(
        r'^(\s*<Compile Include="\w+)(\.fs" />\n)',
        lambda m: "".join(f"{m[1]}{copy}{m[2]}" for copy in range(1, copies + 1)),
        text,
        flags=re.MULTILINE,
    )
    (target / project / f"{project}.fsproj").write_text(repeated, encoding="utf-8")
