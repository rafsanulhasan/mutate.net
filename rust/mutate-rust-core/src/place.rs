//! Writes the instrumented code of a file: every mutant in place behind `crate::__mutate::is(id)`. It also
//! returns where each mutant's code sits in the output, so a compiler error there can be blamed on it.

use std::collections::HashSet;

use crate::analyze::{Analysis, SiteKind};

pub const SWITCH: &str = "crate::__mutate::is";

/// The runtime switch, appended to each crate root. `MUTATE_ACTIVE` names the active mutant; with no mutant
/// active and `MUTATE_COVERAGE` set to a folder, every mutant reached is written there with the name of the
/// thread that reached it (libtest names each test's thread after the test) and how often that thread reached it.
/// Each thread counts on its own and writes a line when its count reaches a power of two and when it ends, so the
/// last line of a thread and mutant holds its count, or at least half of it when the process ended first.
/// With a mutant active and `MUTATE_HIT_LIMIT` set, the switch counts the active mutant's hits; past the limit it
/// writes a marker to standard error and ends the process with exit code 86 (an endless loop, most likely).
pub const RUNTIME: &str = r#"
#[doc(hidden)]
#[allow(warnings, clippy::all)]
pub(crate) mod __mutate {
    static HITS: ::std::sync::atomic::AtomicU64 = ::std::sync::atomic::AtomicU64::new(0);

    pub(crate) fn is(id: u32) -> bool {
        static STATE: ::std::sync::OnceLock<(u32, u64)> = ::std::sync::OnceLock::new();
        let &(active, limit) = STATE.get_or_init(|| {
            let number = |name: &str| ::std::env::var(name).ok().and_then(|v| v.trim().parse::<u64>().ok()).unwrap_or(0);
            (number("MUTATE_ACTIVE") as u32, number("MUTATE_HIT_LIMIT"))
        });
        if active == 0 {
            cover(id);
            return false;
        }
        if active != id {
            return false;
        }
        if limit != 0 && HITS.fetch_add(1, ::std::sync::atomic::Ordering::Relaxed) >= limit {
            limit_reached(limit);
        }
        true
    }

    #[cold]
    #[inline(never)]
    fn limit_reached(limit: u64) -> ! {
        use ::std::io::Write;
        // Straight to the stream: the test harness captures eprintln! and would drop it on exit.
        let _ = writeln!(::std::io::stderr(), "mutate.net: hit limit reached: the active mutant's code ran more than {} times", limit);
        ::std::process::exit(86)
    }

    type Sink = ::std::sync::Mutex<::std::fs::File>;

    fn sink() -> Option<&'static Sink> {
        static SINK: ::std::sync::OnceLock<Option<Sink>> = ::std::sync::OnceLock::new();
        SINK.get_or_init(|| {
            let folder = ::std::env::var_os("MUTATE_COVERAGE")?;
            let path = ::std::path::Path::new(&folder).join(format!("{}.txt", ::std::process::id()));
            let file = ::std::fs::OpenOptions::new().create(true).append(true).open(path).ok()?;
            Some(::std::sync::Mutex::new(file))
        })
        .as_ref()
    }

    fn write(name: &str, serial: u64, id: u32, count: u64) {
        use ::std::io::Write;
        let Some(sink) = sink() else { return };
        let mut file = match sink.lock() {
            Ok(file) => file,
            Err(poisoned) => poisoned.into_inner(),
        };
        let _ = writeln!(file, "{}\t{}\t{}\t{}", name, serial, id, count);
        let _ = file.flush();
    }

    struct Counts {
        name: String,
        serial: u64,
        counts: ::std::collections::HashMap<u32, u64>,
    }

    impl Drop for Counts {
        fn drop(&mut self) {
            for (&id, &count) in &self.counts {
                if !count.is_power_of_two() {
                    write(&self.name, self.serial, id, count);
                }
            }
        }
    }

    fn cover(id: u32) {
        static SERIAL: ::std::sync::atomic::AtomicU64 = ::std::sync::atomic::AtomicU64::new(0);
        thread_local! {
            static COUNTS: ::std::cell::RefCell<Option<Counts>> = const { ::std::cell::RefCell::new(None) };
        }
        if sink().is_none() {
            return;
        }
        let _ = COUNTS.try_with(|counts| {
            let Ok(mut counts) = counts.try_borrow_mut() else { return };
            let counts = counts.get_or_insert_with(|| Counts {
                name: ::std::thread::current().name().unwrap_or("").to_string(),
                serial: SERIAL.fetch_add(1, ::std::sync::atomic::Ordering::Relaxed),
                counts: Default::default(),
            });
            let count = counts.counts.entry(id).or_insert(0);
            *count += 1;
            if count.is_power_of_two() {
                write(&counts.name, counts.serial, id, *count);
            }
        });
    }
}
"#;

/// Where a mutant's code sits in the instrumented output (byte offsets).
pub struct Placed {
    pub id: u32,
    pub start: usize,
    pub end: usize,
}

pub struct Instrumented {
    pub code: String,
    pub placed: Vec<Placed>,
}

/// Instruments a file. `number(i)` gives mutation `i` its run-wide id; mutants in `skip` are left out.
pub fn place(analysis: &Analysis, number: &dyn Fn(usize) -> u32, skip: &HashSet<u32>, crate_root: bool) -> Instrumented {
    let mut order: Vec<usize> = (0..analysis.sites.len()).collect();
    // Outer sites first; a guard's removal wraps the guard's own mutants.
    order.sort_by_key(|&s| {
        let site = &analysis.sites[s];
        (site.start, std::cmp::Reverse(site.end), site.kind != SiteKind::GuardRemoval)
    });
    let mut by_site: Vec<Vec<usize>> = vec![Vec::new(); analysis.sites.len()];
    for (i, m) in analysis.mutations.iter().enumerate() {
        if !skip.contains(&number(i)) {
            by_site[m.site].push(i);
        }
    }

    let mut writer = Writer { analysis, number, by_site: &by_site, out: String::new(), placed: Vec::new() };
    writer.range(0, analysis.source.len(), &order);
    if crate_root {
        writer.out.push_str(RUNTIME);
    }

    Instrumented { code: writer.out, placed: writer.placed }
}

