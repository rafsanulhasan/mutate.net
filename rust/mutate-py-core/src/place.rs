//! Writes the instrumented code of a file: every mutant in place behind `__mutate__(id)`, and where each
//! mutant's code sits in the output, so a syntax error there can be blamed on it.

use std::collections::HashSet;

use crate::analyze::{Analysis, ID, SWITCH, SiteKind};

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
pub fn place(
    analysis: &Analysis,
    number: &dyn Fn(usize) -> u32,
    skip: &HashSet<u32>,
) -> Instrumented {
    let mut order: Vec<usize> = (0..analysis.sites.len()).collect();
    // Outer sites first; a guard's removal wraps the guard's own mutants.
    order.sort_by_key(|&s| {
        let site = &analysis.sites[s];
        (
            site.start,
            std::cmp::Reverse(site.end),
            site.kind != SiteKind::GuardRemoval,
        )
    });
    let mut by_site: Vec<Vec<usize>> = vec![Vec::new(); analysis.sites.len()];
    for (i, m) in analysis.mutations.iter().enumerate() {
        if !skip.contains(&number(i)) {
            by_site[m.site].push(i);
        }
    }

    let mut writer = Writer {
        analysis,
        number,
        by_site: &by_site,
        out: String::new(),
        placed: Vec::new(),
    };
    writer.range(0, analysis.source.len(), &order);
    Instrumented {
        code: writer.out,
        placed: writer.placed,
    }
}

struct Writer<'a> {
    analysis: &'a Analysis,
    number: &'a dyn Fn(usize) -> u32,
    by_site: &'a [Vec<usize>],
    out: String,
    placed: Vec<Placed>,
}

fn zero(kind: SiteKind) -> bool {
    matches!(
        kind,
        SiteKind::Insert | SiteKind::Import | SiteKind::CaseCopy
    )
}

