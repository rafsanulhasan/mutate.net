//! Reads Arm64 instructions as the operators they can have been compiled from, and changes them in place. Every
//! instruction is one word, so there is always room; what cannot change is an instruction that does two things at once,
//! such as `madd` for a * b + c.

use yaxpeax_arch::{Decoder, U8Reader};
use yaxpeax_arm::armv8::a64::InstDecoder;

use crate::insn::{Class, Compared, Flow, Insn, Order, Raw, Use};

const NOP: u32 = 0xD503_201F;
/// The register number of the zero register, and in some places of the stack pointer.
const ZERO: u32 = 31;

fn bits(word: u32, from: u32, count: u32) -> u32 {
    word >> from & ((1 << count) - 1)
}

fn rd(word: u32) -> u32 {
    bits(word, 0, 5)
}

fn rn(word: u32) -> u32 {
    bits(word, 5, 5)
}

fn rm(word: u32) -> u32 {
    bits(word, 16, 5)
}

fn is_wide(word: u32) -> bool {
    word >> 31 == 1
}

/// The kinds of instructions that matter here.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Op {
    /// add, sub, adds, subs with a constant, a register, and a register that is extended first.
    AddImmediate,
    AddRegister,
    AddExtended,
    FloatAdd,
    /// madd and msub, which mul is one of.
    MultiplyAdd,
    FloatMultiply,
    Divide,
    FloatDivide,
    LogicalImmediate,
    LogicalRegister,
    /// ubfm and sbfm: shifts by a constant, and parts of a value.
    Bitfield,
    ShiftRegister,
    MoveWide,
    /// b.cond
    Branch,
    CompareAndBranch,
    TestAndBranch,
    /// csel, csinc, csinv, csneg.
    Select,
    FloatSelect,
    ConditionalCompare,
    FloatConditionalCompare,
    FloatCompare,
    Call,
    /// A load or store; the base register is in the usual place.
    Memory,
    OtherBranch,
    Other,
}

fn op(word: u32) -> Op {
    let scalar_float = bits(word, 24, 8) == 0x1E && bits(word, 21, 1) == 1 && bits(word, 22, 2) != 2;
    if bits(word, 23, 6) == 0b100010 {
        Op::AddImmediate
    } else if bits(word, 24, 5) == 0b01011 && bits(word, 21, 1) == 0 && bits(word, 22, 2) != 3 {
        Op::AddRegister
    } else if bits(word, 21, 8) == 0b01011001 {
        Op::AddExtended
    } else if bits(word, 21, 10) == 0b00_1101_1000 {
        Op::MultiplyAdd
    } else if bits(word, 21, 10) == 0b00_11010110 && bits(word, 11, 5) == 0b00001 {
        Op::Divide
    } else if bits(word, 21, 10) == 0b00_11010110 && bits(word, 12, 4) == 0b0010 && bits(word, 10, 2) != 3 {
        Op::ShiftRegister
    } else if bits(word, 23, 6) == 0b100100 {
        Op::LogicalImmediate
    } else if bits(word, 24, 5) == 0b01010 {
        Op::LogicalRegister
    } else if bits(word, 23, 6) == 0b100110 && bits(word, 29, 2) != 1 {
        Op::Bitfield
    } else if bits(word, 23, 6) == 0b100101 {
        Op::MoveWide
    } else if bits(word, 24, 8) == 0b01010100 && bits(word, 4, 1) == 0 {
        Op::Branch
    } else if bits(word, 25, 6) == 0b011010 {
        Op::CompareAndBranch
    } else if bits(word, 25, 6) == 0b011011 {
        Op::TestAndBranch
    } else if bits(word, 21, 8) == 0b11010100 && bits(word, 29, 1) == 0 && bits(word, 11, 1) == 0 {
        Op::Select
    } else if bits(word, 21, 8) == 0b11010010 && bits(word, 29, 1) == 1 && bits(word, 10, 1) == 0 && bits(word, 4, 1) == 0 {
        Op::ConditionalCompare
    } else if scalar_float && bits(word, 10, 2) == 0b10 {
        match bits(word, 12, 4) {
            0b0000 => Op::FloatMultiply,
            0b0001 => Op::FloatDivide,
            0b0010 | 0b0011 => Op::FloatAdd,
            _ => Op::Other,
        }
    } else if scalar_float && bits(word, 10, 2) == 0b11 {
        Op::FloatSelect
    } else if scalar_float && bits(word, 10, 2) == 0b01 {
        Op::FloatConditionalCompare
    } else if scalar_float && bits(word, 10, 6) == 0b001000 {
        Op::FloatCompare
    } else if bits(word, 26, 6) == 0b100101 {
        Op::Call
    } else if bits(word, 26, 3) == 0b101 {
        Op::OtherBranch
    } else if bits(word, 27, 1) == 1 && bits(word, 25, 1) == 0 {
        Op::Memory
    } else {
        Op::Other
    }
}

