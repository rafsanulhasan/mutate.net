# Java

**Experimental.** Java support is new in preview 8. It was tried on the [samples](../samples/README.md) and small projects, on Linux
only. Check surprising results, and please [report them](https://github.com/rafsanulhasan/mutate.net/issues).

```sh
dotnet mutate --project pom.xml            # or build.gradle, build.gradle.kts, or the folder
```

## What it needs

| | |
| --- | --- |
| JDK | 11 or later: `MUTATE_JAVA`, else `JAVA_HOME`, else `java` on the PATH. A JRE is not enough |
| Build tool | Maven or Gradle: the project's wrapper (`mvnw`, `gradlew`), else the one on the PATH |
| Tests | JUnit 4, 5 or 6, or TestNG |

One run mutates one module. In a build with several modules, name the module's own `pom.xml` or `build.gradle`; the modules it depends on
are built too.

## How it works

1. Maven or Gradle compiles the project and its tests once, and tells where the classes and libraries are.
2. The engine writes every mutant into copies of the sources, behind a switch, and a warm compiler compiles the copies into a folder that
   comes first on the tests' classpath. A mutant that does not compile is left out and shown as a compile error. The project's own
   files stay as they are.
3. The tests run on the JUnit Platform in one JVM to record which test method reaches which mutant. They run twice there, to find code that
   runs only once per process.
4. Mutants run in warm JVMs, with only the tests that reach them. Code that runs once per process (static initializers and caches) gets a new
   JVM per mutant.

Endless loops stop at the [hit limit](loop-detection.md), and the JVM goes on.

## Choosing tests

Without options, a Maven project runs the classes that Surefire takes by default (`*Test`, `Test*`, `*Tests`, `*TestCase`), and a Gradle
project all test classes. A test's tags (JUnit 4 categories, TestNG groups) are its `Category`:

```sh
dotnet mutate --project pom.xml --test-filter "Category!=integration"
```

## Mutators

99, 42 of them for RxJava and Reactor ([reactive.md](reactive.md)), listed in [mutators.md](mutators.md#java) and by `dotnet mutate list-mutators --language java`. They include the arithmetic of
`BigDecimal` and `BigInteger`, which is in methods: `a.add(b)` ↔ `a.subtract(b)`.

In compiled classes there are 28 more, all with ids that start with `bytecode.`; see [below](#mutating-the-compiled-classes).

## Mutating the compiled classes

`--bytecode` (`"bytecodeMutation"` in mutate.json) puts mutants in the `.class` files. It is off by default.

| Value | What it mutates |
| --- | --- |
| `off` | Nothing: only `.java` files are mutated, in source |
| `generated` | On top of the source mutants, the code they do not reach: what Lombok adds, what MapStruct and other annotation processors write, and the Kotlin, Scala and Groovy code of the module |
| `all` | Every class, instead of the source mutants |

```sh
dotnet mutate --project pom.xml --bytecode generated
```

The project's own build compiles the classes. mutate.net then adds all mutants to copies of them at once, in one or two seconds, with
[ASM](https://asm.ow2.io/) 9.11.1, which your build tool downloads from your repositories. Coverage, the hit limit, warm JVMs, the result cache and
the reports work as for source mutants. In `mutate-report.json` these mutants have `"origin": "bytecode"`.

**Where a mutant is.** A class file knows the line of an instruction but not its column. mutate.net matches the instructions of a line with the
operators and literals written there. When their numbers differ, that line gets no such mutants, so what a compiler adds by itself is left alone.
Code from Lombok has no text at all: its mutants are shown at the annotation, and the description names the method, such as `bytecode of
equals(): == to !=`. `hashCode` is left out there, because every hash code is a correct one.

**Which one to use.** Keep the source mutants for Java. `all` has no mutators for return values, conditions with `&&` and `||`, or
`BigDecimal`, but more for numbers and texts:

| Sample | Source mutation | Time | `--bytecode all` | Time |
| --- | ---: | ---: | ---: | ---: |
| Calculator | 302 mutants | 17 s | 282 mutants | 19 s |
| Bank | 2,338 mutants | 1 min 25 s | 1,983 mutants | 3 min 35 s |

Measured on 4 cores, in other runs than those under [Speed](#speed), so compare these times only with each other. Compiling is not what takes the time, so skipping it saves little. The Bank takes longer because 195 of its bytecode mutants
are in values that are set once per process, and each of those needs a new JVM. Where both change the same thing, 1,142 of 1,143 verdicts are the
same; the other one depends on which test runs first.

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language), 4 vCPUs: the Calculator takes 11.3 s against 20.5 s with PIT 1.24.0, the Bank 77.3 s against
2 min 42 s. mutate.net tested 302 and 2,338 mutants there, PIT with its default mutators 264 and 1,975. Only mutate.net's Calculator time is a median, of 3 runs;
the others are single runs.

## Known limits

- Surefire's own `includes`, `excludes`, `groups` and `excludedGroups` in the `pom.xml` are not read, and neither are the tag and group filters of
  Gradle's `test` task. Use `--test-filter`.
- Surefire's `argLine` and `systemPropertyVariables`, and `jvmArgs` and `systemProperty` in Gradle, are not used either: the tests run in a plain JVM.
  Tests that need them fail before the first mutant, and the run stops.
- Failsafe's `*IT` classes do not run.
- `// mutate-disable-next-line` comments are not read in Java files. Use `--exclude-mutator` or `--mutate`.
- Without `--bytecode`, only `.java` files are mutated: no Kotlin, Scala, Groovy or generated code.
- `--bytecode` finds Kotlin, Scala and Groovy sources in `src/main/kotlin`, `src/main/scala` and `src/main/groovy`, next to `src/main/java`. Runs were
  tried with Java, Lombok, MapStruct and Kotlin. For Scala and Groovy only the changed classes of libraries were checked, with the JVM's
  verifier.
- In Kotlin, `if (open)` and the other conditions without an operator get no mutants.
- Android projects and projects without a `java` plugin are not supported.
- The [code coverage](code-coverage.md) in the report is of `.java` files. A project that cannot download JaCoCo has none.
- Not tried on Windows or macOS.
