//! The languages the engine knows, and what differs between them outside the syntax tree.

use tree_sitter::Language as Grammar;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Language {
    Java,
    C,
    Cpp,
    Php,
}

/// What every instrumented C and C++ file starts with: the switch, whose state and slow path are in the runtime
/// that mutate.net links into each target. In C++ the switch is constexpr, so mutated constexpr functions still
/// work in constant expressions (no mutant is active there).
pub const C_PRELUDE: &str = "\
#ifndef MUTATE_NET_SWITCH
#define MUTATE_NET_SWITCH
#ifdef __cplusplus
extern \"C\" { extern int mutate_net_active; int mutate_net_on(int id); }
#if __cplusplus >= 201402L || (defined(_MSVC_LANG) && _MSVC_LANG >= 201402L)
constexpr bool mutate_net_is(int id) { return __builtin_is_constant_evaluated() ? false : (mutate_net_active != 0 && mutate_net_on(id) != 0); }
#else
inline bool mutate_net_is(int id) { return mutate_net_active != 0 && mutate_net_on(id) != 0; }
#endif
#else
extern int mutate_net_active;
int mutate_net_on(int id);
#define mutate_net_is(id) (mutate_net_active != 0 && mutate_net_on(id) != 0)
#endif
#endif
";

impl Language {
    pub fn parse(name: &str) -> Option<Self> {
        match name {
            "java" => Some(Self::Java),
            "c" => Some(Self::C),
            "cpp" => Some(Self::Cpp),
            "php" => Some(Self::Php),
            _ => None,
        }
    }

    /// The language of one file of a project: a C++ project can hold C files.
    pub fn of_file(self, path: &str) -> Self {
        if self == Self::Cpp && path.ends_with(".c") { Self::C } else { self }
    }

    pub fn grammar(self) -> Grammar {
        match self {
            Self::Java => tree_sitter_java::LANGUAGE.into(),
            Self::C => tree_sitter_c::LANGUAGE.into(),
            Self::Cpp => tree_sitter_cpp::LANGUAGE.into(),
            Self::Php => tree_sitter_php::LANGUAGE_PHP.into(),
        }
    }

    pub fn is_c_family(self) -> bool {
        matches!(self, Self::C | Self::Cpp)
    }

    /// The switch's name; `switch(id)` is true while mutant `id` is active.
    pub fn switch(self) -> &'static str {
        match self {
            Self::Java => "mutatenet.Switch.on",
            Self::C | Self::Cpp => "mutate_net_is",
            Self::Php => "\\mutate_net_on",
        }
    }

    pub fn prelude(self) -> &'static str {
        if self.is_c_family() { C_PRELUDE } else { "" }
    }

    pub fn extensions(self) -> &'static [&'static str] {
        match self {
            Self::Java => &["java"],
            Self::C => &["c", "h"],
            Self::Cpp => &["c", "cc", "cpp", "cxx", "c++", "h", "hh", "hpp", "hxx", "h++"],
            Self::Php => &["php"],
        }
    }

    /// Globs of files that are never the project's own production code.
    pub fn default_exclude(self) -> &'static [&'static str] {
        match self {
            Self::Java => &["**/src/test/**", "**/module-info.java", "**/package-info.java", "**/target/**", "**/build/**"],
            Self::C | Self::Cpp => &[
                "**/test/**",
                "**/tests/**",
                "**/testing/**",
                "**/*_test.*",
                "**/*_tests.*",
                "**/*_unittest.*",
                "**/test_*.*",
                "**/*Test.*",
                "**/*Tests.*",
                "**/third_party/**",
                "**/thirdparty/**",
                "**/3rdparty/**",
                "**/external/**",
                "**/extern/**",
                "**/vendor/**",
                "**/_deps/**",
                "**/build/**",
                "**/cmake-build-*/**",
                "**/CMakeFiles/**",
                "**/examples/**",
                "**/benchmark/**",
                "**/benchmarks/**",
            ],
            Self::Php => &[
                "vendor/**",
                "**/tests/**",
                "**/test/**",
                "**/Tests/**",
                "**/*Test.php",
                "**/*TestCase.php",
                "**/*.blade.php",
                "var/**",
                "**/node_modules/**",
            ],
        }
    }
}
