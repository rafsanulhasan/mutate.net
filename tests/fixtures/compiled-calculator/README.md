A small C program, compiled, for `tests/Mutate.Compiled.Tests`: to WebAssembly (`calculator.wasm`) and to machine code (`calculator`, Linux x64).
Both are in the repository, so the tests need no C compiler. `main` returns 0 when the calculator is right. After a change, build them again, with
[Emscripten](https://emscripten.org) and with clang:

```sh
emcc -g -O0 -sSTANDALONE_WASM -ffile-prefix-map=$PWD=. src/calculator.c tests/main.c -o calculator.wasm
clang -g -O0 -ffile-prefix-map=$PWD=. src/calculator.c tests/main.c -o calculator
```
