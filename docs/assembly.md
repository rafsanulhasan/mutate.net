# Assembly

**Experimental.** Support for hand-written assembly is new in preview 8. It was tried on Linux only: on x64, and on Arm64 through an emulator
(QEMU). Check surprising results, and please [report them](https://github.com/rafsanulhasan/mutate.net/issues).

Assembly source files are mutated along with the C and C++ of a CMake project, with the same command:

```sh
dotnet mutate --project CMakeLists.txt                       # C, C++ and assembly
dotnet mutate --project . --mutate "**/*.S"                  # the assembly alone
```

To mutate the machine code that a compiler made from C, C++, Rust or Go, see [native.md](native.md).

## What it reads

| Assembler | Files | Processor | Systems |
| --- | --- | --- | --- |
| GNU assembler, as GCC and Clang have it (AT&T and Intel syntax) | `.s`, `.S` | x64 | Linux; macOS not tried |
| GNU assembler | `.s`, `.S` | Arm64 | Linux; macOS not tried |
| NASM | `.asm`, `.nasm` | x64 | Linux; Windows and macOS not tried |

The project needs what [C and C++](c-and-cpp.md#what-it-needs) need: CMake, a compiler, and tests that CTest lists. The tests can be in any language
that calls the assembly. A project with `LANGUAGES ASM` or `ASM_NASM` alone works too.

Files that the build does not use, such as those for another processor, are named in one warning and get no mutants. The processor is the one
CMake builds for, so with a toolchain for Arm64 and an emulator you can mutate Arm64 code on an x64 computer:

```sh
dotnet mutate --project . --property CMAKE_SYSTEM_NAME=Linux --property CMAKE_SYSTEM_PROCESSOR=aarch64 \
  --property CMAKE_C_COMPILER=aarch64-linux-gnu-gcc --property CMAKE_ASM_COMPILER=aarch64-linux-gnu-gcc \
  --property "CMAKE_CROSSCOMPILING_EMULATOR=qemu-aarch64;-L;/usr/aarch64-linux-gnu"
```

## How it works

All mutants of a file are assembled at once, in a copy. In front of each mutated instruction stands a jump through a place in memory, which leads
either to the instruction or to its mutant. The jump changes no register, no flag and nothing on the stack, so the code around it
notices nothing but the time and the size. Each mutant then runs in new processes, with only the tests that reach it, as in
[C and C++](c-and-cpp.md#how-it-works). [Endless loops](loop-detection.md) stop at the hit limit.

mutate.net's own tests make the same changes by hand and compare the verdicts.

## Mutators

26, listed in [mutators.md](mutators.md#assembly) and by `dotnet mutate list-mutators --language assembly`:

| Group | Examples |
| --- | --- |
| Arithmetic | `add` ↔ `sub`, `inc` ↔ `dec`, `imul` → `add`, `mulsd` ↔ `divsd`, `minsd` ↔ `maxsd`, `neg` removed |
| Bits | `and` ↔ `or`, `xor` → `and`, `shl` ↔ `shr`, `sar` → `shr`, `rol` ↔ `ror`, `not` removed |
| Conditions | `jl` → `jge` and `jle`, also for `setl`, and `b.lt`, `cset` on Arm64; only the opposite for `cmovl`, and `csel`, `cbz` on Arm64 |
| Numbers | a loaded number + 1; `movsx` ↔ `movzx` |
| Effects | a store (except to the stack) or a call removed |

A mutant that puts zeros where the sign belongs, or moves the boundary of a comparison that never meets it, often changes nothing the function
promises. Expect more such equivalent mutants than in C.

## Samples

The [Calculator and the Bank in C](../samples/README.md#assembly) have part of their code in assembly too, and run the same tests on it:

```sh
cd samples/Calculator/c
dotnet mutate --property ASSEMBLY=ON --mutate "**/*.S"       # GNU assembler; for the Bank "**/*.asm", NASM
```

| | Mutants | Killed | Survived | No coverage | Score | Not counted | Time |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Calculator (GNU assembler) | 192 | 168 | 24 | 0 | 87.5% | 9 | 7 s |
| Bank (NASM) | 256 | 211 | 40 | 5 | 82.4% | 8 | 18 s |

Measured once on 4 cores, with unit and integration tests. Not counted are hit limits and timeouts, as in preview8; from preview9 on they count as killed once a second look confirms them.

## Known limits

- Only CMake with CTest.
- Not mutated, with a warning: files for Microsoft's assembler (MASM), GNU assembler files on Windows, and other processors, such as 32-bit x86.
- Not mutated, without a warning: NASM files when the build is for Arm64; code inside macros, `.rept` and `%rep`; 16-bit and 32-bit parts; instructions that use their own
  address (`.` or `$`); the numbers of system calls; stack pointer arithmetic.
- Not supported: assembly inside other languages (`asm` in C, `global_asm!` in Rust) and Go's own assembler.
- Code that measures its own size or timing sees the added jumps.
- With `--property`, a file that the build leaves out can still be C or C++: its mutants show as not covered. Use `--mutate` to leave them out.