impl Writer<'_> {
    fn contains(&self, outer: usize, inner: usize) -> bool {
        let (o, i) = (&self.analysis.sites[outer], &self.analysis.sites[inner]);
        !zero(o.kind)
            && i.start >= o.start
            && i.end <= o.end
            && !(zero(i.kind) && (i.start == o.start || i.end == o.end))
    }

    /// Writes `source[start..end]` with the given sites (sorted, all inside the range) in place.
    fn range(&mut self, start: usize, end: usize, sites: &[usize]) {
        let source = &self.analysis.source;
        let mut at = start;
        let mut i = 0;
        while i < sites.len() {
            let s = sites[i];
            let mut j = i + 1;
            while j < sites.len() && self.contains(s, sites[j]) {
                j += 1;
            }

            let site = &self.analysis.sites[s];
            if site.start < at {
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

    /// The ids that turn a case off: its removal, and the mutants of its pattern (their copy runs instead).
    fn off_ids(&self, s: usize) -> Vec<u32> {
        let site = &self.analysis.sites[s];
        let linked = site.linked.map_or(&[][..], |c| &self.by_site[c][..]);
        self.by_site[s]
            .iter()
            .chain(linked)
            .map(|&m| (self.number)(m))
            .collect()
    }

    fn site(&mut self, s: usize, children: &[usize]) {
        let site = &self.analysis.sites[s];
        let mutants = &self.by_site[s];
        match site.kind {
            SiteKind::Import => self.out.push_str(&site.indent),
            SiteKind::CaseCopy => {
                for &m in mutants {
                    let id = (self.number)(m);
                    let start = self.out.len();
                    self.out
                        .push_str(&self.analysis.mutations[m].code.replace(ID, &id.to_string()));
                    self.placed.push(Placed {
                        id,
                        start,
                        end: self.out.len(),
                    });
                    self.out.push('\n');
                    self.out.push_str(&site.indent);
                }
            }
            SiteKind::Insert => {
                let ids = self.off_ids(s);
                if !ids.is_empty() {
                    let start = self.out.len();
                    let conditions: Vec<String> =
                        ids.iter().map(|id| format!("not {SWITCH}({id})")).collect();
                    self.out
                        .push_str(&format!(" if {}", conditions.join(" and ")));
                    for &m in mutants {
                        self.placed.push(Placed {
                            id: (self.number)(m),
                            start,
                            end: self.out.len(),
                        });
                    }
                }
            }
            SiteKind::GuardRemoval => {
                let ids = self.off_ids(s);
                if ids.is_empty() {
                    self.range(site.start, site.end, children);
                    return;
                }

                let start = self.out.len();
                for id in ids {
                    self.out.push_str(&format!("(not {SWITCH}({id})) and "));
                }

                self.out.push('(');
                for &m in mutants {
                    self.placed.push(Placed {
                        id: (self.number)(m),
                        start,
                        end: self.out.len(),
                    });
                }

                self.range(site.start, site.end, children);
                self.out.push(')');
            }
            SiteKind::Expr => {
                if mutants.is_empty() {
                    self.range(site.start, site.end, children);
                    return;
                }

                self.out.push('(');
                for &m in mutants {
                    let id = (self.number)(m);
                    let start = self.out.len();
                    self.out.push_str(&format!(
                        "({}) if {SWITCH}({id}) else ",
                        self.analysis.mutations[m].code
                    ));
                    self.placed.push(Placed {
                        id,
                        start,
                        end: self.out.len(),
                    });
                }

                self.out.push('(');
                self.range(site.start, site.end, children);
                self.out.push_str("))");
            }
            SiteKind::Stmt => {
                if mutants.is_empty() {
                    self.range(site.start, site.end, children);
                    return;
                }

                let indent = site.indent.clone();
                let inner = format!(
                    "{indent}{}",
                    if indent.contains('\t') { "\t" } else { "    " }
                );
                for (n, &m) in mutants.iter().enumerate() {
                    let id = (self.number)(m);
                    if n > 0 {
                        self.out.push('\n');
                        self.out.push_str(&indent);
                    }

                    let start = self.out.len();
                    let keyword = if n == 0 { "if" } else { "elif" };
                    self.out.push_str(&format!(
                        "{keyword} {SWITCH}({id}):\n{inner}{}",
                        self.analysis.mutations[m].code
                    ));
                    self.placed.push(Placed {
                        id,
                        start,
                        end: self.out.len(),
                    });
                }

                self.out.push_str(&format!("\n{indent}else:\n{inner}"));
                self.range(site.start, site.end, children);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::analyze::analyze;

    fn instrumented(source: &str, skip: &[u32]) -> String {
        let analysis = analyze(source, "m.py", &|id| !id.starts_with("number")).unwrap();
        place(
            &analysis,
            &|i| i as u32 + 1,
            &skip.iter().copied().collect(),
        )
        .code
    }

    #[test]
    fn nests_mutants() {
        let code = instrumented("def f(a, b):\n    return a + b > c\n", &[1]);
        assert_eq!(
            code,
            "from __mutate_runtime__ import __mutate__\ndef f(a, b):\n    return ((a + b <= c) if __mutate__(2) else (((a - b) if __mutate__(3) else (a + b)) > c))\n"
        );
    }

    #[test]
    fn writes_statement_blocks() {
        let code = instrumented(
            "\"\"\"Doc.\"\"\"\ndef f(n):\n    n += 1  # add\n    return n\n",
            &[2],
        );
        assert_eq!(
            code,
            "\"\"\"Doc.\"\"\"; from __mutate_runtime__ import __mutate__\ndef f(n):\n    if __mutate__(1):\n        n -= 1\n    else:\n        n += 1  # add\n    return n\n"
        );
    }

    #[test]
    fn copies_cases_with_mutated_patterns() {
        let analysis = analyze("def f(x):\n    match x:\n        case 0:\n            return 1\n        case _:\n            return 2\n", "m.py", &|_| true).unwrap();
        let code = place(&analysis, &|i| i as u32 + 1, &HashSet::new()).code;
        assert_eq!(
            code,
            "from __mutate_runtime__ import __mutate__\ndef f(x):\n    match x:\n        case 1 if __mutate__(2):\n            return 1\n        case 0 if not __mutate__(1) and not __mutate__(2):\n            return ((2) if __mutate__(3) else (1))\n        case _ if not __mutate__(4):\n            return ((3) if __mutate__(5) else (2))\n"
        );
    }

    #[test]
    fn removes_cases() {
        let code = instrumented(
            "def f(x):\n    match x:\n        case 1 if x:\n            return\n        case _:\n            return\n",
            &[],
        );
        assert_eq!(
            code,
            "from __mutate_runtime__ import __mutate__\ndef f(x):\n    match x:\n        case 1 if (not __mutate__(1)) and (x):\n            return\n        case _ if not __mutate__(2):\n            return\n"
        );
    }
}