pub fn decode(address: u64, bytes: &[u8]) -> Vec<Insn> {
    let words: Vec<u32> = bytes.as_chunks::<4>().0.iter().map(|b| u32::from_le_bytes(*b)).collect();
    words
        .iter()
        .enumerate()
        .map(|(i, &word)| {
            let address = address + i as u64 * 4;
            // A constant of more than 16 bits is made in parts, which cannot change as one.
            let is_part = op(word) == Op::MoveWide
                && (bits(word, 29, 2) == 3
                    || words.get(i + 1).is_some_and(|n| op(*n) == Op::MoveWide && bits(*n, 29, 2) == 3 && rd(*n) == rd(word)));
            let immediate = if is_part { None } else { immediate(word) };
            Insn {
                address,
                bytes: word.to_le_bytes().to_vec(),
                raw: Raw::Arm64(word),
                classes: classes(word, address, immediate),
                is_address: is_address(&words, i),
                compares: condition(word).and_then(|_| compares(&words, i)),
                subtracts: matches!(op(word), Op::AddRegister | Op::AddExtended) && bits(word, 30, 1) == 1,
                step: if op(word) == Op::AddImmediate { Some(add_immediate(word)) } else { None },
                immediate,
                uses: uses(word),
                tests_bool: op(word) == Op::TestAndBranch && tested_bit(word) == 0
                    || op(word) == Op::LogicalImmediate && bits(word, 29, 2) == 3 && rd(word) == ZERO && immediate == Some(1),
                inverts: op(word) == Op::LogicalImmediate && bits(word, 29, 2) == 2 && immediate == Some(1),
                flow: flow(word, address),
            }
        })
        .collect()
}

/// Whether adds, subs or ands only compare: their result goes nowhere.
fn only_compares(word: u32) -> bool {
    let sets_flags = match op(word) {
        Op::AddImmediate | Op::AddRegister | Op::AddExtended => bits(word, 29, 1) == 1,
        Op::LogicalImmediate | Op::LogicalRegister => bits(word, 29, 2) == 3,
        _ => false,
    };
    sets_flags && rd(word) == ZERO
}

fn classes(word: u32, address: u64, immediate: Option<i64>) -> Vec<Class> {
    let mut found = Vec::new();
    match op(word) {
        _ if only_compares(word) => {}
        // Adding 0 copies the stack pointer.
        Op::AddImmediate if add_immediate(word) != 0 => found.push(Class::Additive),
        Op::AddRegister if bits(word, 30, 1) == 1 && rn(word) == ZERO => found.push(Class::Negate),
        Op::AddRegister | Op::AddExtended => {
            found.push(Class::Additive);
            if op(word) == Op::AddRegister && bits(word, 10, 6) != 0 {
                found.push(if bits(word, 22, 2) == 0 { Class::ShiftLeft } else { Class::ShiftRight });
            }
        }
        Op::FloatAdd => found.push(Class::Additive),
        Op::MultiplyAdd => {
            found.push(Class::Multiply);
            if bits(word, 10, 5) != ZERO {
                found.push(Class::Additive);
            }
        }
        Op::FloatMultiply => found.push(Class::Multiply),
        Op::Divide | Op::FloatDivide => found.push(Class::Divide),
        // orr with the zero register is mov, and orn is ~x.
        Op::LogicalImmediate | Op::LogicalRegister if rn(word) == ZERO => {}
        Op::LogicalImmediate | Op::LogicalRegister => {
            found.push(match bits(word, 29, 2) {
                0 | 3 => Class::BitAnd,
                1 => Class::BitOr,
                _ => Class::BitXor,
            });
            if op(word) == Op::LogicalRegister && bits(word, 10, 6) != 0 {
                found.push(if bits(word, 22, 2) == 0 { Class::ShiftLeft } else { Class::ShiftRight });
            }
        }
        Op::Bitfield => match shift(word) {
            Shift::Left(_) => found.push(Class::ShiftLeft),
            Shift::Right(_) => found.push(Class::ShiftRight),
            Shift::LeftPart => found.push(Class::ShiftLeft),
            Shift::RightPart => found.extend([Class::ShiftRight, Class::BitAnd]),
            Shift::Extend => {}
        },
        Op::ShiftRegister => found.push(if bits(word, 10, 2) == 0 { Class::ShiftLeft } else { Class::ShiftRight }),
        Op::CompareAndBranch => found.push(Class::Equality),
        // The highest bit is the sign.
        Op::TestAndBranch => found.push(if matches!(tested_bit(word), 31 | 63) { Class::Relational } else { Class::Equality }),
        Op::Call => {
            let distance = ((bits(word, 0, 26) << 6) as i32 >> 4) as i64;
            found.push(Class::Call(address.wrapping_add_signed(distance)));
        }
        _ => {}
    }

    match condition(word) {
        Some(0 | 1) => found.push(Class::Equality),
        Some(2..=5 | 8..=13) => found.push(Class::Relational),
        _ => {}
    }

    // A 0 can also be stored or copied from the zero register, which holds no constant that could change.
    let clears =
        op(word) == Op::LogicalRegister && bits(word, 29, 2) == 1 && rn(word) == ZERO && rm(word) == ZERO && bits(word, 21, 1) == 0;
    let stores_zero =
        op(word) == Op::Memory && bits(word, 26, 1) == 0 && bits(word, 28, 2) == 3 && bits(word, 22, 2) == 0 && rd(word) == ZERO;
    if let Some(value) = immediate {
        found.push(Class::Integer(value));
    } else if clears || stores_zero {
        found.push(Class::Integer(0));
    }

    found
}

