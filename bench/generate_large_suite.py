#!/usr/bin/env python3
"""Generates a synthetic C# library and an xUnit v3 (Microsoft.Testing.Platform) test project for scaling runs.

    python3 bench/generate_large_suite.py <target-dir> [--classes 300] [--tests-per-class 34]

The default makes 300 classes (about 6,000 mutants) and 10,200 tests, in <target-dir>/Big and <target-dir>/Big.Tests.
Odd classes carry the trait Category=Slow, even ones Category=Fast, so --test-filter can be tried on it. Then:

    cd <target-dir>/Big.Tests && dotnet mutate --test-filter "FullyQualifiedName~Big.Tests.Calc1"
"""
import argparse
import os

LIBRARY = """namespace Big;

public static class Calc{i}
{{
    public static int Add(int a, int b) => a + b + {i};

    public static int Scale(int a) => a * {k} - {i};

    public static int Clamp(int value, int low, int high)
    {{
        if (value < low)
        {{
            return low;
        }}

        if (value > high)
        {{
            return high;
        }}

        return value;
    }}

    public static bool IsBig(int value) => value >= {i} && value != 0;

    public static string Describe(int value) => value switch
    {{
        0 => "zero",
        < 0 => "negative",
        _ => "positive",
    }};

    public static int Sum(int[] values)
    {{
        int total = 0;
        for (int i = 0; i < values.Length; i++)
        {{
            total += values[i];
        }}

        return total;
    }}
}}
"""


def tests_for(i: int, count: int) -> str:
    k = i % 7 + 2
    category = "Slow" if i % 2 else "Fast"
    lines = [
        "namespace Big.Tests;",
        "",
        f'[Trait("Category", "{category}")]',
        f"public class Calc{i}Tests",
        "{",
    ]
    makers = [
        lambda n: f"Assert.Equal({n} + {n + 1} + {i}, Calc{i}.Add({n}, {n + 1}));",
        lambda n: f"Assert.Equal({n} * {k} - {i}, Calc{i}.Scale({n}));",
        lambda n: f"Assert.Equal({min(max(n, 3), 20)}, Calc{i}.Clamp({n}, 3, 20));",
        lambda n: f"Assert.Equal({'true' if n >= i and n != 0 else 'false'}, Calc{i}.IsBig({n}));",
        lambda n: f'Assert.Equal("{"zero" if n == 0 else "positive"}", Calc{i}.Describe({n}));',
        lambda n: f"Assert.Equal({n * 3 + 3}, Calc{i}.Sum([{n}, {n + 1}, {n + 2}]));",
    ]
    for t in range(count):
        n = t * 3 % 40
        body = makers[t % len(makers)](n)
        lines.append("    [Fact]")
        lines.append(f"    public void Test{t:03}() => {body}")
        lines.append("")
    lines[-1] = "}"
    return "\n".join(lines) + "\n"


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("target")
    parser.add_argument("--classes", type=int, default=300)
    parser.add_argument("--tests-per-class", type=int, default=34)
    args = parser.parse_args()

    lib = os.path.join(args.target, "Big")
    tests = os.path.join(args.target, "Big.Tests")
    os.makedirs(lib, exist_ok=True)
    os.makedirs(tests, exist_ok=True)
    with open(os.path.join(args.target, "Directory.Build.props"), "w") as f:
        f.write("<Project>\n  <PropertyGroup>\n    <Nullable>enable</Nullable>\n    <ImplicitUsings>enable</ImplicitUsings>\n"
                "    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n</Project>\n")
    with open(os.path.join(args.target, "Directory.Packages.props"), "w") as f:
        f.write("<Project />\n")
    with open(os.path.join(lib, "Big.csproj"), "w") as f:
        f.write('<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n'
                "  </PropertyGroup>\n</Project>\n")
    with open(os.path.join(tests, "Big.Tests.csproj"), "w") as f:
        f.write('<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n'
                "    <OutputType>Exe</OutputType>\n    <IsPackable>false</IsPackable>\n  </PropertyGroup>\n  <ItemGroup>\n"
                '    <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.4" />\n    <Using Include="Xunit" />\n'
                '  </ItemGroup>\n  <ItemGroup>\n    <ProjectReference Include="..\\Big\\Big.csproj" />\n  </ItemGroup>\n</Project>\n')
    for i in range(args.classes):
        with open(os.path.join(lib, f"Calc{i}.cs"), "w") as f:
            f.write(LIBRARY.format(i=i, k=i % 7 + 2))
        with open(os.path.join(tests, f"Calc{i}Tests.cs"), "w") as f:
            f.write(tests_for(i, args.tests_per_class))
    print(f"{args.classes} classes, {args.classes * args.tests_per_class} tests in {args.target}")


if __name__ == "__main__":
    main()
