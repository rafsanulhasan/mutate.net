# Leaving mutants out

Some mutants are not worth a test: a text that only people read, a change that makes no difference, a file that a tool wrote. mutate.net has five
ways to leave them out:

| Way | Where | For |
| --- | --- | --- |
| [Comments and blocks](#comments-and-blocks) | in the source, every language | one line, or a few |
| [`[ExcludeFromMutationCoverage]`](#the-attribute) | in the source, C# and F# | a method, a class, a namespace, the project |
| [`.editorconfig`](#levels-in-editorconfig) | in the repository, every language | a mutator in some of the files; also how much a survivor weighs |
| [Ignored methods](#methods-whose-calls-get-no-mutants) | settings or command line, C# and F# | calls such as logging |
| [`--exclude-mutator` and `--mutate`](#files-lines-and-mutators) | settings or command line, every language | mutators, files and lines of the whole run |

Mutants that are left out are not tested and do not count in the score. They stay in the reports as ignored, with what left them out and your reason.
Take the comment or the setting away and they are tested in the next run.

The examples are from the [Bank sample](../samples/Bank).

## Names and reasons

Every form takes no name, for all mutants, or as many as you like, with a comma or a space between them. A name is a mutator id, such as
`rel.lt-to-le`, or a group, such as `arith.*`. `dotnet mutate list-mutators` and [mutators.md](mutators.md) list them.

What follows ` -- ` in a comment is the reason. The attribute has `Reason` for it.

A name that does not exist stops the run before the first test, with exit code 2, the file, the line and the nearest name:

```
Money.cs:48: there is no mutator 'rel.lt-to-lte'. Did you mean 'rel.lt-to-le'? Run 'list-mutators' to see them all.
```

## Comments and blocks

```csharp
public Money Abs() => Amount < 0m ? Negate() : this; // mutate-disable-line rel.lt-to-le -- the negative of 0 is 0

// #START MUTATE_DISABLE_LINES string.*, linq.* -- shown to people only
...
// #START MUTATE_ENABLE_LINES string.to-empty
...
// #END MUTATE_ENABLE_LINES
// #END MUTATE_DISABLE_LINES
```

| Form | Covers the mutants that start |
| --- | --- |
| `mutate-disable-next-line` | on the line after the comment |
| `mutate-disable-line` | on the comment's own line |
| `#START MUTATE_DISABLE_LINES` to `#END MUTATE_DISABLE_LINES` | on the lines between the two |
| `#START MUTATE_ENABLE_LINES` to `#END MUTATE_ENABLE_LINES` | on the lines between the two, and switches them on again inside something wider that is off |

- The report names the line of every mutant. A mutant that starts on another line than the comment covers is still tested, such as the removal of a call
  that starts two lines above.
- Blocks can stand in each other. A block without its end, or two that cross, stops the run and names the line.
- Case does not matter in these words, only in the names of mutators.

Each language uses its own comments:

| Language | Comment | Also |
| --- | --- | --- |
| C# | `//` or `/* */` | `#region MUTATE_DISABLE_LINES` or `#region MUTATE_ENABLE_LINES` to `#endregion`; [Stryker's comments](#strykers-comments) |
| F# | `//` or `(* *)` | |
| Blazor (`.razor`) and Razor (`.cshtml`) | `@* *@` in markup; `//`, `/* */` or `@* *@` in `@code`, `@functions` and `@{ }` | `#region`, as in C#, in the code |
| JavaScript, TypeScript | `//` or `/* */`; in JSX `{/* */}` | |
| Go, Java | `//` or `/* */` | |
| Rust | `//` or `/* */` | `#[mutants::skip]` on an item, for all its mutants |
| Python | `#` | `# pragma: no mutate` on the line, for all its mutants |
| C, C++ | `//` or `/* */` | |
| PHP | `//`, `#` or `/* */` | |
| Assembly | the comment of your assembler: `#`, `//`, `;` or `/* */` | |

[Compiled code](#compiled-code) follows the comments in its source.

### Stryker's comments

C# also reads the comments of Stryker.NET, with Stryker's names of mutators, and they cover the same code there and here:

```csharp
// Stryker disable once Equality : the negative of 0 is 0
public Money Abs() => Amount < 0m ? Negate() : this;

// Stryker disable String, Linq
// Stryker restore all
```

A name that Stryker does not have gives a warning, not an error. See [migrating from Stryker.NET](migrating-from-stryker.md).

## The attribute

`[ExcludeFromMutationCoverage]` goes on an assembly, class, struct, interface, constructor, method, property or event in C# and F#, and covers
everything inside. It comes with the package [MutateNet.Testing](../src/Mutate.Testing/README.md):

```csharp
[ExcludeFromMutationCoverage("string.*", Reason = "The text is for people only.")]
public override string ToString() => ...
```

- On one part of a partial class or method it covers all parts. That is the way to leave out what a source generator writes for your class.
- It can be repeated, so that each reason has its own mutants.
- It is found by its name, in any namespace. You can declare it yourself instead of using the package.
- The compiler does not write it into your assembly, so your application ships nothing of it. With `PrivateAssets="all"` on the package reference,
  your own package does not depend on MutateNet.Testing either.

`[ExcludeFromCodeCoverage]` does not leave mutants out. It is about coverage, and the code it stands on can still be wrong. Its mutants show as not
covered or as survivors; use this attribute beside it when you want neither.

### For a whole project, in one file

On the assembly, the attribute covers the project. With the `Scope` and `Target` of .NET's `SuppressMessage`, it covers one part of it:

```csharp
// MutationSuppressions.cs
[assembly: ExcludeFromMutationCoverage("string.*", Reason = "The texts are checked by hand.")]
[assembly: ExcludeFromMutationCoverage("arith.*", Scope = "type", Target = "~T:Bank.Domain.Money", Reason = "...")]
```

`Scope` is `namespace`, `namespaceanddescendants`, `type` or `member`, and `Target` a documentation id: `~N:`, `~T:`, `~M:`, `~P:` or `~E:` and the full
name. A target that is not there is a warning, because it may be there for another target framework.

## Levels in .editorconfig

A level says how much a survivor weighs, for one mutator, a group or all of them. It goes by path, so it works in every language:

```ini
[*.cs]
mutate_mutator.default.severity = warning
mutate_mutator.arith.severity = error
mutate_mutator.arith.mod-to-mul.severity = none

[src/Bank.Contracts/**.cs]
mutate_mutator.default.severity = none
```

| Level | A survivor |
| --- | --- |
| `error` | is an error in the console and on GitHub, and the run ends with exit code 5, whatever the score |
| `warning` | is a warning. This is the default |
| `suggestion` | is a note |
| `silent` | is only in the report files |
| `none` | does not exist: the mutant is not tested, and is reported as ignored |

- Only `none` changes the score. `--break-at` still judges the score alone, and its exit code 3 comes before 5.
- `--fail-on-survivors` does not count survivors at `suggestion` and `silent`.
- A single mutator beats its group, and a group beats `default`. Write groups without `.*`: a line with a `*` in its key is not valid in `.editorconfig`.
- A level does not switch on a mutator that the [profile](mutator-profiles.md) leaves out.
- The files are found as editors find them: from the folder of the source file up to the first one with `root = true`.

## Methods whose calls get no mutants

`--ignore-method`, or `ignoreMethods` in the settings, takes the names of methods. A call of one gets no mutants, and neither do its arguments. It is for C#
and F#, and does what `ignore-methods` does in Stryker.NET:

```json
{ "ignoreMethods": ["*Log*", "Console.Write*", "ArgumentException.ctor"] }
```

`*` stands for any text without a dot, and case does not matter. A name before the dot limits it to a type, and `.ctor` is a constructor.

## Files, lines and mutators

```powershell
dotnet mutate --mutate "!Statements/**"             # not these files
dotnet mutate --mutate "Domain/Money.cs:40-52"      # only these lines
dotnet mutate --exclude-mutator "string.*"          # not these mutators
```

`mutate` and `excludeMutators` are the same in the [settings](configuration.md#all-settings). Mutants outside the files and lines are not made, so they are not in
the reports. Those of `--exclude-mutator` are not either.

## Which one wins

From strongest to weakest:

1. What the run leaves out: `--exclude-mutator`, `--ignore-method` and their settings. Nothing in the code brings those back.
2. The closest one in the code that names the mutant: its line, the innermost block, the method, the class, and so on up to the assembly. One with a `Target`
   counts as if it stood there.
3. `.editorconfig`.

So a class can leave out `arith.*` and one block in it can test them again with `#START MUTATE_ENABLE_LINES arith.*`.

## Compiled code

IL, Java bytecode, WebAssembly, LLVM IR and machine code need no form of their own. Each mutant there has a file and a line in the source, from the debug
information, so the comments, blocks and `.editorconfig` of the source count for it too. That includes Kotlin, Scala and Groovy with
[`--bytecode`](java.md).

- The names are those of the compiled mutators, such as `il.arith.*` or `native.compare.*`. A comment without a name covers both kinds.
- What Lombok adds is at the line of its annotation, so a comment above `@Data` covers it.
- A generated file is written again by the next build. Use `.editorconfig` for it, or the attribute on your part of a partial class.
- Debug information often has the line only. Then every mutant of the line counts as starting on it.