fn uses(word: u32) -> Use {
    match op(word) {
        _ if only_compares(word) && bits(word, 24, 5) == 0b10001 => Use::Compares,
        Op::ConditionalCompare => Use::Compares,
        Op::MoveWide | Op::Memory => Use::Loads,
        Op::LogicalImmediate | Op::LogicalRegister if rn(word) == ZERO => Use::Loads,
        Op::LogicalImmediate if matches!(bits(word, 29, 2), 0 | 3) => Use::Masks,
        _ => Use::Other,
    }
}

fn tested_bit(word: u32) -> u32 {
    bits(word, 31, 1) << 5 | bits(word, 19, 5)
}

fn add_immediate(word: u32) -> i64 {
    (bits(word, 10, 12) as i64) << (12 * bits(word, 22, 1))
}

/// The constant an instruction holds, for those whose constant can be a number of the source.
fn immediate(word: u32) -> Option<i64> {
    let narrow = |value: u64| if is_wide(word) { value as i64 } else { value as i32 as i64 };
    match op(word) {
        // cmn compares with the negative.
        Op::AddImmediate if only_compares(word) && bits(word, 30, 1) == 0 => Some(-add_immediate(word)),
        Op::AddImmediate if add_immediate(word) != 0 || only_compares(word) => Some(add_immediate(word)),
        Op::ConditionalCompare if bits(word, 11, 1) == 1 => Some(if bits(word, 30, 1) == 1 { rm(word) as i64 } else { -(rm(word) as i64) }),
        Op::MoveWide => {
            let value = (bits(word, 5, 16) as u64) << (16 * bits(word, 21, 2));
            match bits(word, 29, 2) {
                0 => Some(narrow(!value)),
                2 => Some(narrow(value)),
                _ => None,
            }
        }
        Op::LogicalImmediate => bitmask(is_wide(word), bits(word, 22, 1), bits(word, 16, 6), bits(word, 10, 6)).map(narrow),
        _ => None,
    }
}

/// The constant of and, orr and eor: a run of ones, rotated, and repeated in equal parts of the register.
fn bitmask(wide: bool, n: u32, immr: u32, imms: u32) -> Option<u64> {
    if !wide && n == 1 {
        return None;
    }

    let length = 31u32.checked_sub((n << 6 | (!imms & 0x3F)).leading_zeros())?;
    let size = 1u32 << length;
    let ones = (imms & (size - 1)) + 1;
    let rotate = immr & (size - 1);
    if length == 0 || ones == size {
        return None;
    }

    let mask = if size == 64 { u64::MAX } else { (1 << size) - 1 };
    let run = (1u64 << ones) - 1;
    let part = if rotate == 0 { run } else { (run >> rotate | run << (size - rotate)) & mask };
    let mut value = 0;
    for at in (0..if wide { 64 } else { 32 }).step_by(size as usize) {
        value |= part << at;
    }

    Some(value)
}

/// The fields for a constant of and, orr and eor; there are few enough to try them all.
fn find_bitmask(wide: bool, value: u64) -> Option<u32> {
    let value = if wide { value } else { value & u32::MAX as u64 };
    let fields = (0..=wide as u32).flat_map(|n| (0..64).flat_map(move |r| (0..64).map(move |s| (n, r, s))));
    fields.into_iter().find(|&(n, r, s)| bitmask(wide, n, r, s) == Some(value)).map(|(n, r, s)| n << 22 | r << 16 | s << 10)
}

