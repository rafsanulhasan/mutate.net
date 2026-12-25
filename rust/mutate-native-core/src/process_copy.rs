//! Runs a program with some of its instructions changed where its memory cannot be: macOS lets only signed debuggers
//! into it. So a changed copy runs, from the folder of the program, where it finds the same files. A mutant's copy
//! serves all of its tests.
//!
//! To find out which places a test reaches, the functions that hold them are put into groups, and a copy for each group
//! ends when it comes to one of its functions. A test that then passes reaches none of the group's places. One that does
//! not is taken to reach all of them, so this says too much, never too little.

use std::collections::HashSet;
use std::io::{ErrorKind, Read};
use std::os::unix::process::{CommandExt, ExitStatusExt};
use std::path::{Path, PathBuf};
use std::process::{Command, ExitStatus, Stdio};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::mpsc::{RecvTimeoutError, channel};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use anyhow::{Context, Result};
use object::{Object, ObjectSegment};

use crate::insn::Patch;
use crate::process::{Ended, Launch, OUTPUT_LIMIT};

const GROUPS: usize = 16;
/// The copies that are kept for the next test. Those for the groups are among them.
const KEPT: usize = 48;

/// Whether programs can be run with changes here.
#[cfg(target_os = "macos")]
pub fn check() -> Result<()> {
    Ok(())
}

pub fn run(launch: &Launch) -> Result<Ended> {
    let changed = if launch.patches.is_empty() { None } else { Some(copy(launch.program, launch.patches)?) };
    let mut ended = start(launch, changed.as_ref().map_or(launch.program, |c| &c.path))?;
    if launch.watch.is_empty() || !ended.status.is_some_and(|s| s.success()) {
        return Ok(ended);
    }

    let functions = places_by_function(launch);
    for group in functions.chunks(functions.len().div_ceil(GROUPS)) {
        let ends: Vec<Patch> = group.iter().map(|(start, size, _)| Patch { address: *start, bytes: end(*size) }).collect();
        let copy = copy(launch.program, &ends)?;
        if !start(launch, &copy.path)?.status.is_some_and(|s| s.success()) {
            ended.reached.extend(group.iter().flat_map(|(_, _, places)| places));
        }
    }

    Ok(ended)
}

/// Deletes the copies.
#[cfg(target_os = "macos")]
pub fn finish() {
    COPIES.lock().unwrap().clear();
}

/// The functions that hold places to watch: where each starts, how much room it has, and its places.
fn places_by_function(launch: &Launch) -> Vec<(u64, u64, Vec<u64>)> {
    let mut found: Vec<(u64, u64, Vec<u64>)> = Vec::new();
    for place in launch.watch {
        let next = launch.functions.partition_point(|f| f <= place);
        // Code of no known function is watched where it is.
        let start = next.checked_sub(1).map_or(*place, |i| launch.functions[i]);
        let size = launch.functions.get(next).map_or(u64::MAX, |n| n - start);
        match found.last_mut() {
            Some((last, _, places)) if *last == start => places.push(*place),
            _ => found.push((start, if start == *place { 0 } else { size }, vec![*place])),
        }
    }

    found
}

/// Code that ends the program without a crash, which macOS would write a report of; a breakpoint where there is no room.
fn end(room: u64) -> Vec<u8> {
    #[cfg(all(target_os = "macos", target_arch = "aarch64"))]
    let (exit, breakpoint): (&[u32], u32) = (&[0xD280_0C60, 0xD280_0030, 0xD400_1001], 0xD420_0000); // mov x0, #99; mov x16, #1; svc #0x80
    #[cfg(all(target_os = "linux", target_arch = "aarch64"))]
    let (exit, breakpoint): (&[u32], u32) = (&[0xD280_0C60, 0xD280_0BC8, 0xD400_0001], 0xD420_0000); // mov x0, #99; mov x8, #94; svc #0
    #[cfg(target_arch = "aarch64")]
    let (exit, breakpoint) = (exit.iter().flat_map(|i| i.to_le_bytes()).collect::<Vec<u8>>(), breakpoint.to_le_bytes().to_vec());
    #[cfg(target_arch = "x86_64")]
    let (exit, breakpoint) = {
        let number: u32 = if cfg!(target_os = "macos") { 0x200_0001 } else { 231 };
        // mov edi, 99; mov eax, number; syscall
        ([&[0xBF, 99, 0, 0, 0, 0xB8][..], &number.to_le_bytes(), &[0x0F, 0x05]].concat(), vec![0xCC])
    };
    if room < exit.len() as u64 { breakpoint } else { exit }
}

