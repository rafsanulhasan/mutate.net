//! What the compilers leave behind for the run: a record for every compiled file with its mutants, and one for every
//! linked program. They stay between runs, as a build compiles again only what changed.

use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};

use anyhow::Result;
use serde::de::DeserializeOwned;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};

use crate::place::{Placed, Site};

#[derive(Serialize, Deserialize)]
pub struct Unit {
    /// The sources of the mutants, with a hash of their text.
    pub files: BTreeMap<String, String>,
    pub sites: Vec<Site>,
    pub functions: BTreeSet<String>,
}

#[derive(Serialize, Deserialize, Clone)]
pub struct Program {
    pub path: PathBuf,
    /// Where its tests expect to run; the project's folder when empty.
    pub directory: Option<PathBuf>,
    /// Whether the build made it to run tests.
    pub is_test: bool,
}

pub fn hash(text: &str) -> String {
    Sha256::digest(text)[..16].iter().map(|b| format!("{b:02x}")).collect()
}

/// The folder with the records.
#[derive(Clone)]
pub struct Records(pub PathBuf);

impl Records {
    pub fn unit(&self, key: &str, placed: &Placed) -> Result<()> {
        let unit = Unit { files: placed.files.clone(), sites: placed.sites.clone(), functions: placed.functions.clone() };
        self.write("units", key, &unit)
    }

    pub fn program(&self, key: &str, program: &Program) -> Result<()> {
        self.write("programs", key, program)
    }

    pub fn units(&self) -> Result<Vec<Unit>> {
        self.read("units")
    }

    pub fn programs(&self) -> Result<Vec<Program>> {
        Ok(self.read::<Program>("programs")?.into_iter().filter(|p| p.path.is_file()).collect())
    }

    /// Where a compiler keeps its intermediate files for a record.
    pub fn scratch(&self, key: &str, extension: &str) -> Result<PathBuf> {
        let folder = self.0.join("scratch");
        std::fs::create_dir_all(&folder)?;
        Ok(folder.join(format!("{}.{extension}", hash(key))))
    }

    fn write(&self, kind: &str, key: &str, record: &impl Serialize) -> Result<()> {
        let folder = self.0.join(kind);
        std::fs::create_dir_all(&folder)?;
        // Compilers run side by side, and one that is stopped must not leave half a record.
        let temporary = folder.join(format!("{}.{}", hash(key), std::process::id()));
        std::fs::write(&temporary, serde_json::to_vec(record)?)?;
        Ok(std::fs::rename(temporary, folder.join(hash(key)).with_extension("json"))?)
    }

    fn read<T: DeserializeOwned>(&self, kind: &str) -> Result<Vec<T>> {
        let folder = self.0.join(kind);
        if !folder.is_dir() {
            return Ok(Vec::new());
        }

        let mut paths: Vec<PathBuf> = std::fs::read_dir(folder)?.map(|e| Ok(e?.path())).collect::<Result<_>>()?;
        paths.retain(|p| p.extension().is_some_and(|e| e == "json"));
        paths.sort();
        paths.iter().map(|p: &PathBuf| Ok(serde_json::from_slice(&std::fs::read(p)?)?)).collect()
    }
}

/// Whether the sources are still those the unit was compiled from.
pub fn is_current(unit: &Unit, root: &Path) -> bool {
    unit.files.iter().all(|(path, old)| std::fs::read_to_string(root.join(path)).is_ok_and(|text| hash(&text) == *old))
}
