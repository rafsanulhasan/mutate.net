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

57, listed in [mutators.md](mutators.md#java) and by `dotnet mutate list-mutators --language java`. They include the arithmetic of
`BigDecimal` and `BigInteger`, which is in methods: `a.add(b)` ↔ `a.subtract(b)`.

## Speed

On the [samples](benchmarks.md#the-two-samples-in-every-language), 4 vCPUs: the Calculator takes 11.3 s against 20.5 s with PIT 1.24.0, the Bank 77.3 s against
2 min 42 s.

## Known limits

- Surefire's own `includes`, `excludes`, `groups` and `excludedGroups` in the `pom.xml` are not read. Use `--test-filter`.
- Failsafe's `*IT` classes do not run.
- Only `.java` files are mutated. Kotlin, Scala and Groovy sources in the same module are compiled but get no mutants.
- Generated code is not mutated, and neither is what an annotation processor such as Lombok adds.
- Android projects and projects without a `java` plugin are not supported.
- Not tried on Windows or macOS.
