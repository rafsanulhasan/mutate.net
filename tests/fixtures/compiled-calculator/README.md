A small C program, compiled, for `tests/Mutate.Compiled.Tests`: to WebAssembly (`calculator.wasm`) and to machine code (`calculator` for
Linux x64, `calculator.exe` for Windows x64). They are in the repository, so the tests need no C compiler. `main` returns 0 when the calculator is right. After a change, build them again, with
[Emscripten](https://emscripten.org) and with clang (and mingw-w64, for the last one):

```sh
emcc -g -O0 -sSTANDALONE_WASM -ffile-prefix-map=$PWD=. src/calculator.c tests/main.c -o calculator.wasm
clang -g -O0 -ffile-prefix-map=$PWD=. src/calculator.c tests/main.c -o calculator
clang -target x86_64-w64-mingw32 -g -O0 -ffile-prefix-map=$PWD=. src/calculator.c tests/main.c -o calculator.exe
```