/// Writes a constant, when the instruction can hold it.
pub fn set_immediate(word: u32, value: i64) -> Option<u32> {
    match op(word) {
        Op::AddImmediate => {
            let compares = only_compares(word);
            if value < 0 && !compares {
                return None;
            }

            let size = value.unsigned_abs();
            let field = match size {
                0..=0xFFF => (size as u32) << 10,
                _ if size & 0xFFF == 0 && size >> 24 == 0 => 1 << 22 | (size as u32 >> 12) << 10,
                _ => return None,
            };
            // cmp and cmn differ in one bit; the others keep their operator.
            let subtracts = if compares { (value >= 0) as u32 } else { bits(word, 30, 1) };
            Some(word & !(1 << 30 | 0x1FFF << 10) | subtracts << 30 | field)
        }
        Op::ConditionalCompare if bits(word, 11, 1) == 1 && value.unsigned_abs() < 32 => {
            Some(word & !(1 << 30 | 31 << 16) | ((value >= 0) as u32) << 30 | (value.unsigned_abs() as u32) << 16)
        }
        Op::MoveWide => move_constant(is_wide(word), rd(word), value),
        Op::LogicalImmediate | Op::LogicalRegister if rn(word) == ZERO => move_constant(is_wide(word), rd(word), value),
        Op::LogicalImmediate => find_bitmask(is_wide(word), value as u64).map(|fields| word & !(0x1FFF << 10) | fields),
        _ => None,
    }
}

/// `mov rd, value` in one instruction.
fn move_constant(wide: bool, rd: u32, value: i64) -> Option<u32> {
    let base = (wide as u32) << 31 | 0b100101 << 23 | rd;
    let all = if wide { u64::MAX } else { u32::MAX as u64 };
    for (opc, value) in [(2, value as u64 & all), (0, !(value as u64) & all)] {
        for part in 0..if wide { 4 } else { 2 } {
            if value & !(0xFFFF << (16 * part)) == 0 {
                return Some(base | opc << 29 | part << 21 | ((value >> (16 * part)) as u32) << 5);
            }
        }
    }

    None
}

fn is_float(word: u32) -> bool {
    matches!(op(word), Op::FloatAdd | Op::FloatMultiply | Op::FloatDivide)
}

/// `+` and `-` swapped.
pub fn swap_additive(word: u32) -> Option<u32> {
    match op(word) {
        Op::FloatAdd => Some(word ^ 1 << 12),
        Op::AddImmediate | Op::AddRegister | Op::AddExtended => Some(word ^ 1 << 30),
        // a * b + c has no form that subtracts c.
        _ => None,
    }
}

pub fn change_multiply(word: u32) -> Option<(bool, u32)> {
    match op(word) {
        Op::FloatMultiply => Some((true, word ^ 1 << 12)),
        Op::MultiplyAdd if bits(word, 10, 5) == ZERO && bits(word, 15, 1) == 0 => {
            Some((false, word & 1 << 31 | 0x0B00_0000 | rm(word) << 16 | rn(word) << 5 | rd(word)))
        }
        _ => None,
    }
}

/// A division as a multiplication.
pub fn change_divide(word: u32) -> Option<u32> {
    if is_float(word) {
        return Some(word ^ 1 << 12);
    }

    Some(word & 1 << 31 | 0x1B00_0000 | rm(word) << 16 | ZERO << 10 | rn(word) << 5 | rd(word))
}

/// `&` as `|`, `|` as `&`, `^` as `&`.
pub fn change_bitwise(word: u32) -> Option<u32> {
    let logical = matches!(op(word), Op::LogicalImmediate | Op::LogicalRegister);
    let opc = match bits(word, 29, 2) {
        0 => 1,
        1 | 2 => 0,
        // Something reads the flags of ands, and orr sets none.
        _ => return None,
    };
    logical.then_some(word & !(3 << 29) | opc << 29)
}

enum Shift {
    Left(u32),
    Right(u32),
    /// A shift and a mask at once.
    LeftPart,
    RightPart,
    /// A conversion from a smaller number.
    Extend,
}

/// What a bitfield instruction is.
fn shift(word: u32) -> Shift {
    let last = if is_wide(word) { 63 } else { 31 };
    let (immr, imms) = (bits(word, 16, 6), bits(word, 10, 6));
    if imms == last {
        if immr == 0 { Shift::Extend } else { Shift::Right(immr) }
    } else if imms + 1 == immr && bits(word, 29, 2) == 2 {
        Shift::Left(last - imms)
    } else if immr == 0 {
        if matches!(imms, 7 | 15 | 31) { Shift::Extend } else { Shift::RightPart }
    } else if imms < immr {
        Shift::LeftPart
    } else {
        Shift::RightPart
    }
}

pub fn change_shift(word: u32) -> Option<u32> {
    let last = if is_wide(word) { 63 } else { 31 };
    let with = |immr: u32, imms: u32| Some(word & !(3 << 29 | 0xFFF << 10) | 2 << 29 | immr << 16 | imms << 10);
    match op(word) {
        Op::ShiftRegister => Some(if bits(word, 10, 2) == 0 { word | 1 << 10 } else { word & !(3 << 10) }),
        Op::Bitfield => match shift(word) {
            Shift::Left(by) => with(by, last),
            Shift::Right(by) => with(last + 1 - by, last - by),
            _ => None,
        },
        _ => None,
    }
}

