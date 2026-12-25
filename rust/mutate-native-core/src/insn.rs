//! Instructions as the operators they can have been compiled from, the same for every processor. How they are read and
//! changed depends on the processor: see x64.rs and arm64.rs.

use crate::{arm64, x64};

/// The processor a program is for.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Processor {
    X64,
    Arm64,
}

impl Processor {
    /// The one this program runs on.
    pub const HERE: Option<Self> = if cfg!(target_arch = "x86_64") {
        Some(Self::X64)
    } else if cfg!(target_arch = "aarch64") {
        Some(Self::Arm64)
    } else {
        None
    };

    pub fn name(self) -> &'static str {
        match self {
            Self::X64 => "x64",
            Self::Arm64 => "Arm64",
        }
    }
}

/// Instructions that can be compiled from the same operators.
#[derive(Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Debug)]
pub enum Class {
    Additive,
    Multiply,
    Divide,
    BitAnd,
    BitOr,
    BitXor,
    ShiftLeft,
    ShiftRight,
    /// A jump, set or move that depends on an order: `<`, `<=`, `>`, `>=`.
    Relational,
    /// One that depends on whether two values are equal, or one is 0.
    Equality,
    Negate,
    Integer(i64),
    /// A direct call, with its target.
    Call(u64),
}

/// What an instruction with a constant does with it.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Use {
    Compares,
    Loads,
    Multiplies,
    Masks,
    Other,
}

pub enum Raw {
    X64(iced_x86::Instruction),
    Arm64(u32),
}

pub struct Insn {
    pub address: u64,
    pub bytes: Vec<u8>,
    pub raw: Raw,
    /// An instruction can be an operator and hold a constant.
    pub classes: Vec<Class>,
    /// It computes an address or moves the stack pointer.
    pub is_address: bool,
    /// For a condition: the instruction that set the flags it reads.
    pub compares: Option<usize>,
    /// It subtracts a value that is not a constant.
    pub subtracts: bool,
    /// The constant it adds or subtracts.
    pub step: Option<i64>,
    /// The constant it holds.
    pub immediate: Option<i64>,
    pub uses: Use,
    /// It looks at the lowest bit only: the value is a bool, which mostly a comparison made.
    pub tests_bool: bool,
    /// It is `!x` on a bool.
    pub inverts: bool,
    pub flow: Flow,
}

/// Where the program goes on after an instruction.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Flow {
    Next,
    /// At an address when a condition holds, and otherwise at the next instruction.
    Condition(u64),
    /// Somewhere else, or there after a call.
    Other,
}

/// What a condition says about the values that were compared.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Order {
    /// It looks at the sign alone.
    pub is_sign: bool,
    /// It is `<` or `>=`, not `<=` or `>`.
    pub excludes_equal: bool,
}

/// What a value is compared with.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Compared {
    /// 0, which the instruction does not hold.
    Zero,
    Constant(i64),
    Value,
    /// Two floating-point numbers.
    Float,
}

/// Bytes to write at an address.
#[derive(Clone, Debug, PartialEq, serde::Serialize, serde::Deserialize)]
pub struct Patch {
    pub address: u64,
    pub bytes: Vec<u8>,
}

pub fn decode(processor: Processor, address: u64, bytes: &[u8]) -> Vec<Insn> {
    match processor {
        Processor::X64 => x64::decode(address, bytes),
        Processor::Arm64 => arm64::decode(address, bytes),
    }
}

pub fn text(processor: Processor, address: u64, bytes: &[u8]) -> String {
    match processor {
        Processor::X64 => x64::text(address, bytes),
        Processor::Arm64 => arm64::text(address, bytes),
    }
}

impl Insn {
    /// The condition looks at a bool instead of at a comparison.
    pub fn is_of_bool(&self, code: &[Insn]) -> bool {
        self.tests_bool || self.compares.is_some_and(|c| code[c].tests_bool)
    }

    fn change<T>(&self, of_x64: impl Fn(&Insn) -> T, of_arm64: impl Fn(u32) -> Option<u32>, wrap: impl Fn(Option<Patch>) -> T) -> T {
        match self.raw {
            Raw::X64(_) => of_x64(self),
            Raw::Arm64(word) => wrap(of_arm64(word).map(|new| self.with(new))),
        }
    }

    fn with(&self, word: u32) -> Patch {
        Patch { address: self.address, bytes: word.to_le_bytes().to_vec() }
    }

    /// `+` and `-` swapped.
    pub fn swap_additive(&self) -> Option<Patch> {
        self.change(x64::swap_additive, arm64::swap_additive, |p| p)
    }

    /// A whole number multiplication as a sum (false); a floating-point one as a division (true).
    pub fn change_multiply(&self) -> Option<(bool, Patch)> {
        match self.raw {
            Raw::X64(_) => x64::change_multiply(self),
            Raw::Arm64(word) => arm64::change_multiply(word).map(|(float, new)| (float, self.with(new))),
        }
    }

    pub fn change_divide(&self) -> Option<Patch> {
        self.change(|i| Some(x64::change_divide(i)), arm64::change_divide, |p| p)
    }

    /// `&` as `|`, `|` as `&`, `^` as `&`.
    pub fn change_bitwise(&self) -> Option<Patch> {
        self.change(x64::change_bitwise, arm64::change_bitwise, |p| p)
    }

    pub fn change_shift(&self) -> Option<Patch> {
        self.change(x64::change_shift, arm64::change_shift, |p| p)
    }

    /// Without its effect: a call is not made, `-x` and `!x` are x.
    pub fn remove(&self) -> Option<Patch> {
        self.change(|i| Some(x64::remove(i)), arm64::remove, |p| p)
    }

    /// The opposite condition.
    pub fn negate_condition(&self) -> Option<Patch> {
        self.change(|i| Some(x64::negate_condition(i)), arm64::negate_condition, |p| p)
    }

    /// `<` as `>=` and `<=` as `>`. That is the opposite condition, but both are false when a floating-point number is NaN,
    /// which only Arm64 has conditions for.
    pub fn reverse_order(&self, code: &[Insn]) -> Option<Patch> {
        let of_floats = self.compares.is_some_and(|c| code[c].compared() == Compared::Float);
        match self.raw {
            Raw::Arm64(word) if of_floats => arm64::reverse_float_order(word).map(|new| self.with(new)),
            _ => self.negate_condition(),
        }
    }

    /// The condition with the case that both are equal moved to the other side.
    pub fn move_boundary(&self) -> Option<Patch> {
        self.change(x64::move_boundary, arm64::move_boundary, |p| p)
    }

    /// A sign condition as one that also holds for 0 (or no longer does), after a comparison with 0.
    pub fn sign_to_order(&self) -> Option<Patch> {
        self.change(|i| Some(x64::sign_to_order(i)), arm64::sign_to_order, |p| p)
    }

    /// Writes a constant, when there is room for it.
    pub fn set_immediate(&self, value: i64) -> Option<Patch> {
        self.change(|i| x64::set_immediate(i, value), |word| arm64::set_immediate(word, value), |p| p)
    }

    pub fn order(&self) -> Option<Order> {
        match &self.raw {
            Raw::X64(instruction) => x64::order(instruction),
            Raw::Arm64(word) => arm64::order(*word),
        }
    }

    pub fn compared(&self) -> Compared {
        match &self.raw {
            Raw::X64(instruction) => x64::compared(instruction),
            Raw::Arm64(word) => arm64::compared(*word),
        }
    }
}