/// A changed copy of a program, deleted when no run needs it any more.
struct Copy {
    path: PathBuf,
}

impl Drop for Copy {
    fn drop(&mut self) {
        let _ = std::fs::remove_file(&self.path);
    }
}

type Kept = Vec<((PathBuf, Vec<Patch>), Arc<Copy>)>;
static COPIES: Mutex<Kept> = Mutex::new(Vec::new());

/// The copy of a program with these changes: a new one, or the one of an earlier run.
fn copy(program: &Path, patches: &[Patch]) -> Result<Arc<Copy>> {
    let same = |((p, c), _): &((PathBuf, Vec<Patch>), Arc<Copy>)| p == program && c == patches;
    {
        let mut kept = COPIES.lock().unwrap();
        if let Some(at) = kept.iter().position(same) {
            // The one that was used last goes last.
            let found = kept.remove(at);
            let copy = found.1.clone();
            kept.push(found);
            return Ok(copy);
        }
    }

    let copy = Arc::new(write(program, patches).with_context(|| format!("copying {}", program.display()))?);
    let mut kept = COPIES.lock().unwrap();
    if kept.len() >= KEPT {
        kept.remove(0);
    }

    kept.push(((program.to_path_buf(), patches.to_vec()), copy.clone()));
    Ok(copy)
}

fn write(program: &Path, patches: &[Patch]) -> Result<Copy> {
    static NUMBER: AtomicUsize = AtomicUsize::new(0);
    let prefix = format!(".{}.mutate-", program.file_name().unwrap_or_default().to_string_lossy());
    let number = NUMBER.fetch_add(1, Ordering::Relaxed);
    if number == 0 {
        remove_left(program, &prefix);
    }

    let mut bytes = std::fs::read(program)?;
    let places = {
        let file = object::File::parse(&*bytes)?;
        let place = |address: u64| {
            file.segments().find(|s| s.address() <= address && address < s.address() + s.file_range().1).map(|s| {
                let (start, _) = s.file_range();
                (start + address - s.address()) as usize
            })
        };
        patches.iter().map(|p| place(p.address).context("an instruction is not in the file")).collect::<Result<Vec<usize>>>()?
    };
    for (patch, at) in patches.iter().zip(&places) {
        bytes.get_mut(*at..at + patch.bytes.len()).context("an instruction is cut off")?.copy_from_slice(&patch.bytes);
    }

    if cfg!(target_os = "macos") {
        crate::sign::correct(&mut bytes, patches.iter().zip(&places).flat_map(|(p, at)| [*at, at + p.bytes.len() - 1]))?;
    }

    // macOS remembers the signature of a file, so every copy is a new one.
    let copy = Copy { path: program.with_file_name(format!("{prefix}{}-{number}", std::process::id())) };
    std::fs::write(&copy.path, bytes)?;
    std::fs::set_permissions(&copy.path, std::fs::metadata(program)?.permissions())?;
    Ok(copy)
}

