//! Debug information for macOS: linkers leave it in the object files. `dsymutil` collects it in a folder beside the
//! program, `<program>.dSYM`. It comes with the compiler, so it is run here when there is no such folder.

use std::path::{Path, PathBuf};
use std::process::Command;

use anyhow::{Context, Result, bail};
use object::Object;

/// The file with the debug information of a program: its contents.
pub fn read(program: &Path, id: Option<[u8; 16]>) -> Result<Vec<u8>> {
    let mut folder = program.as_os_str().to_owned();
    folder.push(".dSYM");
    if let Some(found) = matching(Path::new(&folder), id) {
        return Ok(found);
    }

    let made = std::env::temp_dir().join(format!(
        "mutate-{}-{}.dSYM",
        std::process::id(),
        program.file_name().unwrap_or_default().to_string_lossy()
    ));
    let output = Command::new("dsymutil").arg(program).arg("-o").arg(&made).output();
    let found = matching(&made, id);
    let _ = std::fs::remove_dir_all(&made);
    match output {
        _ if let Some(found) = found => Ok(found),
        Ok(output) => bail!("dsymutil finds no debug information: {}", String::from_utf8_lossy(&output.stderr).trim()),
        Err(error) => Err(error).context("its debug information is in object files, and dsymutil, which collects it, does not start"),
    }
}

/// The file in the folder that is of the same build as the program.
fn matching(folder: &Path, id: Option<[u8; 16]>) -> Option<Vec<u8>> {
    let files: Vec<PathBuf> = std::fs::read_dir(folder.join("Contents/Resources/DWARF")).ok()?.flatten().map(|e| e.path()).collect();
    files
        .iter()
        .filter_map(|f| std::fs::read(f).ok())
        .find(|bytes| object::File::parse(&**bytes).is_ok_and(|file| id.is_some() && file.mach_uuid().ok().flatten() == id))
}
