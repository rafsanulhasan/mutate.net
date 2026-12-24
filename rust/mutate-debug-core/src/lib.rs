//! What the engines for compiled code share: the debug information, the operators of the source and the mutants made of
//! both, and the requests they answer. mutate-wasm-core, mutate-native-core and mutate-llvm-core use it.

pub mod debug;
pub mod files;
pub mod harness;
pub mod mutants;
pub mod serve;
pub mod source;
