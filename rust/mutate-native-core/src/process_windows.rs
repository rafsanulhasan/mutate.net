//! Runs a program with some of its instructions changed. The program is not copied: it starts stopped, its code is
//! changed in memory, and it goes on. A job object ends it with everything it started.
//!
//! To find out which places a test reaches, the program runs under the debugging interface with a breakpoint at every
//! place, which is taken out when it is hit.

use std::collections::{HashMap, HashSet};
use std::io::{Error, Read};
use std::os::windows::io::{AsRawHandle, FromRawHandle, OwnedHandle};
use std::os::windows::process::{CommandExt, ExitStatusExt};
use std::process::{Child, Command, ExitStatus, Stdio};
use std::time::{Duration, Instant};

use anyhow::{Context, Result, bail};
use windows_sys::Win32::Foundation::{
    CloseHandle, DBG_CONTINUE, DBG_EXCEPTION_NOT_HANDLED, EXCEPTION_BREAKPOINT, HANDLE, WAIT_FAILED, WAIT_OBJECT_0, WAIT_TIMEOUT,
};
use windows_sys::Win32::System::Diagnostics::Debug::{
    CONTEXT, CONTEXT_CONTROL_AMD64, CREATE_PROCESS_DEBUG_EVENT, CREATE_THREAD_DEBUG_EVENT, ContinueDebugEvent, DEBUG_EVENT,
    EXCEPTION_DEBUG_EVENT, EXIT_PROCESS_DEBUG_EVENT, EXIT_THREAD_DEBUG_EVENT, FlushInstructionCache, GetThreadContext,
    LOAD_DLL_DEBUG_EVENT, ReadProcessMemory, SEM_FAILCRITICALERRORS, SEM_NOGPFAULTERRORBOX, SetErrorMode, SetThreadContext,
    WaitForDebugEvent, WriteProcessMemory,
};
use windows_sys::Win32::System::JobObjects::{
    AssignProcessToJobObject, CreateJobObjectW, IsProcessInJob, JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION,
    JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, JOB_OBJECT_LIMIT_PROCESS_MEMORY, JOBOBJECT_EXTENDED_LIMIT_INFORMATION,
    JobObjectExtendedLimitInformation, SetInformationJobObject, TerminateJobObject,
};
use windows_sys::Win32::System::Memory::{PAGE_EXECUTE_READWRITE, VirtualProtectEx};
use windows_sys::Win32::System::Threading::{
    CREATE_SUSPENDED, DEBUG_ONLY_THIS_PROCESS, OpenProcess, PROCESS_BASIC_INFORMATION, PROCESS_QUERY_INFORMATION, WaitForSingleObject,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{FindWindowExW, GetWindowThreadProcessId};
use windows_sys::w;

use crate::process::{Ended, Launch, MEMORY_LIMIT, OUTPUT_LIMIT};

const BREAKPOINT: u8 = 0xCC; // int3
const DIALOG: *const u16 = w!("#32770"); // the class of every message box
const ERROR_TITLE: *const u16 = w!("Microsoft Visual C++ Runtime Library");
/// How often a running program is looked at for an error window.
const LOOK: Duration = Duration::from_millis(50);
/// What a program ends with when abort() is not stopped by a window.
const ABORTED: u32 = 3;

#[link(name = "ntdll")]
unsafe extern "system" {
    fn NtResumeProcess(process: HANDLE) -> i32;
    fn NtQueryInformationProcess(process: HANDLE, class: i32, information: *mut core::ffi::c_void, length: u32, returned: *mut u32) -> i32;
}

fn done(result: i32, what: &str) -> Result<()> {
    if result == 0 { Err(Error::last_os_error()).context(what.to_string()) } else { Ok(()) }
}

/// A program and everything it starts, which end when this goes out of scope.
struct Job(OwnedHandle);

impl Job {
    fn new(limit_memory: bool) -> Result<Self> {
        let handle = unsafe { CreateJobObjectW(std::ptr::null(), std::ptr::null()) };
        done(!handle.is_null() as i32, "making a job")?;
        let job = Self(unsafe { OwnedHandle::from_raw_handle(handle) });
        let mut limits: JOBOBJECT_EXTENDED_LIMIT_INFORMATION = unsafe { std::mem::zeroed() };
        // A crash is an answer here, not something to show a window for.
        limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION;
        if limit_memory {
            limits.BasicLimitInformation.LimitFlags |= JOB_OBJECT_LIMIT_PROCESS_MEMORY;
            limits.ProcessMemoryLimit = MEMORY_LIMIT as usize;
        }

        let size = size_of_val(&limits) as u32;
        let set =
            unsafe { SetInformationJobObject(job.0.as_raw_handle(), JobObjectExtendedLimitInformation, (&raw const limits).cast(), size) };
        done(set, "limiting the job")?;
        Ok(job)
    }

    fn end(&self, code: u32) {
        unsafe { TerminateJobObject(self.0.as_raw_handle(), code) };
    }

    /// Whether one of its programs shows the error window of Microsoft's C runtime. The debug runtime opens it for a
    /// failed assertion, abort(), a broken heap and the checks of /RTC, and the program waits for someone to answer.
    fn shows_error(&self) -> bool {
        let mut window = std::ptr::null_mut();
        loop {
            window = unsafe { FindWindowExW(std::ptr::null_mut(), window, DIALOG, ERROR_TITLE) };
            if window.is_null() {
                return false;
            }

            let (mut id, mut inside) = (0, 0);
            unsafe {
                GetWindowThreadProcessId(window, &mut id);
                let process = OpenProcess(PROCESS_QUERY_INFORMATION, 0, id);
                if !process.is_null() {
                    IsProcessInJob(process, self.0.as_raw_handle(), &mut inside);
                    CloseHandle(process);
                }
            }

            if inside != 0 {
                return true;
            }
        }
    }
}

impl Drop for Job {
    fn drop(&mut self) {
        self.end(1);
    }
}

/// The memory of a stopped program.
struct Memory(HANDLE);

impl Memory {
    fn read(&self, at: u64, bytes: &mut [u8]) -> Result<()> {
        let read = unsafe { ReadProcessMemory(self.0, at as *const _, bytes.as_mut_ptr().cast(), bytes.len(), std::ptr::null_mut()) };
        done(read, "reading the program's memory")
    }

    /// Changes code, which cannot be written until its protection is off.
    fn write(&self, at: u64, bytes: &[u8]) -> Result<()> {
        let mut before = 0;
        unsafe {
            done(
                VirtualProtectEx(self.0, at as *const _, bytes.len(), PAGE_EXECUTE_READWRITE, &mut before),
                "changing the program's code",
            )?;
            let written = WriteProcessMemory(self.0, at as *const _, bytes.as_ptr().cast(), bytes.len(), std::ptr::null_mut());
            done(written, "changing the program's code")?;
            VirtualProtectEx(self.0, at as *const _, bytes.len(), before, &mut before);
            FlushInstructionCache(self.0, at as *const _, bytes.len());
        }

        Ok(())
    }

    /// Where the program was loaded: its process environment block says so before it runs.
    fn base(&self) -> Result<u64> {
        let mut basic: PROCESS_BASIC_INFORMATION = unsafe { std::mem::zeroed() };
        let size = size_of_val(&basic) as u32;
        let status = unsafe { NtQueryInformationProcess(self.0, 0, (&raw mut basic).cast(), size, std::ptr::null_mut()) };
        if status < 0 {
            bail!("where the program is in memory is not known (status {status:#x})");
        }

        let mut base = [0; 8];
        self.read(basic.PebBaseAddress as u64 + 0x10, &mut base)?;
        Ok(u64::from_le_bytes(base))
    }
}

/// Whether programs can be run with changes here.
pub fn check() -> Result<()> {
    Ok(())
}

pub fn run(launch: &Launch) -> Result<Ended> {
    let (mut reader, writer) = std::io::pipe()?;
    // The programs take this over: no window when one crashes.
    unsafe { SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX) };
    let watched = !launch.watch.is_empty();
    let mut command = Command::new(launch.program);
    command
        .args(launch.arguments)
        .current_dir(launch.directory)
        // Under a debugger Windows checks every allocation, which is slow and hides what a test would see.
        .env("_NO_DEBUG_HEAP", "1")
        .stdin(Stdio::null())
        .stdout(writer.try_clone()?)
        .stderr(writer)
        .creation_flags(if watched { DEBUG_ONLY_THIS_PROCESS } else { CREATE_SUSPENDED });
    let job = Job::new(launch.limit_memory)?;
    let start = Instant::now();
    let mut child = command.spawn().with_context(|| format!("{} does not start", launch.program.display()))?;
    drop(command); // it holds the pipe's other end
    let mut stopped = Stopped { child: &mut child, over: false };
    let process = stopped.child.as_raw_handle();
    done(unsafe { AssignProcessToJobObject(job.0.as_raw_handle(), process) }, "putting the program in a job")?;
    // The output is read beside: a program that fills the pipe waits for it.
    let reading = std::thread::spawn(move || {
        let (mut output, mut buffer) = (Vec::new(), [0; 1 << 16]);
        while let Ok(n @ 1..) = reader.read(&mut buffer) {
            output.extend(&buffer[..n.min(OUTPUT_LIMIT - output.len())]);
        }

        output
    });
    let deadline = start + launch.timeout;
    let mut reached = HashSet::new();
    let status = if watched {
        watch(&stopped, launch, &job, deadline, &mut reached)?
    } else {
        let memory = Memory(process);
        patch(&memory, memory.base()?, launch)?;
        let resumed = unsafe { NtResumeProcess(process) };
        if resumed < 0 {
            bail!("the program does not go on (status {resumed:#x})");
        }

        loop {
            match unsafe { WaitForSingleObject(process, millis(deadline.min(Instant::now() + LOOK))) } {
                WAIT_OBJECT_0 => break Some(stopped.child.wait()?),
                WAIT_FAILED => return Err(Error::last_os_error()).context("waiting for the program"),
                WAIT_TIMEOUT if Instant::now() >= deadline => break None,
                _ if job.shows_error() => job.end(ABORTED),
                _ => {}
            }
        }
    };
    let elapsed = start.elapsed();
    stopped.over = true;
    drop(job);
    let output = reading.join().unwrap_or_default();
    Ok(Ended { status, output: String::from_utf8_lossy(&output).into_owned(), reached, elapsed })
}

