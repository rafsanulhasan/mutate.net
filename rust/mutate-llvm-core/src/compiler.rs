//! Stands in for the compilers during the project's build. Each file is compiled in two steps, with the mutants put into
//! the LLVM IR between them. What it doesn't know it passes on to the real compiler unchanged.

use std::ffi::OsStr;
use std::os::unix::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::{Command, ExitCode, Stdio};

use anyhow::{Context, Result, bail, ensure};
use mutate_debug_core::debug::normalize;
use mutate_debug_core::files::Files;

use crate::place::place;
use crate::units::{Program, Records, hash};

/// Set for the build by `instrument`.
pub const ROOT: &str = "MUTATE_LLVM_ROOT";
pub const RECORDS: &str = "MUTATE_LLVM_RECORDS";
pub const REAL_CC: &str = "MUTATE_LLVM_REAL_CC";
pub const REAL_CXX: &str = "MUTATE_LLVM_REAL_CXX";
/// Set for the linker that rustc starts.
const REAL_LINKER: &str = "MUTATE_LLVM_REAL_LINKER";
const CRATE_IR: &str = "MUTATE_LLVM_CRATE_IR";
const CRATE_KEY: &str = "MUTATE_LLVM_CRATE_KEY";
const CRATE_OPTIMIZED: &str = "MUTATE_LLVM_CRATE_OPTIMIZED";
const TOOLS: &str = "MUTATE_LLVM_TOOLS";

fn variable(name: &str) -> Result<PathBuf> {
    Ok(std::env::var_os(name).with_context(|| format!("{name} is not set: the compiler was not started by mutate.net"))?.into())
}

fn records() -> Result<Records> {
    Ok(Records(variable(RECORDS)?))
}

/// Puts the mutants into the module in a file, and records them. False when it has none.
fn change(ir: &Path, key: &str) -> Result<bool> {
    let text = std::fs::read_to_string(ir)?;
    let placed = place(&text, &Files::new(&variable(ROOT)?, &[])?);
    records()?.unit(key, &placed)?;
    if placed.sites.is_empty() {
        return Ok(false);
    }

    std::fs::write(ir, &placed.text)?;
    Ok(true)
}

fn remove(path: &Path) {
    // Kept to look into a compiler error.
    if std::env::var_os("MUTATE_LLVM_KEEP").is_none() {
        let _ = std::fs::remove_file(path);
    }
}

fn code(status: std::process::ExitStatus) -> ExitCode {
    ExitCode::from(status.code().unwrap_or(1) as u8)
}

fn replace_process(program: &Path, arguments: &[String]) -> Result<ExitCode> {
    Err(Command::new(program).args(arguments).exec()).with_context(|| program.display().to_string())
}

/// Options of clang whose value is the next argument.
const WITH_VALUE: &[&str] = &[
    "-o",
    "-I",
    "-D",
    "-U",
    "-L",
    "-l",
    "-x",
    "-T",
    "-u",
    "-z",
    "-e",
    "-F",
    "-A",
    "-B",
    "-MF",
    "-MT",
    "-MQ",
    "-MJ",
    "-include",
    "-imacros",
    "-isystem",
    "-iquote",
    "-idirafter",
    "-iprefix",
    "-iwithprefix",
    "-iwithprefixbefore",
    "-isysroot",
    "--sysroot",
    "-include-pch",
    "-cxx-isystem",
    "-Xclang",
    "-Xlinker",
    "-Xassembler",
    "-Xpreprocessor",
    "-Xarch_host",
    "-mllvm",
    "-arch",
    "-target",
    "--param",
    "-framework",
    "-rpath",
    "-install_name",
    "-current_version",
    "-compatibility_version",
    "-undefined",
    "-exported_symbols_list",
    "-dependency-file",
    "-serialize-diagnostics",
    "--serialize-diagnostics",
    "-index-store-path",
];

const SOURCE_EXTENSIONS: &[&str] = &["c", "cc", "cp", "cpp", "cxx", "c++", "C", "CPP", "m", "mm"];

