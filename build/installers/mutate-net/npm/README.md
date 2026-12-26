# mutate-net

The **JavaScript and TypeScript** package of mutate.net, a fast, cross-platform, polyglot mutation testing
tool. It runs your tests on Vitest 5+, Jest 30+, Mocha 8.2+, Jasmine 4+, Karma, Cucumber 9+, `node:test`,
node-tap and tape, or any other test command.

```shell
npm install --save-dev mutate-net
npx mutate-net
```

It makes small, deliberate bugs in your code (`a + b` becomes `a - b`, `x > 0` becomes `x >= 0`) and runs your tests
against each one. A bug that no test notices points at a gap in your tests. The report is
`.mutate/mutate-report.html`.

```shell
npx mutate-net run --since main        # only what changed since main
npx mutate-net run --break-at 70       # exit code 3 below a score of 70
npx mutate-net run --ts-checker        # leave out mutants that do not type-check
npx mutate-net --help
```

Settings can live in a `mutate.json` (`npx mutate-net init` writes one).

Needs Node.js 22.12 or later, on Windows, macOS 15+ (not tested on a Mac yet) or Linux with glibc, x64 or
arm64. No .NET is needed. The program comes in a package of its own per platform (`@mutate-net/linux-x64`, ...),
which npm picks; do not install with `--omit=optional`.

This package covers JavaScript and TypeScript. For C#, F#, Rust, Go, Python, Java, C, C++ and PHP, install mutate.net
[another way](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/installation.md).

[Documentation](https://github.com/rafsanulhasan/mutate.net#readme) ·
[Changelog](https://github.com/rafsanulhasan/mutate.net/blob/main/CHANGELOG.md) · MIT
