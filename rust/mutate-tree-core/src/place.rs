//! Writes the instrumented code of a file: every mutant in place behind the language's switch, and where each
//! mutant's code sits in the output, so that a compiler error there can be blamed on it.

use std::collections::HashSet;

use crate::analyze::{Analysis, SiteKind};

/// Where a mutant sits in the instrumented output (byte offsets).
pub struct Placed {
    pub id: u32,
    /// The mutant's own code.
    pub code: (usize, usize),
    /// The site, with the original code and the other mutants of it.
    pub site: (usize, usize),
    /// The enclosing function or declaration.
    pub member: (usize, usize),
}

pub struct Instrumented {
    pub code: String,
    pub placed: Vec<Placed>,
}

/// Instruments a file. `number(i)` gives mutation `i` its run-wide id; mutants in `skip` are left out.
pub fn place(analysis: &Analysis, number: &dyn Fn(usize) -> u32, skip: &HashSet<u32>) -> Instrumented {
    let mut by_site: Vec<Vec<usize>> = vec![Vec::new(); analysis.sites.len()];
    let mut by_entry: Vec<Vec<usize>> = vec![Vec::new(); analysis.sites.len()];
    for (i, m) in analysis.mutations.iter().enumerate() {
        if !skip.contains(&number(i)) {
            by_site[m.site].push(i);
            if let Some(entry) = m.entry {
                by_entry[entry].push(i);
            }
        }
    }

    let sites: Vec<usize> = (0..analysis.sites.len()).filter(|&s| !by_site[s].is_empty() || !by_entry[s].is_empty()).collect();
    let mut writer = Writer { analysis, number, by_site, by_entry, out: String::new(), copied: Vec::new(), placed: Vec::new() };
    if !sites.is_empty() {
        writer.out.push_str(analysis.language.prelude());
    }

    writer.range(0, analysis.source.len(), &sites);
    let Writer { out, copied, mut placed, .. } = writer;
    for p in &mut placed {
        p.member = (written_at(&copied, p.member.0, false), written_at(&copied, p.member.1, true));
    }

    Instrumented { code: out, placed }
}

/// Where the source offset `at` was written. The text between two copied pieces belongs to a mutant.
fn written_at(copied: &[(usize, usize, usize)], at: usize, is_end: bool) -> usize {
    let after = copied.partition_point(|(start, _, _)| if is_end { *start < at } else { *start <= at });
    match after.checked_sub(1).map(|i| copied[i]) {
        Some((start, written, length)) => written + (at - start).min(length),
        None => 0,
    }
}

struct Writer<'a> {
    analysis: &'a Analysis,
    number: &'a dyn Fn(usize) -> u32,
    by_site: Vec<Vec<usize>>,
    /// The mutants of constant expressions, by the function that reaches them.
    by_entry: Vec<Vec<usize>>,
    out: String,
    /// The original text that was copied: (source offset, output offset, length).
    copied: Vec<(usize, usize, usize)>,
    placed: Vec<Placed>,
}

