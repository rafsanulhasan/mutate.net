//! Runs a program with some of its instructions changed. The program is not copied: it starts stopped, its code is
//! changed in memory, and it goes on. So it finds the files next to it as always, and nothing is left behind.
//!
//! To find out which places a test reaches, every place gets a breakpoint, which is taken out when it is hit.

use std::collections::hash_map::Entry;
use std::collections::{HashMap, HashSet};
use std::fs::File;
use std::io::{ErrorKind, Read};
use std::os::fd::{AsRawFd, FromRawFd, OwnedFd};
use std::os::unix::fs::FileExt;
use std::os::unix::process::{CommandExt, ExitStatusExt};
use std::process::{Command, ExitStatus, Stdio};
use std::sync::mpsc;
use std::time::Instant;

use anyhow::{Context, Result, bail};

use crate::process::{Ended, Launch};

const OUTPUT_LIMIT: usize = 1 << 20;
/// Some mutants allocate without end.
const MEMORY_LIMIT: u64 = 4 << 30;
#[cfg(target_arch = "x86_64")]
const BREAKPOINT: [u8; 1] = [0xCC]; // int3
#[cfg(target_arch = "aarch64")]
const BREAKPOINT: [u8; 4] = 0xD420_0000u32.to_le_bytes(); // brk #0

fn done(result: libc::c_long, what: &str) -> Result<libc::c_long> {
    if result == -1 { Err(std::io::Error::last_os_error()).context(what.to_string()) } else { Ok(result) }
}

/// A stopped program, killed with everything it started when this goes out of scope.
struct Group(i32);

impl Drop for Group {
    fn drop(&mut self) {
        unsafe {
            libc::kill(-self.0, libc::SIGKILL);
            // Whatever is still to be waited for, so that no dead process stays.
            while libc::waitpid(-1, std::ptr::null_mut(), libc::__WALL | libc::__WNOTHREAD) > 0 {}
        }
    }
}

/// Whether programs can be run with changes here.
pub fn check() -> Result<()> {
    Ok(())
}

pub fn run(launch: &Launch) -> Result<Ended> {
    let (reader, writer) = std::io::pipe()?;
    let mut command = Command::new(launch.program);
    command
        .args(launch.arguments)
        .current_dir(launch.directory)
        .stdin(Stdio::null())
        .stdout(writer.try_clone()?)
        .stderr(writer)
        .process_group(0);
    let limit_memory = launch.limit_memory;
    unsafe {
        command.pre_exec(move || {
            // A crash is an answer here, not something to keep a dump of.
            libc::setrlimit(libc::RLIMIT_CORE, &libc::rlimit { rlim_cur: 0, rlim_max: 0 });
            // The same addresses in every run: a mutant that reads what it should not reads the same each time. Where this
            // is not allowed, it runs without.
            libc::personality(libc::ADDR_NO_RANDOMIZE as libc::c_ulong);
            if limit_memory {
                libc::setrlimit(libc::RLIMIT_DATA, &libc::rlimit { rlim_cur: MEMORY_LIMIT, rlim_max: MEMORY_LIMIT });
            }

            match libc::ptrace(libc::PTRACE_TRACEME, 0, 0, 0) {
                -1 => Err(std::io::Error::last_os_error()),
                _ => Ok(()),
            }
        });
    }

    let start = Instant::now();
    let child = command.spawn().with_context(|| format!("{} does not start", launch.program.display()))?;
    drop(command); // it holds the pipe's other end
    let pid = child.id() as i32;
    let _group = Group(pid);
    let mut status = 0;
    done(unsafe { libc::waitpid(pid, &mut status, 0) } as i64, "waiting for the program")?;
    if !libc::WIFSTOPPED(status) {
        bail!("{} ended before it started", launch.program.display());
    }

    let memory = File::options().read(true).write(true).open(format!("/proc/{pid}/mem"))?;
    let offset = entry(pid)?.wrapping_sub(launch.entry);
    for patch in launch.patches {
        memory.write_all_at(&patch.bytes, patch.address.wrapping_add(offset)).context("changing the program's code")?;
    }

    let deadline = start + launch.timeout;
    if launch.watch.is_empty() {
        done(unsafe { libc::ptrace(libc::PTRACE_DETACH, pid, 0, 0) }, "starting the program")?;
        let (status, output) = wait(pid, reader, deadline)?;
        return Ok(Ended { status, output, reached: HashSet::new(), elapsed: start.elapsed() });
    }

    // The output is read beside: a program that fills the pipe waits for it.
    let reading = std::thread::spawn(move || {
        let mut output = Vec::new();
        let _ = read_some(&reader, &mut output);
        output
    });
    let (status, reached) = watch(pid, &memory, offset, launch, deadline)?;
    let elapsed = start.elapsed();
    drop(_group);
    let output = reading.join().unwrap_or_default();
    Ok(Ended { status, output: String::from_utf8_lossy(&output).into_owned(), reached, elapsed })
}