/// A command line of clang.
#[derive(Default, Debug)]
struct Clang {
    arguments: Vec<String>,
    /// The places of the source files in it.
    sources: Vec<usize>,
    output: Option<String>,
    compile_only: bool,
    /// Something else than compiling and linking, or a library.
    other: bool,
    is_library: bool,
    has_inputs: bool,
}

impl Clang {
    fn read(arguments: Vec<String>) -> Self {
        let mut read = Clang::default();
        let mut i = 0;
        while i < arguments.len() {
            let argument = arguments[i].as_str();
            match argument {
                "-c" => read.compile_only = true,
                "-o" => read.output = arguments.get(i + 1).cloned(),
                "-S" | "-E" | "-M" | "-MM" | "-fsyntax-only" | "-emit-llvm" | "-emit-ast" | "--analyze" | "-###" | "-emit-pch"
                | "--precompile" | "-" => read.other = true,
                "-shared" | "-r" | "-dynamiclib" | "-bundle" => read.is_library = true,
                _ if argument.starts_with("--print") || argument.starts_with("-print") || argument.starts_with("-dump") => {
                    read.other = true
                }
                _ if WITH_VALUE.contains(&argument) => {}
                _ if argument.starts_with("-o") => read.output = Some(argument[2..].to_string()),
                _ if argument.starts_with('-') => {}
                _ => {
                    read.has_inputs = true;
                    let extension = Path::new(argument).extension().and_then(OsStr::to_str);
                    if extension.is_some_and(|e| SOURCE_EXTENSIONS.contains(&e)) {
                        read.sources.push(i);
                    }
                }
            }

            i += if WITH_VALUE.contains(&argument) { 2 } else { 1 };
        }

        read.arguments = arguments;
        read
    }

    /// The object or program that a source ends up in.
    fn target(&self, source: &str) -> String {
        match &self.output {
            Some(output) => output.clone(),
            None if self.compile_only => format!("{}.o", Path::new(source).file_stem().unwrap_or_default().to_string_lossy()),
            None => "a.out".to_string(),
        }
    }

    /// The arguments that compile one source to LLVM IR, with the file of dependencies the build expects.
    fn to_ir(&self, source: usize, ir: &Path) -> Vec<String> {
        let mut arguments = Vec::new();
        let mut i = 0;
        let (mut dependencies, mut named, mut targeted) = (false, false, false);
        while i < self.arguments.len() {
            let argument = self.arguments[i].as_str();
            let with_value = WITH_VALUE.contains(&argument);
            dependencies |= matches!(argument, "-MD" | "-MMD");
            named |= argument.starts_with("-MF");
            targeted |= argument.starts_with("-MT") || argument.starts_with("-MQ");
            let is_input = !argument.starts_with('-');
            if argument != "-c" && !argument.starts_with("-o") && (!is_input || i == source) {
                arguments.push(argument.to_string());
                if with_value {
                    arguments.extend(self.arguments.get(i + 1).cloned());
                }
            }

            i += if with_value { 2 } else { 1 };
        }

        let target = self.target(&self.arguments[source]);
        if dependencies && !named {
            arguments.extend(["-MF".to_string(), Path::new(&target).with_extension("d").to_string_lossy().into_owned()]);
        }

        if dependencies && !targeted {
            arguments.extend(["-MT".to_string(), target]);
        }

        arguments.extend(["-Qunused-arguments", "-g", "-S", "-emit-llvm", "-Xclang", "-disable-llvm-passes", "-o"].map(str::to_string));
        arguments.push(ir.to_string_lossy().into_owned());
        arguments
    }

    /// The arguments that do the rest, from the IR.
    fn from_ir(&self, irs: &[(usize, PathBuf)]) -> Vec<String> {
        let mut arguments = Vec::new();
        let mut i = 0;
        while i < self.arguments.len() {
            let argument = self.arguments[i].as_str();
            let with_value = WITH_VALUE.contains(&argument);
            // The language is the IR's now, and the dependencies are written.
            let done = argument.starts_with("-x")
                || argument.starts_with("-M")
                || argument.starts_with("-include")
                || argument.starts_with("-Wp,");
            if let Some((_, ir)) = irs.iter().find(|(source, _)| *source == i) {
                arguments.push(ir.to_string_lossy().into_owned());
            } else if !done {
                arguments.push(argument.to_string());
                if with_value {
                    arguments.extend(self.arguments.get(i + 1).cloned());
                }
            }

            i += if with_value { 2 } else { 1 };
        }

        if self.compile_only && self.output.is_none() {
            // The name would come from the IR's file.
            arguments.extend(["-o".to_string(), self.target(&self.arguments[irs[0].0])]);
        }

        arguments.push("-Qunused-arguments".to_string());
        arguments
    }
}

