//! What the engines for compiled code share: the debug information, the operators of the source and the mutants made of
//! both. mutate-wasm-core and mutate-native-core use it.

pub mod debug;
pub mod files;
pub mod mutants;
pub mod source;
