A small C program compiled to WebAssembly, for `tests/Mutate.Wasm.Tests`. The compiled module is in the repository, so the tests need no
C compiler. `main` returns 0 when the calculator is right. After a change, build it again with [Emscripten](https://emscripten.org):

```sh
emcc -g -O0 -sSTANDALONE_WASM -ffile-prefix-map=$PWD=. src/calculator.c tests/main.c -o calculator.wasm
```