/// Where the program's first instruction is in memory.
fn entry(pid: i32) -> Result<u64> {
    let values = std::fs::read(format!("/proc/{pid}/auxv"))?;
    let word = |bytes: &[u8]| u64::from_ne_bytes(bytes.try_into().unwrap());
    values
        .as_chunks::<16>()
        .0
        .iter()
        .find(|pair| word(&pair[..8]) == libc::AT_ENTRY)
        .map(|pair| word(&pair[8..]))
        .context("the program's entry is not known")
}

/// Reads until the end, or for now when the pipe does not wait, and keeps the first part.
fn read_some(mut reader: impl Read, output: &mut Vec<u8>) -> bool {
    let mut buffer = [0; 1 << 16];
    loop {
        match reader.read(&mut buffer) {
            Ok(0) => return true,
            Ok(n) => output.extend(&buffer[..n.min(OUTPUT_LIMIT - output.len().min(OUTPUT_LIMIT))]),
            Err(e) if e.kind() == ErrorKind::Interrupted => {}
            Err(_) => return false,
        }
    }
}

/// Waits for the program without polling: for its end, its output or the time limit, whichever comes first.
fn wait(pid: i32, reader: std::io::PipeReader, deadline: Instant) -> Result<(Option<ExitStatus>, String)> {
    let ends = done(unsafe { libc::syscall(libc::SYS_pidfd_open, pid, 0) }, "watching the program")?;
    let ends = unsafe { OwnedFd::from_raw_fd(ends as i32) };
    unsafe { libc::fcntl(reader.as_raw_fd(), libc::F_SETFL, libc::O_NONBLOCK) };
    let mut output = Vec::new();
    let mut open = true;
    let status = loop {
        let left = deadline.saturating_duration_since(Instant::now());
        if left.is_zero() {
            break None;
        }

        let mut waits = [
            libc::pollfd { fd: ends.as_raw_fd(), events: libc::POLLIN, revents: 0 },
            libc::pollfd { fd: if open { reader.as_raw_fd() } else { -1 }, events: libc::POLLIN, revents: 0 },
        ];
        unsafe { libc::poll(waits.as_mut_ptr(), 2, (left.as_millis() + 1).min(i32::MAX as u128) as i32) };
        if waits[1].revents != 0 && read_some(&reader, &mut output) {
            open = false;
        }

        if waits[0].revents != 0 {
            let mut status = 0;
            done(unsafe { libc::waitpid(pid, &mut status, 0) } as i64, "waiting for the program")?;
            read_some(&reader, &mut output);
            break Some(ExitStatus::from_raw(status));
        }
    };
    Ok((status, String::from_utf8_lossy(&output).into_owned()))
}

/// Where the breakpoint is that stopped a thread. x64 stops after it, Arm64 at it.
fn breakpoint(thread: i32) -> u64 {
    #[cfg(target_arch = "x86_64")]
    return registers(thread).rip.wrapping_sub(1);
    #[cfg(target_arch = "aarch64")]
    return registers(thread).pc;
}

/// Lets a thread run the instruction that a breakpoint stood for.
fn step_back(_thread: i32) {
    #[cfg(target_arch = "x86_64")]
    {
        let mut registers = registers(_thread);
        registers.rip = registers.rip.wrapping_sub(1);
        unsafe { libc::ptrace(libc::PTRACE_SETREGS, _thread, 0, &registers) };
    }
}

fn registers(thread: i32) -> libc::user_regs_struct {
    let mut registers: libc::user_regs_struct = unsafe { std::mem::zeroed() };
    let mut all = libc::iovec { iov_base: (&raw mut registers).cast(), iov_len: size_of_val(&registers) };
    unsafe { libc::ptrace(libc::PTRACE_GETREGSET, thread, libc::NT_PRSTATUS, &mut all) };
    registers
}

