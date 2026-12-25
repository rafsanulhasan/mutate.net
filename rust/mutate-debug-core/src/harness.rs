//! How a compiled program runs its tests.

use serde::{Deserialize, Serialize};

#[derive(Clone, Copy, PartialEq, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum Harness {
    /// Rust's libtest.
    LibTest,
    GoogleTest,
    /// Go's testing package.
    Go,
    /// Any other program: one test, which passes when the program exits with 0.
    Program,
}

impl Harness {
    /// Tells the harness from the names of the program's functions, demangled or not.
    pub fn detect<'a>(functions: impl Iterator<Item = &'a str>) -> Self {
        let mut found = Harness::Program;
        for name in functions {
            if name.contains("test_main") && (name.contains("4test") || name.contains("test::")) {
                return Harness::LibTest;
            }

            if name.contains("testing.(*M).Run") {
                return Harness::Go;
            }

            if name.contains("7testing8UnitTest3RunEv") || name.contains("?Run@UnitTest@testing@@") || name == "testing::UnitTest::Run" {
                found = Harness::GoogleTest;
            }
        }

        found
    }

    /// The arguments that make the program list its tests; none when it has no list.
    pub fn list_arguments(self) -> Option<&'static [&'static str]> {
        match self {
            Harness::LibTest => Some(&["--list", "--format", "terse"]),
            Harness::GoogleTest => Some(&["--gtest_list_tests"]),
            Harness::Go => Some(&["-test.list=."]),
            Harness::Program => None,
        }
    }

    /// The names in the program's list of tests.
    pub fn listed(self, output: &str) -> Vec<String> {
        match self {
            Harness::LibTest => output.lines().filter_map(|line| line.strip_suffix(": test")).map(str::to_string).collect(),
            Harness::Go => {
                let kinds = ["Test", "Example", "Fuzz"];
                output.lines().filter(|line| kinds.iter().any(|k| line.starts_with(k))).map(str::to_string).collect()
            }
            Harness::GoogleTest => {
                // Suite.
                //   Case  # GetParam() = 1
                let mut suite = "";
                let mut tests = Vec::new();
                for line in output.lines() {
                    let name = line.split('#').next().unwrap_or("").trim_end();
                    if let Some(case) = name.strip_prefix("  ") {
                        if !suite.is_empty() && !suite.contains("DISABLED_") && !case.contains("DISABLED_") {
                            tests.push(format!("{suite}{case}"));
                        }
                    } else {
                        suite = if name.ends_with('.') { name } else { "" };
                    }
                }

                tests
            }
            Harness::Program => vec!["main".to_string()],
        }
    }

    /// The arguments that run one test.
    pub fn test_arguments(self, test: &str) -> Vec<String> {
        match self {
            Harness::LibTest => vec!["--exact".into(), test.into(), "--test-threads=1".into()],
            Harness::GoogleTest => vec![format!("--gtest_filter={test}")],
            Harness::Go => vec![format!("-test.run=^{test}$")],
            Harness::Program => Vec::new(),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn lists_of_tests_are_read() {
        let google = "Running main() from gtest_main.cc\nMath.\n  Adds\n  DISABLED_Slow\nAll/Param.\n  Works/0  # GetParam() = 1\nDISABLED_Old.\n  Case\n";
        assert_eq!(Harness::GoogleTest.listed(google), ["Math.Adds", "All/Param.Works/0"]);
        assert_eq!(Harness::LibTest.listed("tests::a: test\nbench: benchmark\n"), ["tests::a"]);
        assert_eq!(Harness::Go.listed("TestAdd\nBenchmarkAdd\nok  \tcalc\t0.001s\n"), ["TestAdd"]);
    }

    #[test]
    fn a_harness_is_known_by_its_functions() {
        let detect = |names: &[&str]| Harness::detect(names.iter().copied());
        assert_eq!(detect(&["main", "test::test_main_static"]), Harness::LibTest);
        assert_eq!(detect(&["_ZN4test16test_main_static17h0123E"]), Harness::LibTest);
        assert_eq!(detect(&["testing.(*M).Run"]), Harness::Go);
        assert_eq!(detect(&["_ZN7testing8UnitTest3RunEv", "main"]), Harness::GoogleTest);
        assert_eq!(detect(&["?Run@UnitTest@testing@@QEAAHXZ"]), Harness::GoogleTest);
        assert_eq!(detect(&["main", "test_main"]), Harness::Program);
    }
}