/// Deletes the copies of runs that were killed.
fn remove_left(program: &Path, prefix: &str) {
    let Some(entries) = program.parent().and_then(|p| std::fs::read_dir(p).ok()) else { return };
    for entry in entries.flatten() {
        let name = entry.file_name();
        let owner = name.to_str().and_then(|n| n.strip_prefix(prefix)?.split_once('-')?.0.parse::<i32>().ok());
        let is_gone =
            |pid| pid > 0 && unsafe { libc::kill(pid, 0) } == -1 && std::io::Error::last_os_error().raw_os_error() == Some(libc::ESRCH);
        if owner.is_some_and(is_gone) {
            let _ = std::fs::remove_file(entry.path());
        }
    }
}

/// Runs a program until its end or the time limit, and ends everything it started.
fn start(launch: &Launch, program: &Path) -> Result<Ended> {
    let (mut reader, writer) = std::io::pipe()?;
    let mut command = Command::new(program);
    command
        .arg0(launch.program)
        .args(launch.arguments)
        .current_dir(launch.directory)
        .stdin(Stdio::null())
        .stdout(writer.try_clone()?)
        .stderr(writer)
        .process_group(0);
    let start = Instant::now();
    let mut tries = 0;
    let mut child = loop {
        match command.spawn() {
            // A program that another thread started a moment ago can still hold the copy open for writing.
            Err(error) if error.kind() == ErrorKind::ExecutableFileBusy && tries < 200 => {
                tries += 1;
                std::thread::sleep(Duration::from_millis(5));
            }
            other => break other.with_context(|| format!("{} does not start", program.display()))?,
        }
    };
    drop(command); // it holds the pipe's other end
    let pid = child.id() as i32;
    let end = move || unsafe { libc::kill(-pid, libc::SIGKILL) };
    let reading = std::thread::spawn(move || {
        let (mut output, mut buffer) = (Vec::new(), [0; 1 << 16]);
        while let Ok(n @ 1..) = reader.read(&mut buffer) {
            output.extend(&buffer[..n.min(OUTPUT_LIMIT - output.len())]);
        }

        output
    });
    let (finished, waiting) = channel::<()>();
    let deadline = start + launch.timeout;
    let limit_memory = launch.limit_memory;
    let guard = std::thread::spawn(move || {
        loop {
            let left = deadline.saturating_duration_since(Instant::now());
            let step = if cfg!(target_os = "macos") && limit_memory { left.min(Duration::from_millis(50)) } else { left };
            if waiting.recv_timeout(step) != Err(RecvTimeoutError::Timeout) {
                return false;
            }

            let late = Instant::now() >= deadline;
            if late || (limit_memory && uses_too_much(pid)) {
                end();
                return late;
            }
        }
    });
    let status = child.wait().context("waiting for the program");
    let elapsed = start.elapsed();
    drop(finished);
    end();
    let late = guard.join().unwrap_or(false);
    let output = reading.join().unwrap_or_default();
    // It can end by itself just when the time is over.
    let status: Option<ExitStatus> = Some(status?).filter(|s| !late || s.signal() != Some(libc::SIGKILL));
    Ok(Ended { status, output: String::from_utf8_lossy(&output).into_owned(), reached: HashSet::new(), elapsed })
}

/// macOS keeps no limit on the memory of a program.
#[cfg(target_os = "macos")]
fn uses_too_much(pid: i32) -> bool {
    let mut usage: libc::rusage_info_v2 = unsafe { std::mem::zeroed() };
    let read = unsafe { libc::proc_pid_rusage(pid, libc::RUSAGE_INFO_V2, (&raw mut usage).cast()) };
    read == 0 && usage.ri_phys_footprint > crate::process::MEMORY_LIMIT
}

#[cfg(not(target_os = "macos"))]
fn uses_too_much(_: i32) -> bool {
    false
}

#[cfg(test)]
mod tests {
    use object::ObjectSection;

    use super::*;
    use crate::image::Image;

    /// A shell in a folder of its own, and the changes to make in it.
    struct Shell {
        folder: PathBuf,
        program: PathBuf,
        entry: u64,
        /// A note in the program, which is never run.
        note: u64,
    }