/// Runs the stopped program with a breakpoint at every place to watch.
fn watch(pid: i32, memory: &File, offset: u64, launch: &Launch, deadline: Instant) -> Result<(Option<ExitStatus>, HashSet<u64>)> {
    let mut originals: HashMap<u64, [u8; BREAKPOINT.len()]> = HashMap::new();
    for address in launch.watch {
        let at = address.wrapping_add(offset);
        let mut original = BREAKPOINT;
        memory.read_exact_at(&mut original, at)?;
        memory.write_all_at(&BREAKPOINT, at)?;
        originals.insert(at, original);
    }

    let options = libc::PTRACE_O_TRACECLONE
        | libc::PTRACE_O_TRACEFORK
        | libc::PTRACE_O_TRACEVFORK
        | libc::PTRACE_O_TRACEEXEC
        | libc::PTRACE_O_EXITKILL;
    done(unsafe { libc::ptrace(libc::PTRACE_SETOPTIONS, pid, 0, options) }, "watching the program")?;
    // waitpid has no time limit, so another thread ends a program that takes too long.
    let (finished, waiting) = mpsc::channel::<()>();
    let guard = std::thread::spawn(move || {
        let late = waiting.recv_timeout(deadline.saturating_duration_since(Instant::now())) == Err(mpsc::RecvTimeoutError::Timeout);
        if late {
            unsafe { libc::kill(-pid, libc::SIGKILL) };
        }

        late
    });
    let mut reached = HashSet::new();
    // A forked process has its own copy of the breakpoints, until it runs another program.
    let mut memories: HashMap<i32, File> = HashMap::new();
    let mut elsewhere: HashSet<i32> = HashSet::new();
    let mut started: HashSet<i32> = HashSet::from([pid]);
    let resume = |thread: i32, signal: i32| unsafe { libc::ptrace(libc::PTRACE_CONT, thread, 0, signal) };
    resume(pid, 0);
    let status = loop {
        let mut status = 0;
        let thread = unsafe { libc::waitpid(-1, &mut status, libc::__WALL | libc::__WNOTHREAD) };
        if thread == -1 {
            break None;
        }

        if !libc::WIFSTOPPED(status) {
            if thread == pid {
                break Some(ExitStatus::from_raw(status));
            }

            continue;
        }

        let signal = libc::WSTOPSIG(status);
        let event = status >> 16;
        if started.insert(thread) && signal == libc::SIGSTOP {
            resume(thread, 0); // how a new thread or process first shows up
            continue;
        }

        if event == libc::PTRACE_EVENT_EXEC {
            elsewhere.insert(thread);
        }

        if event != 0 {
            resume(thread, 0);
            continue;
        }

        if signal == libc::SIGTRAP && !elsewhere.contains(&thread) {
            let at = breakpoint(thread);
            if let Some(original) = originals.get(&at) {
                // Threads that hit it at the same time come here too, after it is gone: they only step back.
                reached.insert(at.wrapping_sub(offset));
                if let Entry::Vacant(entry) = memories.entry(thread)
                    && let Ok(memory) = File::options().read(true).write(true).open(format!("/proc/{thread}/mem"))
                {
                    entry.insert(memory);
                }

                // At the time limit the program can be gone by now, which the next wait tells.
                if !memories.get(&thread).is_some_and(|m| m.write_all_at(original, at).is_ok()) {
                    continue;
                }

                step_back(thread);
                resume(thread, 0);
                continue;
            }
        }

        // A signal that stops a process must not be passed on while it is watched; all others are the program's own.
        resume(thread, if signal == libc::SIGSTOP { 0 } else { signal });
    };
    drop(finished);
    let late = guard.join().unwrap_or(false);
    Ok((status.filter(|_| !late), reached))
}

#[cfg(test)]
mod tests {
    use std::path::Path;
    use std::time::Duration;

    use super::*;
    use crate::image::Image;

    fn shell(script: &str, watch: bool, timeout: Duration) -> Ended {
        let program = Path::new("/bin/sh").canonicalize().unwrap();
        let entry = Image::read(&program).unwrap().entry;
        run(&Launch {
            program: &program,
            directory: Path::new("/"),
            arguments: &["-c".to_string(), script.to_string()],
            patches: &[],
            watch: if watch { std::slice::from_ref(&entry) } else { &[] },
            entry,
            limit_memory: true,
            timeout,
        })
        .unwrap()
    }

    const LONG: Duration = Duration::from_secs(30);

    #[test]
    fn a_program_runs_the_same_with_and_without_breakpoints() {
        for watch in [false, true] {
            // Other processes, a pipe, a signal of its own and an exit code.
            let ended = shell("pwd; echo one two | tr o 0; trap 'echo caught' USR1; kill -USR1 $$; echo error >&2; exit 3", watch, LONG);
            assert_eq!(ended.output, "/\n0ne tw0\ncaught\nerror\n");
            assert_eq!(ended.status.unwrap().code(), Some(3));
            assert_eq!(ended.reached.len(), watch as usize);
        }
    }

    #[test]
    fn a_program_that_does_not_end_is_stopped_with_all_it_started() {
        for watch in [false, true] {
            let ended = shell("sleep 60 & echo $!; sleep 60", watch, Duration::from_millis(300));
            assert!(ended.status.is_none());
            assert!(ended.elapsed < Duration::from_secs(5), "{:?}", ended.elapsed);
            let started = ended.output.trim();
            assert!(!Path::new(&format!("/proc/{started}/cwd")).join(".").exists(), "{started} still runs");
        }
    }

    #[test]
    fn what_a_program_leaves_running_does_not_hold_the_run() {
        for watch in [false, true] {
            let ended = shell("sleep 60 & exit 0", watch, LONG);
            assert!(ended.status.unwrap().success());
            assert!(ended.elapsed < Duration::from_secs(5), "{:?}", ended.elapsed);
        }
    }

    #[test]
    fn output_without_end_is_read_and_cut() {
        let ended = shell("head -c 5000000 /dev/zero | tr '\\0' x", false, LONG);
        assert_eq!(ended.output.len(), OUTPUT_LIMIT);
        assert!(ended.status.unwrap().success());
    }

    #[test]
    fn a_crash_is_a_failure() {
        assert!(!shell("kill -SEGV $$", false, LONG).status.unwrap().success());
        assert!(!shell("kill -SEGV $$", true, LONG).status.unwrap().success());
    }
}