/// `cc` and `c++`: `real` is the variable that names the real compiler.
pub fn clang(real: &str, arguments: Vec<String>) -> Result<ExitCode> {
    let compiler = variable(real)?;
    let root = variable(ROOT)?;
    let here = std::env::current_dir()?;
    let clang = Clang::read(expand(arguments)?);
    let absolute = |path: &str| normalize(&here.join(path));
    let project = root.canonicalize().unwrap_or_else(|_| root.clone());
    let is_own = |path: PathBuf| path.starts_with(&project) && !path.iter().any(|part| part == "_deps" || part == "CMakeFiles");
    let own = clang.sources.iter().copied().filter(|i| absolute(&clang.arguments[*i]).canonicalize().is_ok_and(is_own));
    let own: Vec<usize> = if clang.other { Vec::new() } else { own.collect() };
    // One object of several sources is an error, which the compiler reports itself.
    let is_error = clang.compile_only && clang.output.is_some() && clang.sources.len() > 1;
    let links = !clang.other && !clang.compile_only && clang.has_inputs && !clang.is_library;
    // rustc links through cc as well; rustc below records those programs itself.
    let is_rust = clang.arguments.iter().any(|a| a.ends_with(".rcgu.o"));
    if (own.is_empty() || is_error) && !links || is_rust {
        return replace_process(&compiler, &clang.arguments);
    }

    let mut irs = Vec::new();
    let mut changed = false;
    for source in own {
        let key =
            format!("{}\0{}", absolute(&clang.target(&clang.arguments[source])).display(), absolute(&clang.arguments[source]).display());
        let ir = records()?.scratch(&key, "ll")?;
        let status = Command::new(&compiler).args(clang.to_ir(source, &ir)).status().with_context(|| compiler.display().to_string())?;
        if !status.success() {
            return Ok(code(status));
        }

        changed |= change(&ir, &key)?;
        irs.push((source, ir));
    }

    // Several sources and no name: one object for each.
    let separate = clang.compile_only && irs.len() > 1;
    let mut status = None;
    for step in if separate { irs.chunks(1).collect() } else { vec![&irs[..]] } {
        let arguments = if step.is_empty() { clang.arguments.clone() } else { clang.from_ir(step) };
        status = Some(Command::new(&compiler).args(arguments).status()?);
        if !status.unwrap().success() {
            break;
        }
    }

    let mut status = status.context("nothing was compiled")?;
    if !status.success() && changed {
        status = Command::new(&compiler).args(&clang.arguments).status()?;
        if status.success() {
            eprintln!("mutate.net: {} compiles only without mutants", clang.arguments.join(" "));
        }
    }

    irs.iter().for_each(|(_, ir)| remove(ir));
    let path = absolute(clang.output.as_deref().unwrap_or("a.out"));
    // CMake tries the compiler with small programs.
    if status.success() && links && !path.iter().any(|part| part == "CMakeFiles") {
        records()?.program(&path.display().to_string(), &Program { path, directory: None, is_test: false })?;
    }

    Ok(code(status))
}

/// Replaces `@file` by the arguments in the file.
fn expand(arguments: Vec<String>) -> Result<Vec<String>> {
    let mut expanded = Vec::new();
    for argument in arguments {
        match argument.strip_prefix('@').and_then(|path| std::fs::read_to_string(path).ok()) {
            Some(text) => expanded.extend(response_file(&text)),
            None => expanded.push(argument),
        }
    }

    Ok(expanded)
}