/// A program that must not stay behind when something fails before it is in its job.
struct Stopped<'a> {
    child: &'a mut Child,
    over: bool,
}

impl Drop for Stopped<'_> {
    fn drop(&mut self) {
        if !self.over {
            let _ = self.child.kill();
        }
    }
}

fn millis(deadline: Instant) -> u32 {
    (deadline.saturating_duration_since(Instant::now()).as_millis() + 1).min(i32::MAX as u128) as u32
}

/// Makes the changes of a launch in the program loaded at `base`. The answer is the offset of the file's addresses there.
fn patch(memory: &Memory, base: u64, launch: &Launch) -> Result<u64> {
    let word = |at: u64| -> Result<u64> {
        let mut bytes = [0; 4];
        memory.read(at, &mut bytes)?;
        Ok(u32::from_le_bytes(bytes) as u64)
    };
    // The program's header is loaded with it, and says where the first instruction is.
    let entry = base + word(base + word(base + 0x3C)? + 0x28)?;
    let offset = entry.wrapping_sub(launch.entry);
    for patch in launch.patches {
        memory.write(patch.address.wrapping_add(offset), &patch.bytes)?;
    }

    Ok(offset)
}

/// Runs the program with a breakpoint at every place to watch, until it ends.
fn watch(program: &Stopped, launch: &Launch, job: &Job, deadline: Instant, reached: &mut HashSet<u64>) -> Result<Option<ExitStatus>> {
    let id = program.child.id();
    let memory = Memory(program.child.as_raw_handle());
    let mut originals: HashMap<u64, u8> = HashMap::new();
    let mut threads: HashMap<u32, HANDLE> = HashMap::new();
    let mut offset = 0;
    let mut late = false;
    let mut failed = None;
    // Every event has to be taken up to the end of the program: this thread watches the next one too.
    let mut last = deadline;
    loop {
        let mut event: DEBUG_EVENT = unsafe { std::mem::zeroed() };
        if unsafe { WaitForDebugEvent(&mut event, millis(last)) } == 0 {
            if late {
                bail!("the program cannot be stopped");
            }

            late = true;
            last = Instant::now() + Duration::from_secs(10);
            job.end(1);
            continue;
        }

        let mut answer = DBG_EXCEPTION_NOT_HANDLED;
        let mut ended = None;
        if event.dwProcessId == id {
            match event.dwDebugEventCode {
                CREATE_PROCESS_DEBUG_EVENT => {
                    let info = unsafe { event.u.CreateProcessInfo };
                    unsafe { CloseHandle(info.hFile) };
                    threads.insert(event.dwThreadId, info.hThread);
                    let mut prepare = || -> Result<()> {
                        offset = patch(&memory, info.lpBaseOfImage as u64, launch)?;
                        for address in launch.watch {
                            let at = address.wrapping_add(offset);
                            let mut original = [0];
                            memory.read(at, &mut original)?;
                            if originals.insert(at, original[0]).is_none() {
                                memory.write(at, &[BREAKPOINT])?;
                            }
                        }

                        Ok(())
                    };
                    if let Err(error) = prepare() {
                        failed = Some(error);
                        job.end(1);
                    }
                }
                CREATE_THREAD_DEBUG_EVENT => {
                    threads.insert(event.dwThreadId, unsafe { event.u.CreateThread.hThread });
                }
                EXIT_THREAD_DEBUG_EVENT => {
                    threads.remove(&event.dwThreadId);
                }
                LOAD_DLL_DEBUG_EVENT => {
                    unsafe { CloseHandle(event.u.LoadDll.hFile) };
                }
                EXIT_PROCESS_DEBUG_EVENT => ended = Some(unsafe { event.u.ExitProcess.dwExitCode }),
                EXCEPTION_DEBUG_EVENT => {
                    let record = unsafe { event.u.Exception.ExceptionRecord };
                    if record.ExceptionCode == EXCEPTION_BREAKPOINT {
                        let at = record.ExceptionAddress as u64;
                        // The other breakpoint is the one Windows stops a debugged program at before it starts.
                        answer = DBG_CONTINUE;
                        if let Some(original) = originals.get(&at) {
                            // Threads that hit it at the same time come here too, after it is gone: they only step back.
                            if reached.insert(at.wrapping_sub(offset)) {
                                memory.write(at, &[*original])?;
                            }

                            if let Some(thread) = threads.get(&event.dwThreadId) {
                                go_to(*thread, at)?;
                            }
                        }
                    }
                }
                _ => {}
            }
        }

        unsafe { ContinueDebugEvent(event.dwProcessId, event.dwThreadId, answer) };
        if let Some(code) = ended {
            return match failed {
                Some(error) => Err(error),
                None => Ok((!late).then(|| ExitStatus::from_raw(code))),
            };
        }
    }
}