/// `mov rd, rm`.
fn move_register(word: u32, from: u32) -> u32 {
    word & 1 << 31 | 0x2A00_03E0 | from << 16 | rd(word)
}

/// Without its effect: a call is not made, `-x` and `!x` are x.
pub fn remove(word: u32) -> Option<u32> {
    match op(word) {
        Op::Call => Some(NOP),
        Op::AddRegister if bits(word, 10, 6) == 0 && bits(word, 29, 1) == 0 => Some(move_register(word, rm(word))),
        Op::LogicalImmediate => Some(move_register(word, rn(word))),
        _ => None,
    }
}

/// Where the condition is, for instructions that read the flags.
fn condition_at(word: u32) -> Option<u32> {
    match op(word) {
        Op::Branch => Some(0),
        Op::Select | Op::FloatSelect | Op::ConditionalCompare | Op::FloatConditionalCompare => Some(12),
        _ => None,
    }
}

fn condition(word: u32) -> Option<u32> {
    condition_at(word).map(|at| bits(word, at, 4))
}

pub fn negate_condition(word: u32) -> Option<u32> {
    match op(word) {
        Op::CompareAndBranch | Op::TestAndBranch => Some(word ^ 1 << 24),
        _ => condition_at(word).map(|at| word ^ 1 << at),
    }
}

fn set_condition(word: u32, change: impl Fn(u32) -> Option<u32>) -> Option<u32> {
    let at = condition_at(word)?;
    Some(word & !(15 << at) | change(bits(word, at, 4))? << at)
}

/// hs and hi, lo and ls, ge and gt, lt and le. After a floating-point comparison `<` is mi and its opposite pl, which
/// become ls and hi.
pub fn move_boundary(word: u32) -> Option<u32> {
    set_condition(word, |c| {
        Some(match c {
            2 | 5 => 8,
            3 | 4 => 9,
            8 => 2,
            9 => 3,
            10 => 12,
            11 => 13,
            12 => 10,
            13 => 11,
            _ => return None,
        })
    })
}

/// mi and ge, ls and gt, lt and pl, le and hi: the first two pairs are false for NaN, the others are true for it.
pub fn reverse_float_order(word: u32) -> Option<u32> {
    set_condition(word, |c| {
        Some(match c {
            4 => 10,
            10 => 4,
            9 => 12,
            12 => 9,
            11 => 5,
            5 => 11,
            13 => 8,
            8 => 13,
            _ => return None,
        })
    })
}

pub fn sign_to_order(word: u32) -> Option<u32> {
    set_condition(word, |c| match c {
        4 => Some(13),
        5 => Some(12),
        _ => None,
    })
}

pub fn order(word: u32) -> Option<Order> {
    let condition = condition(word)?;
    Some(Order { is_sign: matches!(condition, 4 | 5), excludes_equal: matches!(condition, 2..=5 | 10 | 11) })
}

pub fn compared(word: u32) -> Compared {
    match immediate(word) {
        Some(0) if op(word) == Op::AddImmediate => Compared::Constant(0),
        Some(value) if matches!(op(word), Op::AddImmediate | Op::ConditionalCompare) && uses(word) == Use::Compares => {
            Compared::Constant(value)
        }
        _ if matches!(op(word), Op::LogicalImmediate | Op::LogicalRegister) => Compared::Zero,
        _ if matches!(op(word), Op::FloatCompare | Op::FloatConditionalCompare) => Compared::Float,
        _ => Compared::Value,
    }
}

fn flow(word: u32, address: u64) -> Flow {
    // Distances count instructions and have a sign.
    let to = |from: u32, count: u32| {
        let distance = (bits(word, from, count) << (32 - count)) as i32 >> (32 - count);
        Flow::Condition(address.wrapping_add_signed(distance as i64 * 4))
    };
    match op(word) {
        Op::Branch | Op::CompareAndBranch => to(5, 19),
        Op::TestAndBranch => to(5, 14),
        Op::Call | Op::OtherBranch => Flow::Other,
        _ => Flow::Next,
    }
}

/// The instruction before that set the flags.
fn compares(words: &[u32], i: usize) -> Option<usize> {
    for before in (0..i).rev().take(8) {
        let word = words[before];
        let sets = match op(word) {
            Op::AddImmediate | Op::AddRegister | Op::AddExtended => bits(word, 29, 1) == 1,
            Op::LogicalImmediate | Op::LogicalRegister => bits(word, 29, 2) == 3,
            Op::FloatCompare | Op::ConditionalCompare | Op::FloatConditionalCompare => true,
            Op::Call | Op::OtherBranch => return None,
            _ => false,
        };
        if sets {
            return Some(before);
        }
    }

    None
}