fn response_file(text: &str) -> Vec<String> {
    let (mut arguments, mut current, mut quote) = (Vec::new(), None::<String>, None);
    let mut characters = text.chars();
    while let Some(c) = characters.next() {
        match (c, quote) {
            ('\\', _) => current.get_or_insert_default().extend(characters.next()),
            (c, Some(q)) if c == q => quote = None,
            ('"' | '\'', None) => {
                quote = Some(c);
                current.get_or_insert_default();
            }
            (c, None) if c.is_whitespace() => arguments.extend(current.take()),
            (c, _) => current.get_or_insert_default().push(c),
        }
    }

    arguments.extend(current);
    arguments
}

/// The value of an option written as `--name value`, `--name=value` or, for codegen options, `-C name=value`.
fn values<'a>(arguments: &'a [String], name: &str) -> Vec<&'a str> {
    let with_equals = format!("{name}=");
    let pairs = arguments.iter().zip(arguments.iter().skip(1)).filter(|(option, _)| *option == name).map(|(_, value)| value.as_str());
    pairs.chain(arguments.iter().filter_map(|a| a.strip_prefix(&with_equals))).collect()
}

fn codegen<'a>(arguments: &'a [String], name: &str) -> Option<&'a str> {
    let separate =
        arguments.iter().zip(arguments.iter().skip(1)).filter(|(o, _)| matches!(o.as_str(), "-C" | "--codegen")).map(|(_, v)| v.as_str());
    let joined = arguments.iter().filter_map(|a| a.strip_prefix("-C").or_else(|| a.strip_prefix("--codegen="))).filter(|v| !v.is_empty());
    let prefix = format!("{name}=");
    separate.chain(joined).filter_map(|v| v.strip_prefix(&prefix)).next_back()
}

/// rustc, as cargo starts it for the crates of the workspace: the first argument is the real one.
pub fn rustc(arguments: Vec<String>) -> Result<ExitCode> {
    let (compiler, arguments) = arguments.split_first().context("the compiler is not given")?;
    let compiler = PathBuf::from(compiler);
    let crate_name = values(arguments, "--crate-name").first().copied().unwrap_or("");
    let emits = values(arguments, "--emit");
    let kinds = values(arguments, "--crate-type");
    let is_test = arguments.iter().any(|a| a == "--test");
    let source = arguments.iter().find(|a| a.ends_with(".rs") && !a.starts_with('-'));
    let builds = emits.iter().any(|e| e.split(',').any(|kind| kind == "link"));
    let (Some(source), true, false) = (source, builds, crate_name.starts_with("build_script_") || kinds.contains(&"proc-macro")) else {
        return replace_process(&compiler, arguments);
    };

    let directory = std::env::var_os("CARGO_MANIFEST_DIR").map(PathBuf::from);
    let source = normalize(&std::env::current_dir()?.join(source));
    let configuration: Vec<&str> = values(arguments, "--cfg");
    let key = hash(&format!("{}\0{crate_name}\0{is_test}\0{}\0{}", source.display(), kinds.join(","), configuration.join(",")));
    let ir = records()?.scratch(&key, "ll")?;
    let optimized = codegen(arguments, "opt-level").is_some_and(|l| l != "0") || arguments.iter().any(|a| a == "-O");

    // One module, as the source asks for it.
    let mut changed: Vec<String> = Vec::new();
    let mut rest = arguments.iter();
    while let Some(argument) = rest.next() {
        let dropped =
            |value: &str| ["incremental=", "codegen-units=", "linker=", "lto", "linker-plugin-lto"].iter().any(|p| value.starts_with(p));
        match argument.as_str() {
            "-C" | "--codegen" => {
                let value = rest.next().context("-C needs a value")?;
                if !dropped(value) {
                    changed.extend(["-C".to_string(), value.clone()]);
                }
            }
            _ if argument.strip_prefix("-C").or_else(|| argument.strip_prefix("--codegen=")).is_some_and(dropped) => {}
            _ => changed.push(argument.clone()),
        }
    }

    for option in ["codegen-units=1", "no-prepopulate-passes", "debuginfo=2"] {
        changed.extend(["-C".to_string(), option.to_string()]);
    }

    // The linker's kind is read from its name.
    changed.extend(["-C".to_string(), format!("linker={}", variable(RECORDS)?.join("link/cc").display())]);
    changed.push(format!("--emit=llvm-ir={}", ir.display()));
    let tools = tools(&compiler)?;
    let _ = std::fs::remove_file(ir.with_extension("o"));
    let status = Command::new(&compiler)
        .args(&changed)
        .env(REAL_LINKER, codegen(arguments, "linker").unwrap_or("cc"))
        .env(CRATE_IR, &ir)
        .env(CRATE_KEY, &key)
        .env(CRATE_OPTIMIZED, if optimized { "1" } else { "0" })
        .env(TOOLS, &tools)
        .status()
        .with_context(|| compiler.display().to_string())?;
    if !status.success() {
        return Ok(code(status));
    }

    let folder = PathBuf::from(values(arguments, "--out-dir").first().copied().unwrap_or("."));
    let name = format!("{crate_name}{}", codegen(arguments, "extra-filename").unwrap_or(""));
    let library = folder.join(format!("lib{name}.rlib"));
    if library.is_file() && !is_test {
        if !ir.with_extension("o").is_file() {
            compile_crate(&ir, &key, optimized, &tools)?;
        }

        replace_member(&library, &ir.with_extension("o"), &tools)?;
    }

    let program = folder.join(&name);
    if program.is_file() && (is_test || kinds.contains(&"bin")) {
        records()?.program(&format!("{}\0{crate_name}\0{is_test}", source.display()), &Program { path: program, directory, is_test })?;
    }

    remove(&ir);
    remove(&ir.with_extension("o"));
    Ok(ExitCode::SUCCESS)
}