impl Writer<'_> {
    fn copy(&mut self, start: usize, end: usize) {
        self.copied.push((start, self.out.len(), end - start));
        self.out.push_str(&self.analysis.source[start..end]);
    }

    /// Writes `source[start..end]` with the given sites (outer first, all inside the range) in place.
    fn range(&mut self, start: usize, end: usize, sites: &[usize]) {
        let mut at = start;
        let mut i = 0;
        while i < sites.len() {
            let site = &self.analysis.sites[sites[i]];
            let mut next = i + 1;
            while next < sites.len() && self.analysis.sites[sites[next]].start < site.end {
                next += 1;
            }

            self.copy(at, site.start);
            self.site(sites[i], &sites[i + 1..next]);
            at = site.end;
            i = next;
        }

        self.copy(at, end);
    }

    /// Writes text that is `mutation`'s own.
    fn mutant(&mut self, mutation: usize, text: String) {
        let start = self.out.len();
        self.out.push_str(&text);
        let member = self.analysis.sites[self.analysis.mutations[mutation].site].member;
        self.placed.push(Placed { id: (self.number)(mutation), code: (start, self.out.len()), site: (0, 0), member });
    }

    fn site(&mut self, s: usize, children: &[usize]) {
        let site = &self.analysis.sites[s];
        let mutants = self.by_site[s].clone();
        let switch = self.analysis.language.switch();
        let first_placed = self.placed.len();
        let start = self.out.len();
        let on = |number: &dyn Fn(usize) -> u32, m: usize| format!("{switch}({})", number(m));
        let code = |m: usize| self.analysis.mutations[m].code.clone();
        match site.kind {
            SiteKind::Expr | SiteKind::Unused => {
                self.out.push_str(if site.kind == SiteKind::Unused { "mutatenet.Switch.use(" } else { "(" });
                for (n, &m) in mutants.iter().enumerate() {
                    let open = if n == 0 { "" } else { "(" };
                    let text = format!("{open}{} ? ({}) : ", on(self.number, m), code(m));
                    self.mutant(m, text);
                }

                self.out.push('(');
                let own = self.placed.len();
                self.range(site.start, site.end, children);
                self.out.push_str(&")".repeat(mutants.len() + 1));
                self.close(first_placed, own, start);
            }
            SiteKind::Constant => {
                self.out.push('(');
                for &m in &mutants {
                    let text = format!("\\MutateNetMutant{}::ON ? ({}) : (", (self.number)(m), code(m));
                    self.mutant(m, text);
                }

                let own = self.placed.len();
                self.range(site.start, site.end, children);
                self.out.push_str(&")".repeat(mutants.len() + 1));
                self.close(first_placed, own, start);
            }
            SiteKind::Enter => {
                self.out.push_str("{ ");
                for m in self.by_entry[s].clone() {
                    self.out.push_str(&format!("{}; ", on(self.number, m)));
                }

                for &m in &mutants {
                    let text = format!("if ({}) {{ {} }} ", on(self.number, m), code(m));
                    self.mutant(m, text);
                }

                let own = self.placed.len();
                self.range(site.start + 1, site.end, children);
                self.close(first_placed, own, start);
            }
            SiteKind::EnterArrow => {
                let reached: Vec<String> = self.by_entry[s].iter().map(|&m| on(self.number, m)).collect();
                self.out.push_str(&format!("(({}) && false ? null : (", reached.join(" || ")));
                self.range(site.start, site.end, children);
                self.out.push_str("))");
            }
            SiteKind::Negate => {
                self.out.push('(');
                for &m in &mutants {
                    let text = format!("{} == !", on(self.number, m));
                    self.mutant(m, text);
                }

                self.out.push('(');
                let own = self.placed.len();
                self.range(site.start, site.end, children);
                self.out.push_str("))");
                self.close(first_placed, own, start);
            }
            SiteKind::Stmt | SiteKind::Return => {
                self.out.push_str("{ ");
                for (n, &m) in mutants.iter().enumerate() {
                    let chain = if n > 0 && site.kind == SiteKind::Stmt { "else " } else { "" };
                    let text = format!("{chain}if ({}) {{ {} }} ", on(self.number, m), code(m));
                    self.mutant(m, text);
                }

                self.out.push_str(if site.kind == SiteKind::Stmt { "else { " } else { "" });
                let own = self.placed.len();
                self.range(site.start, site.end, children);
                self.out.push_str(if site.kind == SiteKind::Stmt { " } }" } else { " }" });
                self.close(first_placed, own, start);
            }
        }
    }

    /// Gives the mutants placed at `from..to` their site, which ends here.
    fn close(&mut self, from: usize, to: usize, start: usize) {
        let end = self.out.len();
        for p in &mut self.placed[from..to] {
            p.site = (start, end);
        }
    }
}
