//! The mutators for machine code. Every change keeps the instruction's length, so nothing in the program has to move:
//! that is why `*` becomes `+` (x64 has no division that fits), and why some operators have no mutant.

/// Every mutator id with a one-line description.
pub const CATALOG: &[(&str, &str)] = &[
    ("native.arith.add-to-sub", "+ to -"),
    ("native.arith.sub-to-add", "- to +"),
    ("native.arith.mul-to-add", "* to +, for whole numbers"),
    ("native.arith.mul-to-div", "* to /, for floating-point numbers"),
    ("native.arith.div-to-mul", "/ to *"),
    ("native.bitwise.and-to-or", "& to |"),
    ("native.bitwise.or-to-and", "| to &"),
    ("native.bitwise.xor-to-and", "^ to &"),
    ("native.bitwise.shl-to-shr", "<< to >>"),
    ("native.bitwise.shr-to-shl", ">> to <<"),
    ("native.compare.eq-to-ne", "== to !="),
    ("native.compare.ne-to-eq", "!= to =="),
    ("native.compare.lt-to-le", "< to <= (the comparison's boundary)"),
    ("native.compare.lt-to-ge", "< to >= (the comparison negated)"),
    ("native.compare.le-to-lt", "<= to < (the comparison's boundary)"),
    ("native.compare.le-to-gt", "<= to > (the comparison negated)"),
    ("native.compare.gt-to-ge", "> to >= (the comparison's boundary)"),
    ("native.compare.gt-to-le", "> to <= (the comparison negated)"),
    ("native.compare.ge-to-gt", ">= to > (the comparison's boundary)"),
    ("native.compare.ge-to-lt", ">= to < (the comparison negated)"),
    ("native.unary.negate-removal", "-x to x, for whole numbers"),
    ("native.unary.not-removal", "!x to x"),
    ("native.boolean.true-to-false", "true to false"),
    ("native.boolean.false-to-true", "false to true"),
    ("native.number.increment", "a whole number constant n to n + 1"),
    ("native.call.remove-void", "remove a call of a function in the project that returns nothing"),
];