/// The folder with the LLVM tools of a Rust toolchain.
fn tools(compiler: &Path) -> Result<PathBuf> {
    let ask = |arguments: &[&str]| -> Result<String> {
        let output = Command::new(compiler).args(arguments).stderr(Stdio::inherit()).output()?;
        Ok(String::from_utf8_lossy(&output.stdout).trim().to_string())
    };
    let version = ask(&["-vV"])?;
    let host = version.lines().find_map(|l| l.strip_prefix("host: ")).context("rustc does not say its host")?;
    let folder = Path::new(&ask(&["--print", "sysroot"])?).join("lib/rustlib").join(host).join("bin");
    ensure!(folder.join("llc").is_file(), "the Rust toolchain has no LLVM tools; add them with: rustup component add llvm-tools");
    Ok(folder)
}

/// Compiles the IR of a crate with its mutants to an object beside it.
fn compile_crate(ir: &Path, key: &str, optimized: bool, tools: &Path) -> Result<()> {
    change(ir, key)?;
    let run = |tool: &str, arguments: &[&OsStr]| -> Result<()> {
        let status = Command::new(tools.join(tool)).args(arguments).status().with_context(|| tool.to_string())?;
        ensure!(status.success(), "{tool} failed on {}", ir.display());
        Ok(())
    };
    let mut input = ir.to_path_buf();
    if optimized {
        input = ir.with_extension("bc");
        run("opt", &["-passes=default<O2>".as_ref(), ir.as_ref(), "-o".as_ref(), input.as_ref()])?;
    }

    let level = if optimized { "-O2" } else { "-O0" };
    let object = ir.with_extension("o");
    let options = [level, "-filetype=obj", "-relocation-model=pic", "--function-sections", "--data-sections", "-o"].map(OsStr::new);
    run("llc", &[&options[..], &[object.as_ref(), input.as_ref()]].concat())?;
    if optimized {
        remove(&input);
    }

    Ok(())
}

fn is_crate_object(name: &str) -> bool {
    name.ends_with("-cgu.0.rcgu.o")
}

/// Puts the crate's object into its library in place of the compiler's.
fn replace_member(library: &Path, object: &Path, tools: &Path) -> Result<()> {
    let archiver = tools.join("llvm-ar");
    let list = Command::new(&archiver).arg("t").arg(library).output()?;
    let names = String::from_utf8_lossy(&list.stdout).into_owned();
    let Some(member) = names.lines().find(|n| is_crate_object(n)) else {
        // A crate of generic functions only has no code of its own.
        return Ok(());
    };
    let folder = object.with_extension("member");
    std::fs::create_dir_all(&folder)?;
    let copy = folder.join(member);
    std::fs::copy(object, &copy)?;
    let status = Command::new(&archiver).arg("r").arg(library).arg(&copy).status()?;
    std::fs::remove_dir_all(&folder)?;
    ensure!(status.success(), "llvm-ar failed on {}", library.display());
    Ok(())
}

