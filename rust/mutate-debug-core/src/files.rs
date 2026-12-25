//! Which files of the project can be mutated, and their text.

use std::collections::{BTreeMap, HashSet};
use std::path::{Path, PathBuf};

use anyhow::{Context, Result};
use globset::{GlobSet, GlobSetBuilder};

use crate::source::Source;

const DEFAULT_EXCLUDE: &[&str] = &[
    "**/target/**",
    "**/.git/**",
    "**/.mutate/**",
    "**/node_modules/**",
    "**/.cargo/**",
    "**/vendor/**",
    // What CMake downloads, and the programs it tries the compiler with.
    "**/_deps/**",
    "**/CMakeFiles/**",
    // Assembly has no operators to find: its instructions are the source.
    "**/*.{s,S,asm}",
    "**/tests/**",
    "**/test/**",
    "**/*_test.*",
    "**/*.test.*",
    "**/test_*",
    "**/benches/**",
];

pub struct Files {
    pub root: PathBuf,
    canonical: PathBuf,
    include: GlobSet,
    exclude: GlobSet,
}

impl Files {
    pub fn new(root: &Path, patterns: &[String]) -> Result<Self> {
        let mut include: Vec<&str> = patterns.iter().filter(|p| !p.starts_with('!')).map(String::as_str).collect();
        if include.is_empty() {
            include.push("**/*");
        }

        let exclude: Vec<&str> = DEFAULT_EXCLUDE.iter().copied().chain(patterns.iter().filter_map(|p| p.strip_prefix('!'))).collect();
        let set = |globs: &[&str]| -> Result<GlobSet> {
            let mut builder = GlobSetBuilder::new();
            for glob in globs {
                builder.add(globset::GlobBuilder::new(glob).literal_separator(true).build().with_context(|| glob.to_string())?);
            }

            Ok(builder.build()?)
        };
        Ok(Self {
            root: root.to_path_buf(),
            canonical: canonical(root).unwrap_or_else(|| root.to_path_buf()),
            include: set(&include)?,
            exclude: set(&exclude)?,
        })
    }

    /// The path of a file in the project, relative to its root, with forward slashes; None for one outside it or left out.
    /// A relative path (a build with -ffile-prefix-map) starts from the root.
    pub fn relative(&self, path: &Path) -> Option<String> {
        let relative = strip(path, &self.root)
            .or_else(|| strip(path, &self.canonical))
            .or_else(|| (!path.has_root() && !path.starts_with("..")).then(|| path.to_path_buf()))?;
        // Compilers for Windows write names in small letters, or as they were typed in a command.
        let relative = if cfg!(windows) {
            canonical(&self.root.join(&relative)).and_then(|p| strip(&p, &self.canonical)).unwrap_or(relative)
        } else {
            relative
        };
        let relative = relative.components().map(|c| c.as_os_str().to_string_lossy()).collect::<Vec<_>>().join("/");
        (self.include.is_match(&relative) && !self.exclude.is_match(&relative)).then_some(relative)
    }
}

/// The full path of a file as the file system has it, without the `\\\\?\\` that Windows puts in front.
fn canonical(path: &Path) -> Option<PathBuf> {
    let path = path.canonicalize().ok()?;
    Some(path.to_str().and_then(|p| p.strip_prefix(r"\\?\")).filter(|p| !p.starts_with("UNC")).map_or(path.clone(), PathBuf::from))
}

/// What follows `root` in a path. Windows does not tell capital letters from small ones.
fn strip(path: &Path, root: &Path) -> Option<PathBuf> {
    let mut rest = path.components();
    root.components()
        .all(|r| rest.next().is_some_and(|c| c == r || (cfg!(windows) && c.as_os_str().eq_ignore_ascii_case(r.as_os_str()))))
        .then(|| rest.as_path().to_path_buf())
}

/// The files read so far, by their path in the project.
#[derive(Default)]
pub struct Sources {
    read: BTreeMap<String, Source>,
    unreadable: HashSet<String>,
}

impl Sources {
    pub fn load(&mut self, files: &Files, paths: &[Option<String>]) {
        for path in paths.iter().flatten() {
            if self.read.contains_key(path) || self.unreadable.contains(path) {
                continue;
            }

            match std::fs::read_to_string(files.root.join(path)) {
                Ok(text) => {
                    self.read.insert(path.clone(), Source::new(text));
                }
                Err(_) => {
                    self.unreadable.insert(path.clone());
                }
            }
        }
    }

    pub fn get(&self, path: &str) -> Option<&Source> {
        self.read.get(path)
    }

    pub fn is_empty(&self) -> bool {
        self.read.is_empty()
    }

    pub fn names(self) -> Vec<String> {
        self.read.into_keys().collect()
    }
}

impl std::ops::Index<&String> for Sources {
    type Output = Source;

    fn index(&self, path: &String) -> &Source {
        &self.read[path]
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn files_outside_the_project_and_its_tests_are_left_out() {
        let files = Files::new(Path::new("/p"), &["!src/gen/**".to_string()]).unwrap();
        assert_eq!(files.relative(Path::new("/p/src/a.rs")).as_deref(), Some("src/a.rs"));
        assert_eq!(files.relative(Path::new("src/a.rs")).as_deref(), Some("src/a.rs"));
        for other in ["/q/src/a.rs", "../src/a.rs", "/p/tests/a.rs", "/p/a_test.go", "/p/src/gen/a.rs", "/p/target/a.rs", "/p/src/a.S"] {
            assert_eq!(files.relative(Path::new(other)), None, "{other}");
        }
    }
    #[cfg(windows)]
    #[test]
    fn a_path_in_other_letters_is_the_same_file() {
        let files = Files::new(Path::new(env!("CARGO_MANIFEST_DIR")), &[]).unwrap();
        let root = files.root.to_string_lossy().to_lowercase();
        for path in [format!(r"{root}\SRC\files.rs"), format!("{root}/src/FILES.rs").replace('\\', "/")] {
            assert_eq!(files.relative(Path::new(&path)).as_deref(), Some("src/files.rs"), "{path}");
        }
    }
}
