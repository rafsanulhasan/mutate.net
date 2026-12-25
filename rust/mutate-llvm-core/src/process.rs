//! Runs a program within a time limit.

use std::io::Read;
use std::os::unix::process::CommandExt;
use std::path::Path;
use std::process::{Command, ExitStatus, Stdio};
use std::sync::mpsc;
use std::time::{Duration, Instant};

use anyhow::Result;

/// What a test may set aside. A mutant that asks for ever more ends there instead of taking the machine with it.
const MEMORY_LIMIT: libc::rlim_t = 4 << 30;

pub struct Launch<'a> {
    pub program: &'a Path,
    pub directory: &'a Path,
    pub arguments: &'a [String],
    pub variables: &'a [(&'static str, String)],
    pub limit_memory: bool,
    /// Whether to keep what it prints.
    pub output: bool,
    pub timeout: Duration,
}

pub struct Ended {
    /// None when it was stopped at the time limit.
    pub status: Option<ExitStatus>,
    pub output: String,
    pub elapsed: Duration,
}

pub fn run(launch: &Launch) -> Result<Ended> {
    let mut command = Command::new(launch.program);
    command
        .args(launch.arguments)
        .envs(launch.variables.iter().map(|(name, value)| (name, value)))
        .current_dir(launch.directory)
        .stdin(Stdio::null())
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .process_group(0);
    let mut reader = None;
    if launch.output {
        let (read, write) = std::io::pipe()?;
        command.stdout(write.try_clone()?).stderr(write);
        reader = Some(read);
    }

    let limit_memory = launch.limit_memory;
    unsafe {
        command.pre_exec(move || {
            // A crash is an answer here, not something to keep a dump of.
            libc::setrlimit(libc::RLIMIT_CORE, &libc::rlimit { rlim_cur: 0, rlim_max: 0 });
            // The same addresses in every run: a mutant that reads what it should not reads the same each time.
            #[cfg(target_os = "linux")]
            libc::personality(libc::ADDR_NO_RANDOMIZE as libc::c_ulong);
            if limit_memory {
                libc::setrlimit(libc::RLIMIT_DATA, &libc::rlimit { rlim_cur: MEMORY_LIMIT, rlim_max: MEMORY_LIMIT });
            }

            Ok(())
        });
    }

    let started = Instant::now();
    let mut child = command.spawn()?;
    drop(command); // it holds the pipe's other end
    let id = child.id();
    let reading = reader.map(|mut reader| {
        std::thread::spawn(move || {
            let mut bytes = Vec::new();
            let _ = reader.read_to_end(&mut bytes);
            String::from_utf8_lossy(&bytes).into_owned()
        })
    });
    let (sender, ended) = mpsc::channel();
    let waiting = std::thread::spawn(move || {
        // The process stays until it is waited for below, so its number cannot be another's by then.
        let mut info: libc::siginfo_t = unsafe { std::mem::zeroed() };
        while unsafe { libc::waitid(libc::P_PID, id, &mut info, libc::WEXITED | libc::WNOWAIT) } == -1
            && std::io::Error::last_os_error().kind() == std::io::ErrorKind::Interrupted
        {}

        let _ = sender.send(());
    });
    let in_time = ended.recv_timeout(launch.timeout).is_ok();
    let elapsed = started.elapsed();
    // With what it started, which may hold the pipe open.
    unsafe { libc::kill(-(id as i32), libc::SIGKILL) };
    let status = child.wait()?;
    let _ = waiting.join();
    let output = reading.and_then(|r| r.join().ok()).unwrap_or_default();
    Ok(Ended { status: in_time.then_some(status), output, elapsed })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn shell(script: &str, timeout: u64) -> Ended {
        run(&Launch {
            program: Path::new("/bin/sh"),
            directory: Path::new("/"),
            arguments: &["-c".to_string(), script.to_string()],
            variables: &[("GREETING", "hello".to_string())],
            limit_memory: true,
            output: true,
            timeout: Duration::from_millis(timeout),
        })
        .unwrap()
    }

    #[test]
    fn a_program_ends_with_its_code_and_output() {
        let ended = shell("echo $GREETING; echo there >&2; exit 97", 10_000);
        assert_eq!((ended.status.unwrap().code(), ended.output.as_str()), (Some(97), "hello\nthere\n"));
    }

    #[test]
    fn a_program_is_stopped_with_what_it_started() {
        let started = Instant::now();
        assert!(shell("sleep 30 & sleep 30", 100).status.is_none());
        assert_eq!(shell("sleep 30 & exit 0", 10_000).status.unwrap().code(), Some(0));
        assert!(started.elapsed() < Duration::from_secs(10));
    }
}