/// The linker that rustc starts. The crate's object is still a file of its own here.
pub fn link(arguments: Vec<String>) -> Result<ExitCode> {
    let linker = variable(REAL_LINKER)?;
    let object = expand(arguments.clone())?.into_iter().find(|a| is_crate_object(a));
    if let Some(object) = object {
        let ir = variable(CRATE_IR)?;
        let key = std::env::var(CRATE_KEY)?;
        if !ir.is_file() {
            bail!("rustc wrote no LLVM IR for {object}");
        }

        compile_crate(&ir, &key, std::env::var(CRATE_OPTIMIZED).is_ok_and(|v| v == "1"), &variable(TOOLS)?)?;
        std::fs::copy(ir.with_extension("o"), &object)?;
    }

    replace_process(&linker, &arguments)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn read(line: &str) -> Clang {
        Clang::read(line.split(' ').map(str::to_string).collect())
    }

    #[test]
    fn a_file_is_compiled_in_two_steps() {
        let clang = read("-Iinc -std=c++17 -MD -MT x.o -MF x.d -x c++ -c src/x.cpp -o out/x.o");
        assert_eq!((clang.sources.as_slice(), clang.compile_only, clang.output.as_deref()), (&[10][..], true, Some("out/x.o")));
        assert_eq!(
            clang.to_ir(10, Path::new("/s/1.ll")).join(" "),
            "-Iinc -std=c++17 -MD -MT x.o -MF x.d -x c++ src/x.cpp -Qunused-arguments -g -S -emit-llvm -Xclang -disable-llvm-passes -o /s/1.ll"
        );
        assert_eq!(clang.from_ir(&[(10, "/s/1.ll".into())]).join(" "), "-Iinc -std=c++17 -c /s/1.ll -o out/x.o -Qunused-arguments");
    }

    #[test]
    fn dependencies_keep_the_names_the_compiler_gives_them() {
        let arguments = read("-MMD -c a.c").to_ir(2, Path::new("1.ll")).join(" ");
        assert!(arguments.starts_with("-MMD a.c -MF a.d -MT a.o "), "{arguments}");
        assert!(read("-c a.c").from_ir(&[(1, "1.ll".into())]).join(" ").ends_with("-o a.o -Qunused-arguments"));
    }

    #[test]
    fn a_program_of_several_files_keeps_its_libraries() {
        let clang = read("-O2 a.c b.o c.c -lm -o app");
        assert_eq!((clang.sources.as_slice(), clang.compile_only, clang.is_library), (&[1, 3][..], false, false));
        assert_eq!(clang.from_ir(&[(1, "1.ll".into()), (3, "3.ll".into())]).join(" "), "-O2 1.ll b.o 3.ll -lm -o app -Qunused-arguments");
        assert!(clang.to_ir(3, Path::new("3.ll")).join(" ").starts_with("-O2 c.c -lm "));
        assert!(read("-E a.c").other && read("--print-file-name=x").other && read("-shared a.o").is_library);
    }

    #[test]
    fn response_files_are_read_as_the_compiler_reads_them() {
        assert_eq!(response_file("a \"b c\"\n'd' e\\ f \"\""), ["a", "b c", "d", "e f", ""]);
    }

    #[test]
    fn options_of_rustc() {
        let arguments: Vec<String> =
            "--emit=dep-info,link --crate-type bin -C opt-level=3 -Copt-level=1".split(' ').map(str::to_string).collect();
        assert_eq!((values(&arguments, "--emit"), values(&arguments, "--crate-type")), (vec!["dep-info,link"], vec!["bin"]));
        assert_eq!((codegen(&arguments, "opt-level"), codegen(&arguments, "linker")), (Some("1"), None));
    }
}