/// Windows wants a thread's registers at an address divisible by 16.
#[repr(align(16))]
struct Registers(CONTEXT);

/// Lets a stopped thread go on at an address.
fn go_to(thread: HANDLE, at: u64) -> Result<()> {
    let mut registers = Registers(unsafe { std::mem::zeroed() });
    registers.0.ContextFlags = CONTEXT_CONTROL_AMD64;
    done(unsafe { GetThreadContext(thread, &mut registers.0) }, "reading the program's registers")?;
    registers.0.Rip = at;
    done(unsafe { SetThreadContext(thread, &registers.0) }, "changing the program's registers")
}

#[cfg(test)]
mod tests {
    use std::path::Path;

    use object::Object;

    use super::*;

    /// Where a program starts. It may have no debug information, as those of Windows.
    fn entry(program: &Path) -> u64 {
        object::File::parse(&*std::fs::read(program).unwrap()).unwrap().entry()
    }

    fn shell(script: &str, watch: bool, timeout: Duration) -> Ended {
        let program = Path::new(r"C:\Windows\System32\cmd.exe");
        let entry = entry(program);
        run(&Launch {
            program,
            directory: Path::new(r"C:\Windows"),
            arguments: &["/d".to_string(), "/c".to_string(), script.to_string()],
            patches: &[],
            watch: if watch { std::slice::from_ref(&entry) } else { &[] },
            entry,
            functions: &[],
            limit_memory: true,
            timeout,
        })
        .unwrap()
    }