/// Whether the result is used as an address soon after, or is the stack or frame pointer.
fn is_address(words: &[u32], i: usize) -> bool {
    let word = words[i];
    let computes = matches!(
        op(word),
        Op::AddImmediate
            | Op::AddRegister
            | Op::AddExtended
            | Op::MultiplyAdd
            | Op::LogicalImmediate
            | Op::LogicalRegister
            | Op::Bitfield
            | Op::ShiftRegister
            | Op::MoveWide
    );
    if !computes || only_compares(word) {
        return false;
    }

    let mut result = rd(word);
    if op(word) == Op::AddImmediate && (matches!(result, 29 | 31) || matches!(rn(word), 29 | 31)) {
        return true;
    }

    // The second half of an address relative to the code: adrp x0, page; add x0, x0, offset.
    let is_page = |w: u32| bits(w, 24, 5) == 0b10000 && is_wide(w) && rd(w) == rn(word);
    if op(word) == Op::AddImmediate && words[i.saturating_sub(4)..i].iter().any(|w| is_page(*w)) {
        return true;
    }

    if !is_wide(word) || result == ZERO {
        return false;
    }

    for &next in words[i + 1..].iter().take(8) {
        match op(next) {
            Op::Memory => {
                // Bits 10 and 11 tell a register offset from the others.
                let by_register = bits(next, 28, 2) == 3 && bits(next, 24, 1) == 0 && bits(next, 21, 1) == 1 && bits(next, 10, 2) == 2;
                if rn(next) == result || by_register && rm(next) == result {
                    return true;
                }

                let loads = bits(next, 26, 1) == 0 && bits(next, 22, 1) == 1;
                if loads && rd(next) == result {
                    return false;
                }
            }
            Op::Branch | Op::CompareAndBranch | Op::TestAndBranch | Op::Call | Op::OtherBranch => return false,
            Op::LogicalRegister if rn(next) == ZERO && rm(next) == result && bits(next, 29, 2) == 1 && bits(next, 21, 3) == 0 => {
                result = rd(next)
            }
            Op::Other
            | Op::FloatAdd
            | Op::FloatMultiply
            | Op::FloatDivide
            | Op::FloatSelect
            | Op::FloatCompare
            | Op::FloatConditionalCompare => {}
            _ if rd(next) == result && !only_compares(next) => return false,
            _ => {}
        }
    }

    false
}