struct Writer<'a> {
    analysis: &'a Analysis,
    number: &'a dyn Fn(usize) -> u32,
    by_site: &'a [Vec<usize>],
    out: String,
    placed: Vec<Placed>,
}

impl Writer<'_> {
    fn contains(&self, outer: usize, inner: usize) -> bool {
        let (o, i) = (&self.analysis.sites[outer], &self.analysis.sites[inner]);
        i.start >= o.start && i.end <= o.end && !(o.kind == SiteKind::Insert && i.kind != SiteKind::Insert)
    }

    /// Writes `source[start..end]` with the given sites (sorted, all inside the range) in place.
    fn range(&mut self, start: usize, end: usize, sites: &[usize]) {
        let source = &self.analysis.source;
        let mut at = start;
        let mut i = 0;
        while i < sites.len() {
            let s = sites[i];
            let mut j = i + 1;
            while j < sites.len() && self.contains(s, sites[j]) && self.analysis.sites[s].kind != SiteKind::Insert {
                j += 1;
            }

            let site = &self.analysis.sites[s];
            if site.start < at {
                // Overlaps a site already written (should not happen with a well-formed tree): leave it out.
                i = j;
                continue;
            }

            self.out.push_str(&source[at..site.start]);
            self.site(s, &sites[i + 1..j]);
            at = site.end;
            i = j;
        }

        self.out.push_str(&source[at..end]);
    }

    fn site(&mut self, s: usize, children: &[usize]) {
        let site = &self.analysis.sites[s];
        let mutants = &self.by_site[s];
        match site.kind {
            SiteKind::Insert => {
                for &m in mutants {
                    let id = (self.number)(m);
                    let mutation = &self.analysis.mutations[m];
                    let start = self.out.len();
                    if mutation.id == crate::mutators::ARM_REMOVAL {
                        self.out.push_str(&format!(" if !{SWITCH}({id})"));
                    } else {
                        self.out.push_str(&format!("if {SWITCH}({id}) {{ return {}; }} ", mutation.code));
                    }

                    self.placed.push(Placed { id, start, end: self.out.len() });
                }
            }
            SiteKind::GuardRemoval => {
                let Some(&m) = mutants.first() else {
                    self.range(site.start, site.end, children);
                    return;
                };
                let id = (self.number)(m);
                let start = self.out.len();
                self.out.push_str(&format!("(!{SWITCH}({id}) && ("));
                self.placed.push(Placed { id, start, end: self.out.len() });
                self.range(site.start, site.end, children);
                self.out.push_str("))");
            }
            SiteKind::Expr => {
                if mutants.is_empty() {
                    self.range(site.start, site.end, children);
                    return;
                }

                self.out.push('(');
                for (n, &m) in mutants.iter().enumerate() {
                    let id = (self.number)(m);
                    let start = self.out.len();
                    if n > 0 {
                        self.out.push_str(" else ");
                    }

                    self.out.push_str(&format!("if {SWITCH}({id}) {{ {} }}", self.analysis.mutations[m].code));
                    self.placed.push(Placed { id, start, end: self.out.len() });
                }

                self.out.push_str(" else { ");
                self.range(site.start, site.end, children);
                self.out.push_str(" })");
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::analyze::analyze;

    fn instrumented(source: &str, skip: &[u32]) -> String {
        let analysis = analyze(source, "src/lib.rs", &|_| true).unwrap();
        place(&analysis, &|i| i as u32 + 1, &skip.iter().copied().collect(), false).code
    }

    #[test]
    fn nests_mutants() {
        let code = instrumented("fn f(a: i32, b: i32) -> bool { a + b > 0 }", &[1, 2]);
        assert_eq!(
            code,
            "fn f(a: i32, b: i32) -> bool { (if crate::__mutate::is(3) { a + b >= 0 } else if crate::__mutate::is(4) { a + b < 0 } else if crate::__mutate::is(5) { a + b == 0 } else { (if crate::__mutate::is(6) { a - b } else if crate::__mutate::is(7) { a * b } else { a + b }) > 0 }) }"
        );
    }

    #[test]
    fn returns_early_for_body_values() {
        let code = instrumented("fn f() -> bool {\n    g()\n}", &[]);
        assert_eq!(code, "fn f() -> bool {if crate::__mutate::is(1) { return true; } if crate::__mutate::is(2) { return false; } \n    g()\n}");
    }

    #[test]
    fn removes_arms_with_a_guard() {
        let code = instrumented("fn f(x: u8) { match x { 1 => a(), 2 if b() => a(), _ => c() } }", &[1]);
        assert_eq!(
            code,
            "fn f(x: u8) { match x { 1 if !crate::__mutate::is(2) => a(), 2 if (!crate::__mutate::is(3) && ((if crate::__mutate::is(4) { true } else if crate::__mutate::is(5) { false } else { b() }))) => a(), _ => c() } }"
        );
    }

    #[test]
    fn keeps_lines() {
        let source = "fn f(a: i32) -> i32 {\n    let x = a + 1;\n    x * 2\n}\n";
        assert_eq!(instrumented(source, &[]).lines().count(), source.lines().count());
    }
}
