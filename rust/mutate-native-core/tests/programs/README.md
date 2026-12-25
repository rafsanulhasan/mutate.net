`joined.c`, compiled for the tests in `src/analyze.rs`. gcc and clang place the comparisons joined by `&&` and `||` differently, and
the tests read all six programs on any machine. They are never run. The one for Windows has its lines, without columns, in a program
database, and the one for macOS in a folder beside it. After a change, build them again:

```sh
flags="-g -O0 -nostdlib -static -ffreestanding -fno-asynchronous-unwind-tables -ffile-prefix-map=$PWD=."
gcc $flags joined.c -o gcc-x64
aarch64-linux-gnu-gcc $flags joined.c -o gcc-arm64
clang $flags joined.c -o clang-x64
clang --target=aarch64-linux-gnu $flags joined.c -o clang-arm64
clang --target=x86_64-w64-windows-gnu -g -O0 -nostdlib -ffreestanding -fno-asynchronous-unwind-tables -gcodeview -gno-column-info \
  -fuse-ld=lld -Wl,-e,_start,--pdb=windows-x64.pdb joined.c -o windows-x64.exe
clang --target=arm64-apple-macos13 -g -O0 -ffreestanding -c joined.c -o macos.o
ld64.lld -arch arm64 -platform_version macos 13.0 13.0 -undefined dynamic_lookup -e __start macos.o -o macos-arm64
dsymutil macos-arm64  # only macos-arm64.dSYM/Contents/Resources/DWARF/macos-arm64 is needed
```