    impl Shell {
        fn new(name: &str) -> Self {
            let folder = std::env::temp_dir().join(format!("mutate-copy-{name}-{}", std::process::id()));
            std::fs::create_dir_all(&folder).unwrap();
            let program = folder.join("sh");
            std::fs::copy("/bin/sh", &program).unwrap();
            let image = Image::read(&program).unwrap();
            let bytes = std::fs::read(&program).unwrap();
            let note = object::File::parse(&*bytes).unwrap().section_by_name(".note.ABI-tag").unwrap().address();
            Self { folder, program, entry: image.entry, note }
        }

        fn run(&self, script: &str, patches: &[Patch], watch: &[u64], timeout: Duration) -> Ended {
            run(&Launch {
                program: &self.program,
                directory: Path::new("/"),
                arguments: &["-c".to_string(), script.to_string()],
                patches,
                watch,
                functions: &[self.note, self.entry, self.entry + 32],
                entry: self.entry,
                limit_memory: true,
                timeout,
            })
            .unwrap()
        }

        fn files(&self) -> usize {
            std::fs::read_dir(&self.folder).unwrap().count()
        }
    }

    impl Drop for Shell {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.folder);
        }
    }

    const LONG: Duration = Duration::from_secs(30);

    #[test]
    fn a_changed_copy_runs_in_place_of_the_program_and_is_used_again() {
        let shell = Shell::new("changed");
        let ends = [Patch { address: shell.entry, bytes: end(32) }];
        for _ in 0..2 {
            assert_eq!(
                shell.run("echo $0; echo error >&2; exit 3", &[], &[], LONG).output,
                format!("{}\nerror\n", shell.program.display())
            );
            let ended = shell.run("echo one", &ends, &[], LONG);
            assert_eq!((ended.status.unwrap().code(), ended.output.as_str()), (Some(99), ""));
            assert_eq!(shell.files(), 2);
        }

        COPIES.lock().unwrap().retain(|((program, _), _)| *program != shell.program);
        assert_eq!(shell.files(), 1);
    }

    #[test]
    fn a_test_reaches_the_places_of_the_functions_it_comes_to() {
        let shell = Shell::new("reached");
        for (watch, reached) in [(vec![shell.entry, shell.entry + 4], 2), (vec![shell.note + 4, shell.entry + 4], 1), (vec![shell.note], 0)]
        {
            let ended = shell.run("echo one", &[], &watch, LONG);
            assert_eq!((ended.output.as_str(), ended.reached.len()), ("one\n", reached), "{watch:?}");
            assert!(ended.reached.iter().all(|a| *a >= shell.entry));
        }
    }

    #[test]
    fn a_program_that_does_not_end_is_stopped_with_all_it_started() {
        let shell = Shell::new("endless");
        let ended = shell.run("sleep 60 & echo $!; sleep 60", &[], &[], Duration::from_millis(300));
        assert!(ended.status.is_none() && ended.elapsed < Duration::from_secs(5), "{:?}", ended.elapsed);
        assert!(crate::process::tests::is_gone(ended.output.trim()));

        let ended = shell.run("sleep 60 & exit 0", &[], &[], LONG);
        assert!(ended.status.unwrap().success() && ended.elapsed < Duration::from_secs(5), "{:?}", ended.elapsed);
        assert!(!shell.run("kill -SEGV $$", &[], &[], LONG).status.unwrap().success());
    }

    #[test]
    fn copies_of_a_killed_run_are_deleted() {
        let shell = Shell::new("left");
        let mut gone = Command::new("true").spawn().unwrap();
        gone.wait().unwrap();
        for name in [format!(".sh.mutate-{}-7", gone.id()), format!(".sh.mutate-{}-7", std::process::id()), ".sh.mutate-x".to_string()] {
            std::fs::write(shell.folder.join(name), "").unwrap();
        }

        remove_left(&shell.program, ".sh.mutate-");
        assert_eq!(shell.files(), 3);
    }
}
