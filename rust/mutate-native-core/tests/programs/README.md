`joined.c`, compiled for the tests in `src/analyze.rs`. gcc and clang place the comparisons joined by `&&` and `||` differently, and
the tests read all four programs on any machine. They are never run. After a change, build them again:

```sh
flags="-g -O0 -nostdlib -static -ffreestanding -fno-asynchronous-unwind-tables -ffile-prefix-map=$PWD=."
gcc $flags joined.c -o gcc-x64
aarch64-linux-gnu-gcc $flags joined.c -o gcc-arm64
clang $flags joined.c -o clang-x64
clang --target=aarch64-linux-gnu $flags joined.c -o clang-arm64
```
