//! Where programs cannot be run with changes yet.

use anyhow::{Result, bail};

use crate::process::{Ended, Launch};

pub fn check() -> Result<()> {
    bail!("machine code can only be mutated on Linux and macOS (x64 and Arm64) and Windows (x64) for now")
}

pub fn run(_: &Launch) -> Result<Ended> {
    check()?;
    unreachable!()
}