pub fn text(address: u64, bytes: &[u8]) -> String {
    let decoder = InstDecoder::default();
    let parts: Vec<String> = bytes
        .as_chunks::<4>()
        .0
        .iter()
        .enumerate()
        .filter(|(_, b)| u32::from_le_bytes(**b) != NOP)
        .map(|(i, b)| {
            let word = u32::from_le_bytes(*b);
            // Targets are clearer than distances.
            let target = |distance: i64| format!("{:#x}", (address + i as u64 * 4).wrapping_add_signed(distance));
            let shown = decoder.decode(&mut U8Reader::new(b)).map_or_else(|_| format!(".word {word:#010x}"), |i| i.to_string());
            let distance = match op(word) {
                Op::Branch | Op::CompareAndBranch => (bits(word, 5, 19) << 13) as i32 >> 11,
                Op::TestAndBranch => (bits(word, 5, 14) << 18) as i32 >> 16,
                _ => return shown,
            };
            match shown.rfind([' ', ',']) {
                Some(at) => format!("{} {}", &shown[..at + (shown.as_bytes()[at] == b',') as usize], target(distance as i64)),
                None => shown,
            }
        })
        .collect();
    if parts.is_empty() { "nothing".to_string() } else { parts.join("; ") }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn shown(word: u32) -> String {
        text(0x1000, &word.to_le_bytes())
    }

    fn becomes(word: u32, change: impl Fn(u32) -> Option<u32>) -> String {
        format!("{} -> {}", shown(word), change(word).map_or("-".to_string(), shown))
    }

    fn one(word: u32) -> Insn {
        decode(0x1000, &word.to_le_bytes()).remove(0)
    }

    fn all(words: &[u32]) -> Vec<Insn> {
        decode(0x1000, &words.iter().flat_map(|w| w.to_le_bytes()).collect::<Vec<_>>())
    }

    #[test]
    fn sums_and_differences_are_swapped() {
        assert_eq!(becomes(0x0B020020, swap_additive), "add w0, w1, w2 -> sub w0, w1, w2");
        assert_eq!(becomes(0xD1001420, swap_additive), "sub x0, x1, #0x5 -> add x0, x1, #0x5");
        assert_eq!(becomes(0x4B020820, swap_additive), "sub w0, w1, w2, lsl #2 -> add w0, w1, w2, lsl #2");
        assert_eq!(becomes(0x1E622820, swap_additive), "fadd d0, d1, d2 -> fsub d0, d1, d2");
        // a * b + c is one instruction, and none does a * b - c.
        assert_eq!(one(0x1B020C20).classes, [Class::Multiply, Class::Additive]);
        assert_eq!(becomes(0x1B020C20, swap_additive), "madd w0, w1, w2, w3 -> -");
        assert_eq!(becomes(0x1B020C20, |w| change_multiply(w).map(|c| c.1)), "madd w0, w1, w2, w3 -> -");
    }

    #[test]
    fn products_and_quotients() {
        assert_eq!(becomes(0x1B027C20, |w| change_multiply(w).map(|c| c.1)), "mul w0, w1, w2 -> add w0, w1, w2");
        assert_eq!(becomes(0x1E620820, |w| change_multiply(w).map(|c| c.1)), "fmul d0, d1, d2 -> fdiv d0, d1, d2");
        assert_eq!(becomes(0x1AC20C20, change_divide), "sdiv w0, w1, w2 -> mul w0, w1, w2");
        assert_eq!(becomes(0x9AC50883, change_divide), "udiv x3, x4, x5 -> mul x3, x4, x5");
        assert_eq!(becomes(0x1E621820, change_divide), "fdiv d0, d1, d2 -> fmul d0, d1, d2");
    }

    #[test]
    fn bits_and_shifts() {
        assert_eq!(becomes(0x0A020020, change_bitwise), "and w0, w1, w2 -> orr w0, w1, w2");
        assert_eq!(becomes(0x32000020, change_bitwise), "orr w0, w1, #0x1 -> and w0, w1, #0x1");
        assert_eq!(becomes(0xCA020020, change_bitwise), "eor x0, x1, x2 -> and x0, x1, x2");
        assert_eq!(becomes(0x6A020020, change_bitwise), "ands w0, w1, w2 -> -");
        assert_eq!(becomes(0x531B6820, change_shift), "lsl w0, w1, #0x5 -> lsr w0, w1, #0x5");
        assert_eq!(becomes(0x13017C20, change_shift), "asr w0, w1, #0x1 -> lsl w0, w1, #0x1");
        assert_eq!(becomes(0xD37FFC20, change_shift), "lsr x0, x1, #0x3f -> lsl x0, x1, #0x3f");
        assert_eq!(becomes(0x9AC22020, change_shift), "lsl x0, x1, x2 -> lsr x0, x1, x2");
        assert_eq!(becomes(0x1AC22820, change_shift), "asr w0, w1, w2 -> lsl w0, w1, w2");
        // ubfx shifts and masks at once.
        assert_eq!(one(0x53031820).classes, [Class::ShiftRight, Class::BitAnd]);
        assert_eq!(change_shift(0x53031820), None);
        // sxtw is a conversion.
        assert!(one(0x93407C00).classes.is_empty());
    }

    #[test]
    fn conditions_are_negated_and_their_boundary_moves() {
        assert_eq!(becomes(0x5400004B, negate_condition), "b.lt 0x1008 -> b.ge 0x1008");
        assert_eq!(becomes(0x5400004B, move_boundary), "b.lt 0x1008 -> b.le 0x1008");
        assert_eq!(becomes(0x54000088, move_boundary), "b.hi 0x1010 -> b.hs 0x1010");
        assert_eq!(becomes(0x1A9FB7E0, move_boundary), "cset w0, ge -> cset w0, gt");
        assert_eq!(becomes(0x9A829020, negate_condition), "csel x0, x1, x2, ls -> csel x0, x1, x2, hi");
        assert_eq!(becomes(0x34000040, negate_condition), "cbz w0, 0x1008 -> cbnz w0, 0x1008");
        assert_eq!(becomes(0x34000040, move_boundary), "cbz w0, 0x1008 -> -");
        assert_eq!(becomes(0x36F80040, negate_condition), "tbz w0, #0x1f, 0x1008 -> tbnz w0, #0x1f, 0x1008");
        assert_eq!(one(0x36F80040).classes, [Class::Relational]);
        assert!(one(0x37000040).tests_bool);
        // fcmp and mi is <, which becomes ls; after a comparison with 0 it is le.
        assert_eq!(becomes(0x54000044, move_boundary), "b.mi 0x1008 -> b.ls 0x1008");
        assert_eq!(becomes(0x54000044, sign_to_order), "b.mi 0x1008 -> b.le 0x1008");
        // With NaN `<` and `>=` are both false.
        assert_eq!(becomes(0x54000044, reverse_float_order), "b.mi 0x1008 -> b.ge 0x1008");
        assert_eq!(becomes(0x5400004B, reverse_float_order), "b.lt 0x1008 -> b.pl 0x1008");
        assert_eq!(becomes(0x54000088, reverse_float_order), "b.hi 0x1010 -> b.le 0x1010");
        assert_eq!(becomes(0x7A43B800, negate_condition), "ccmp w0, #0x3, #0x0, lt -> ccmp w0, #0x3, #0x0, ge");
    }

    #[test]
    fn branches_know_where_they_go() {
        assert_eq!(one(0x5400004B).flow, Flow::Condition(0x1008));
        assert_eq!(one(0x54FFFFEB).flow, Flow::Condition(0x0FFC));
        assert_eq!(one(0x36F80040).flow, Flow::Condition(0x1008));
        assert_eq!(one(0xD65F03C0).flow, Flow::Other);
        assert_eq!(one(0x0B020020).flow, Flow::Next);
    }

    #[test]
    fn signs_and_calls_are_removed() {
        assert_eq!(becomes(0x4B0103E0, remove), "neg w0, w1 -> mov w0, w1");
        assert_eq!(one(0x4B0103E0).classes, [Class::Negate]);
        assert_eq!(becomes(0x52000020, remove), "eor w0, w1, #0x1 -> mov w0, w1");
        assert!(one(0x52000020).inverts);
        assert_eq!(one(0x94000010).classes, [Class::Call(0x1040)]);
        assert_eq!(one(0x97FFFFFF).classes, [Class::Call(0x0FFC)]);
        assert_eq!(shown(remove(0x94000010).unwrap()), "nothing");
    }

    #[test]
    fn constants_change_when_the_new_one_fits() {
        assert_eq!(becomes(0x528000A0, |w| set_immediate(w, 6)), "mov w0, #0x5 -> mov w0, #0x6");
        assert_eq!(one(0x12800000).immediate, Some(-1));
        assert_eq!(becomes(0x12800000, |w| set_immediate(w, 0)), "mov w0, #0xffffffff -> mov w0, #0x0");
        assert_eq!(one(0xD2A00020).immediate, Some(65536));
        assert_eq!(set_immediate(0xD2A00020, 65537), None);
        assert_eq!(becomes(0x2A1F03E0, |w| set_immediate(w, 1)), "mov w0, wzr -> mov w0, #0x1");
        assert_eq!(one(0x3100041F).immediate, Some(-1));
        assert_eq!(becomes(0x3100041F, |w| set_immediate(w, 0)), "cmn w0, #0x1 -> cmp w0, #0x0");
        assert_eq!(becomes(0xF100007F, |w| set_immediate(w, -1)), "cmp x3, #0x0 -> cmn x3, #0x1");
        assert_eq!(one(0x3200F3E0).immediate, Some(0x5555_5555));
        assert_eq!(becomes(0x12001C20, |w| set_immediate(w, 0x100)), "and w0, w1, #0xff -> and w0, w1, #0x100");
        assert_eq!(set_immediate(0x12001C20, 0x105), None);
        // str wzr has no constant to change.
        assert_eq!((one(0xB9000FFF).classes, one(0xB9000FFF).immediate), (vec![Class::Integer(0)], None));
        // mov x0, #5; movk x0, #1, lsl #16 is one constant.
        let parts = all(&[0xD28000A0, 0xF2A00020]);
        assert!(parts.iter().all(|i| i.classes.is_empty()));
    }

    #[test]
    fn every_bitmask_is_found_again() {
        for (wide, value) in [(false, 0xFF), (false, 0x5555_5555), (true, 0xFFFF_0000_FFFF_0000), (true, 1 << 63), (false, 0x8000_0001)] {
            let fields = find_bitmask(wide, value).unwrap();
            assert_eq!(bitmask(wide, bits(fields, 22, 1), bits(fields, 16, 6), bits(fields, 10, 6)), Some(value));
        }

        assert_eq!(find_bitmask(false, 0), None);
        assert_eq!(find_bitmask(true, u64::MAX), None);
    }

    #[test]
    fn addresses_are_told_from_sums() {
        // add x0, x0, x1; ldr w2, [x0]; add x2, x2, x1; ret
        let code = all(&[0x8B010000, 0xB9400002, 0x8B010042, 0xD65F03C0]);
        assert_eq!(code.iter().map(|i| i.is_address).collect::<Vec<_>>(), [true, false, false, false]);
        assert!(one(0xD10043FF).is_address, "sub sp, sp, #16");
        // adrp x0; add x0, x0, #8
        assert!(all(&[0x90000000, 0x91002000])[1].is_address);
    }

    #[test]
    fn a_condition_knows_its_comparison() {
        // cmp w0, #5; mov w1, #1; b.lt
        let code = all(&[0x7100141F, 0x52800021, 0x5400004B]);
        assert_eq!(code[2].compares, Some(0));
        assert_eq!(code[0].compared(), Compared::Constant(5));
        assert_eq!(code[2].order(), Some(Order { is_sign: false, excludes_equal: true }));
    }
}