    const LONG: Duration = Duration::from_secs(30);

    #[test]
    fn a_program_runs_the_same_with_and_without_breakpoints() {
        for watch in [false, true] {
            let ended = shell("cd& cmd /c echo one& echo error>&2& exit 3", watch, LONG);
            let lines: Vec<&str> = ended.output.lines().map(str::trim).collect();
            assert!(lines[0].eq_ignore_ascii_case(r"C:\Windows"), "{lines:?}");
            assert_eq!(lines[1..], ["one", "error"]);
            assert_eq!(ended.status.unwrap().code(), Some(3));
            assert_eq!(ended.reached.len(), watch as usize);
        }
    }

    #[test]
    fn a_program_that_does_not_end_is_stopped() {
        for watch in [false, true] {
            let ended = shell("for /l %i in (1,0,2) do @rem", watch, Duration::from_millis(500));
            assert!(ended.status.is_none());
            assert!(ended.elapsed < Duration::from_secs(5), "{:?}", ended.elapsed);
        }
    }

    #[test]
    #[ignore = "the next test starts it, as a program that waits for an answer"]
    fn error_window() {
        use windows_sys::Win32::UI::WindowsAndMessaging::{MB_ABORTRETRYIGNORE, MessageBoxW};
        unsafe { MessageBoxW(std::ptr::null_mut(), w!("abort() has been called"), ERROR_TITLE, MB_ABORTRETRYIGNORE) };
    }

    #[test]
    fn an_error_window_of_the_c_runtime_ends_the_program() {
        let program = std::env::current_exe().unwrap();
        let entry = entry(&program);
        let ended = run(&Launch {
            program: &program,
            directory: Path::new(r"C:\Windows"),
            arguments: &["--ignored", "--exact", "process_windows::tests::error_window"].map(String::from),
            patches: &[],
            watch: &[],
            entry,
            functions: &[],
            limit_memory: true,
            timeout: LONG,
        })
        .unwrap();
        assert_eq!(ended.status.unwrap().code(), Some(ABORTED as i32), "{}", ended.output);
        assert!(ended.elapsed < Duration::from_secs(20), "{:?}", ended.elapsed);
    }

    #[test]
    fn what_a_program_leaves_running_does_not_hold_the_run() {
        for watch in [false, true] {
            let ended = shell("start /b cmd /c for /l %i in (1,0,2) do @rem", watch, LONG);
            assert!(ended.status.unwrap().success());
            assert!(ended.elapsed < Duration::from_secs(10), "{:?}", ended.elapsed);
        }
    }
}
