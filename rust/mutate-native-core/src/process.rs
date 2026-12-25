//! Runs a program with some of its instructions changed: how, depends on the system.

use std::collections::HashSet;
use std::path::Path;
use std::process::ExitStatus;
use std::time::Duration;

use crate::insn::Patch;
#[cfg(all(target_os = "macos", any(target_arch = "x86_64", target_arch = "aarch64")))]
pub use crate::process_copy::{check, finish, run};
#[cfg(all(target_os = "linux", any(target_arch = "x86_64", target_arch = "aarch64")))]
pub use crate::process_linux::{check, run};
#[cfg(not(any(
    all(any(target_os = "linux", target_os = "macos"), any(target_arch = "x86_64", target_arch = "aarch64")),
    all(windows, target_arch = "x86_64")
)))]
pub use crate::process_unsupported::{check, run};
#[cfg(all(windows, target_arch = "x86_64"))]
pub use crate::process_windows::{check, run};

#[cfg_attr(
    not(any(all(target_os = "linux", any(target_arch = "x86_64", target_arch = "aarch64")), all(windows, target_arch = "x86_64"))),
    allow(dead_code)
)]
pub struct Launch<'a> {
    pub program: &'a Path,
    pub directory: &'a Path,
    pub arguments: &'a [String],
    pub patches: &'a [Patch],
    /// Addresses to report when they are reached.
    pub watch: &'a [u64],
    /// Where the functions around the addresses to report start, and those after them, in order.
    #[cfg_attr(not(target_os = "macos"), allow(dead_code))]
    pub functions: &'a [u64],
    /// The address of the first instruction, as the file has it.
    pub entry: u64,
    pub limit_memory: bool,
    pub timeout: Duration,
}

/// The most of a program's output that is kept.
pub const OUTPUT_LIMIT: usize = 1 << 20;
/// Some mutants allocate without end.
pub const MEMORY_LIMIT: u64 = 4 << 30;

pub struct Ended {
    /// None when it was stopped at the time limit.
    pub status: Option<ExitStatus>,
    pub output: String,
    pub reached: HashSet<u64>,
    pub elapsed: Duration,
}

/// Cleans up after the last run: only on macOS something is kept from one run to the next.
#[cfg(not(target_os = "macos"))]
pub fn finish() {}

#[cfg(all(test, target_os = "linux"))]
pub mod tests {
    use super::*;

    /// A killed process takes a moment to go.
    pub fn is_gone(process: &str) -> bool {
        let folder = format!("/proc/{process}/cwd/.");
        (0..500).any(|_| {
            let gone = !Path::new(&folder).exists();
            if !gone {
                std::thread::sleep(Duration::from_millis(10));
            }

            gone
        })
    }
}
