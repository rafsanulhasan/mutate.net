//! Reads x64 instructions as the operators they can have been compiled from, and changes them in place.

use iced_x86::{
    Code, ConstantOffsets, Decoder, DecoderOptions, FlowControl, Formatter, GasFormatter, Instruction, Mnemonic, OpAccess, OpKind, Register,
};
use iced_x86::{InstructionInfoFactory, RflagsBits};

use crate::insn::{Class, Compared, Flow, Insn, Order, Patch, Raw, Use};

/// The instruction as iced reads it.
fn read(insn: &Insn) -> &Instruction {
    match &insn.raw {
        Raw::X64(instruction) => instruction,
        Raw::Arm64(_) => unreachable!("an instruction of another processor"),
    }
}

pub fn decode(address: u64, bytes: &[u8]) -> Vec<Insn> {
    let mut decoder = Decoder::with_ip(64, bytes, address, DecoderOptions::NONE);
    let mut found = Vec::new();
    while decoder.can_decode() {
        let instruction = decoder.decode();
        let start = (instruction.ip() - address) as usize;
        let bytes = bytes[start..start + instruction.len()].to_vec();
        let classes = if instruction.is_invalid() { Vec::new() } else { classes(&instruction) };
        let immediate = immediate(&instruction);
        found.push(Insn {
            address: instruction.ip(),
            bytes,
            classes,
            is_address: false,
            compares: None,
            subtracts: instruction.mnemonic() == Mnemonic::Sub,
            step: step(&instruction),
            immediate,
            uses: uses(&instruction),
            tests_bool: instruction.mnemonic() == Mnemonic::Test
                && instruction.op1_kind() == OpKind::Immediate8
                && instruction.immediate8() == 1,
            inverts: instruction.mnemonic() == Mnemonic::Xor && matches!(immediate, Some(1 | -1)),
            flow: match instruction.flow_control() {
                FlowControl::Next => Flow::Next,
                FlowControl::ConditionalBranch => Flow::Condition(instruction.near_branch_target()),
                _ => Flow::Other,
            },
            raw: Raw::X64(instruction),
        });
    }

    let mut infos = InstructionInfoFactory::new();
    for i in 0..found.len() {
        found[i].is_address = is_address(&found, i, &mut infos);
        if found[i].classes.iter().any(|c| matches!(c, Class::Relational | Class::Equality)) {
            found[i].compares = compares(&found, i);
        }
    }

    found
}

/// The constant an instruction adds or subtracts.
fn step(instruction: &Instruction) -> Option<i64> {
    match instruction.mnemonic() {
        Mnemonic::Inc | Mnemonic::Dec => Some(1),
        Mnemonic::Lea => Some(instruction.memory_displacement64() as i64),
        _ => immediate(instruction),
    }
}

fn uses(instruction: &Instruction) -> Use {
    match instruction.mnemonic() {
        Mnemonic::Cmp => Use::Compares,
        Mnemonic::Mov | Mnemonic::Xor => Use::Loads,
        Mnemonic::Imul => Use::Multiplies,
        Mnemonic::And => Use::Masks,
        _ => Use::Other,
    }
}

pub fn order(instruction: &Instruction) -> Option<Order> {
    use iced_x86::ConditionCode::*;
    let condition = instruction.condition_code();
    (condition != None)
        .then_some(Order { is_sign: matches!(condition, s | ns), excludes_equal: matches!(condition, l | ge | b | ae | s | ns) })
}

pub fn compared(instruction: &Instruction) -> Compared {
    match instruction.mnemonic() {
        Mnemonic::Cmp => immediate(instruction).map_or(Compared::Value, Compared::Constant),
        Mnemonic::Test => Compared::Zero,
        _ => Compared::Value,
    }
}

fn classes(instruction: &Instruction) -> Vec<Class> {
    use Mnemonic::*;
    let mut found = Vec::new();
    let same = instruction.op_count() == 2
        && instruction.op0_kind() == OpKind::Register
        && instruction.op1_kind() == OpKind::Register
        && instruction.op0_register() == instruction.op1_register();
    match instruction.mnemonic() {
        Add | Sub | Inc | Dec | Addss | Addsd | Subss | Subsd | Vaddss | Vaddsd | Vsubss | Vsubsd if !same => found.push(Class::Additive),
        // x + 5 is often an address computation that only adds.
        Lea if instruction.memory_index() == Register::None && !instruction.is_ip_rel_memory_operand() => found.push(Class::Additive),
        Imul | Mulss | Mulsd | Vmulss | Vmulsd => found.push(Class::Multiply),
        Idiv | Div | Divss | Divsd | Vdivss | Vdivsd => found.push(Class::Divide),
        And => found.push(Class::BitAnd),
        Or => found.push(Class::BitOr),
        // Without a value of its own it makes a 0.
        Xor if same => found.push(Class::Integer(0)),
        Xor => found.push(Class::BitXor),
        Shl => found.push(Class::ShiftLeft),
        Shr | Sar => found.push(Class::ShiftRight),
        Neg => found.push(Class::Negate),
        Call if instruction.is_call_near() => found.push(Class::Call(instruction.near_branch_target())),
        _ => {}
    }

    use iced_x86::ConditionCode::*;
    match instruction.condition_code() {
        l | le | g | ge | b | be | a | ae | s | ns => found.push(Class::Relational),
        e | ne => found.push(Class::Equality),
        _ => {}
    }

    if let Some(value) = immediate(instruction) {
        found.push(Class::Integer(value));
    }

    found
}

/// The constant an instruction holds, for those whose constant can be a number of the source.
fn immediate(instruction: &Instruction) -> Option<i64> {
    use Mnemonic::*;
    if !matches!(instruction.mnemonic(), Mov | Add | Sub | And | Or | Xor | Cmp | Imul | Push) {
        return None;
    }

    let last = instruction.op_count() - 1;
    let value = match instruction.op_kind(last) {
        OpKind::Immediate8 => instruction.immediate8() as i8 as i64,
        OpKind::Immediate16 => instruction.immediate16() as i16 as i64,
        OpKind::Immediate32 => instruction.immediate32() as i32 as i64,
        OpKind::Immediate64 => instruction.immediate64() as i64,
        OpKind::Immediate8to16 => instruction.immediate8to16() as i64,
        OpKind::Immediate8to32 => instruction.immediate8to32() as i64,
        OpKind::Immediate8to64 => instruction.immediate8to64(),
        OpKind::Immediate32to64 => instruction.immediate32to64(),
        _ => return None,
    };
    Some(value)
}

/// Whether the result is used as an address soon after, or is the stack pointer.
fn is_address(code: &[Insn], i: usize, infos: &mut InstructionInfoFactory) -> bool {
    let instruction = read(&code[i]);
    if instruction.op_count() == 0 || instruction.op0_kind() != OpKind::Register {
        return false;
    }

    let mut result = instruction.op0_register().full_register();
    if matches!(result, Register::RSP | Register::RBP) {
        return true;
    }

    if instruction.mnemonic() == Mnemonic::Lea && matches!(instruction.memory_base(), Register::RSP | Register::RBP) {
        return true;
    }

    if instruction.op0_register().size() != 8 {
        return false;
    }

    for next in code[i + 1..].iter().take(8) {
        let next = read(next);
        if next.mnemonic() != Mnemonic::Lea && (next.memory_base() == result || next.memory_index() == result) {
            return true;
        }

        if next.mnemonic() == Mnemonic::Mov
            && next.op0_kind() == OpKind::Register
            && next.op1_kind() == OpKind::Register
            && next.op1_register() == result
        {
            result = next.op0_register().full_register();
            continue;
        }

        let written = infos
            .info(next)
            .used_registers()
            .iter()
            .any(|r| r.register().full_register() == result && matches!(r.access(), OpAccess::Write | OpAccess::CondWrite));
        if written || next.flow_control() != FlowControl::Next {
            return false;
        }
    }

    false
}

/// The instruction before that set the flags.
fn compares(code: &[Insn], i: usize) -> Option<usize> {
    for before in (0..i).rev().take(8) {
        let instruction = read(&code[before]);
        if instruction.rflags_modified() & (RflagsBits::ZF | RflagsBits::SF | RflagsBits::CF) != 0 {
            return Some(before);
        }

        if !matches!(instruction.flow_control(), FlowControl::Next | FlowControl::ConditionalBranch) {
            return None;
        }
    }

    None
}

/// Where the opcode starts, after the prefixes, and how many bytes it has before the ModRM byte.
fn opcode(insn: &Insn) -> usize {
    let bytes = &insn.bytes;
    let mut at = 0;
    while matches!(bytes[at], 0x66 | 0x67 | 0xF2 | 0xF3 | 0x2E | 0x36 | 0x3E | 0x26 | 0x64 | 0x65 | 0xF0) {
        at += 1;
    }

    match bytes[at] {
        0xC5 => at + 2,
        0xC4 => at + 3,
        0x40..=0x4F => at + 1,
        _ => at,
    }
}

fn changed(insn: &Insn, at: usize, xor: u8) -> Patch {
    let mut bytes = insn.bytes.clone();
    bytes[at] ^= xor;
    Patch { address: insn.address, bytes }
}

/// `+` and `-` swapped.
pub fn swap_additive(insn: &Insn) -> Option<Patch> {
    let at = opcode(insn);
    Some(match insn.bytes[at] {
        0x00..=0x05 | 0x28..=0x2D => changed(insn, at, 0x28),
        0x80 | 0x81 | 0x83 => changed(insn, at + 1, 0x28),
        0xFE | 0xFF => changed(insn, at + 1, 0x08),
        0x8D => {
            let displacement = read(insn).memory_displacement64() as i64;
            return set_displacement(insn, displacement.checked_neg()?);
        }
        0x0F => changed(insn, at + 1, 0x58 ^ 0x5C),
        0x58 | 0x5C => changed(insn, at, 0x58 ^ 0x5C),
        _ => return None,
    })
}

/// Where the constants are in the instruction's bytes.
fn offsets(insn: &Insn) -> ConstantOffsets {
    let mut decoder = Decoder::with_ip(64, &insn.bytes, insn.address, DecoderOptions::NONE);
    let instruction = decoder.decode();
    decoder.get_constant_offsets(&instruction)
}

fn set_displacement(insn: &Insn, value: i64) -> Option<Patch> {
    let offsets = offsets(insn);
    (value != 0 && offsets.has_displacement()).then_some(())?;
    set_number(insn, offsets.displacement_offset(), offsets.displacement_size(), value)
}

/// Writes a constant, when it fits where the old one was.
pub fn set_immediate(insn: &Insn, value: i64) -> Option<Patch> {
    // xor eax, eax for a false; mov al, 1 has the same two bytes.
    if read(insn).mnemonic() == Mnemonic::Xor && immediate(read(insn)).is_none() {
        let register = read(insn).op0_register();
        let number = [Register::EAX, Register::ECX, Register::EDX, Register::EBX].iter().position(|r| *r == register)?;
        return (insn.bytes.len() == 2 && value == 1).then(|| Patch { address: insn.address, bytes: vec![0xB0 + number as u8, 1] });
    }

    let offsets = offsets(insn);
    offsets.has_immediate().then_some(())?;
    set_number(insn, offsets.immediate_offset(), offsets.immediate_size(), value)
}

fn set_number(insn: &Insn, offset: usize, size: usize, value: i64) -> Option<Patch> {
    let bits = size as u32 * 8;
    (bits == 64 || value >> (bits - 1) == 0 || value >> (bits - 1) == -1).then_some(())?;
    let mut bytes = insn.bytes.clone();
    bytes[offset..offset + size].copy_from_slice(&value.to_le_bytes()[..size]);
    Some(Patch { address: insn.address, bytes })
}

/// A whole number multiplication as a sum; a floating-point one as a division.
pub fn change_multiply(insn: &Insn) -> Option<(bool, Patch)> {
    let at = opcode(insn);
    match read(insn).mnemonic() {
        Mnemonic::Imul => {
            // imul r, r/m is two bytes of opcode and add r, r/m one. A prefix that means nothing here fills the gap at the
            // start, so that the operand stays where it is.
            (insn.bytes[at] == 0x0F && insn.bytes[at + 1] == 0xAF).then_some(())?;
            let mut bytes = vec![0x3E];
            bytes.extend(&insn.bytes[..at]);
            bytes.push(0x03);
            bytes.extend(&insn.bytes[at + 2..]);
            Some((false, Patch { address: insn.address, bytes }))
        }
        _ => Some((true, swap_float(insn, at))),
    }
}

fn swap_float(insn: &Insn, at: usize) -> Patch {
    changed(insn, if insn.bytes[at] == 0x0F { at + 1 } else { at }, 0x59 ^ 0x5E)
}

/// A division as a multiplication: both leave their result in the same register.
pub fn change_divide(insn: &Insn) -> Patch {
    let at = opcode(insn);
    match read(insn).mnemonic() {
        Mnemonic::Idiv | Mnemonic::Div => changed(insn, at + 1, 0x10),
        _ => swap_float(insn, at),
    }
}

/// `&` as `|`, `|` as `&`, `^` as `&`.
pub fn change_bitwise(insn: &Insn) -> Option<Patch> {
    let xor = if read(insn).mnemonic() == Mnemonic::Xor { 0x10 } else { 0x28 };
    let at = opcode(insn);
    match insn.bytes[at] {
        0x80 | 0x81 | 0x83 => Some(changed(insn, at + 1, xor)),
        0x00..=0x3D => Some(changed(insn, at, xor)),
        _ => None,
    }
}

pub fn change_shift(insn: &Insn) -> Option<Patch> {
    let at = opcode(insn);
    let xor = if read(insn).mnemonic() == Mnemonic::Sar { 0x18 } else { 0x08 };
    matches!(insn.bytes[at], 0xC0 | 0xC1 | 0xD0..=0xD3).then(|| changed(insn, at + 1, xor))
}

fn condition_at(insn: &Insn) -> usize {
    let at = opcode(insn);
    if insn.bytes[at] == 0x0F { at + 1 } else { at }
}

/// The opposite condition.
pub fn negate_condition(insn: &Insn) -> Patch {
    changed(insn, condition_at(insn), 1)
}

/// The condition with the case that both are equal moved to the other side.
pub fn move_boundary(insn: &Insn) -> Option<Patch> {
    let at = condition_at(insn);
    match insn.bytes[at] & 0xF {
        0xC..=0xF => Some(changed(insn, at, 2)),
        2 | 3 | 6 | 7 => Some(changed(insn, at, 4)),
        _ => None,
    }
}

/// A sign condition as one that also holds for 0 (or no longer does), which is right after an instruction that cannot
/// overflow.
pub fn sign_to_order(insn: &Insn) -> Patch {
    changed(insn, condition_at(insn), 6)
}

/// Instructions that do nothing, in one piece where there is one.
pub fn remove(insn: &Insn) -> Patch {
    let bytes = match insn.bytes.len() {
        5 => vec![0x0F, 0x1F, 0x44, 0x00, 0x00],
        length => vec![0x90; length],
    };
    Patch { address: insn.address, bytes }
}

pub fn text(address: u64, bytes: &[u8]) -> String {
    let mut formatter = GasFormatter::new();
    formatter.options_mut().set_branch_leading_zeros(false);
    formatter.options_mut().set_rip_relative_addresses(true);
    let mut parts = Vec::new();
    for instruction in &mut Decoder::with_ip(64, bytes, address, DecoderOptions::NONE) {
        if instruction.code() == Code::Nopd || instruction.is_invalid() || instruction.mnemonic() == Mnemonic::Nop {
            continue;
        }

        let mut part = String::new();
        formatter.format(&instruction, &mut part);
        parts.push(part);
    }

    if parts.is_empty() { "nothing".to_string() } else { parts.join("; ") }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn one(bytes: &[u8]) -> Insn {
        let mut code = decode(0x1000, bytes);
        assert_eq!(code.len(), 1, "{bytes:x?}");
        code.remove(0)
    }

    fn becomes(bytes: &[u8], patch: impl Fn(&Insn) -> Option<Patch>) -> String {
        let insn = one(bytes);
        let patch = patch(&insn).unwrap();
        assert_eq!(patch.bytes.len(), bytes.len());
        format!("{} -> {}", text(0x1000, bytes), text(0x1000, &patch.bytes))
    }

    #[test]
    fn sums_and_differences_are_swapped() {
        assert_eq!(becomes(&[0x01, 0xF0], swap_additive), "add %esi,%eax -> sub %esi,%eax");
        assert_eq!(becomes(&[0x48, 0x2B, 0x45, 0xF8], swap_additive), "sub -8(%rbp),%rax -> add -8(%rbp),%rax");
        assert_eq!(becomes(&[0x83, 0x45, 0xFC, 0x01], swap_additive), "addl $1,-4(%rbp) -> subl $1,-4(%rbp)");
        assert_eq!(becomes(&[0xFF, 0xC0], swap_additive), "inc %eax -> dec %eax");
        assert_eq!(becomes(&[0x8D, 0x47, 0x05], swap_additive), "lea 5(%rdi),%eax -> lea -5(%rdi),%eax");
        assert_eq!(becomes(&[0xF2, 0x0F, 0x58, 0xC1], swap_additive), "addsd %xmm1,%xmm0 -> subsd %xmm1,%xmm0");
        assert_eq!(becomes(&[0xC5, 0xFB, 0x58, 0xC1], swap_additive), "vaddsd %xmm1,%xmm0,%xmm0 -> vsubsd %xmm1,%xmm0,%xmm0");
    }

    #[test]
    fn products_and_quotients_keep_their_length() {
        assert_eq!(becomes(&[0x0F, 0xAF, 0xC7], |i| change_multiply(i).map(|c| c.1)), "imul %edi,%eax -> add %edi,%eax");
        assert_eq!(
            becomes(&[0x4C, 0x0F, 0xAF, 0x05, 1, 0, 0, 0], |i| change_multiply(i).map(|c| c.1)),
            "imul 1(%rip),%r8 -> add 1(%rip),%r8"
        );
        assert_eq!(becomes(&[0xF2, 0x0F, 0x59, 0xC1], |i| change_multiply(i).map(|c| c.1)), "mulsd %xmm1,%xmm0 -> divsd %xmm1,%xmm0");
        assert_eq!(becomes(&[0xF7, 0xFE], |i| Some(change_divide(i))), "idiv %esi -> imul %esi");
        assert_eq!(becomes(&[0x48, 0xF7, 0x75, 0xF8], |i| Some(change_divide(i))), "divq -8(%rbp) -> mulq -8(%rbp)");
    }

    #[test]
    fn bits_and_shifts() {
        assert_eq!(becomes(&[0x21, 0xF0], change_bitwise), "and %esi,%eax -> or %esi,%eax");
        assert_eq!(becomes(&[0x83, 0xC8, 0x01], change_bitwise), "or $1,%eax -> and $1,%eax");
        assert_eq!(becomes(&[0x41, 0x31, 0xC0], change_bitwise), "xor %eax,%r8d -> and %eax,%r8d");
        assert_eq!(becomes(&[0x35, 1, 0, 0, 0], change_bitwise), "xor $1,%eax -> and $1,%eax");
        assert_eq!(becomes(&[0xC1, 0xE0, 0x05], change_shift), "shl $5,%eax -> shr $5,%eax");
        assert_eq!(becomes(&[0xD1, 0xF8], change_shift), "sar $1,%eax -> shl $1,%eax");
    }

    #[test]
    fn conditions_are_negated_and_their_boundary_moves() {
        assert_eq!(becomes(&[0x7C, 0x02], |i| Some(negate_condition(i))), "jl 0x1004 -> jge 0x1004");
        assert_eq!(becomes(&[0x7C, 0x02], move_boundary), "jl 0x1004 -> jle 0x1004");
        assert_eq!(becomes(&[0x0F, 0x87, 2, 0, 0, 0], move_boundary), "ja 0x1008 -> jae 0x1008");
        assert_eq!(becomes(&[0x0F, 0x9D, 0xC0], move_boundary), "setge %al -> setg %al");
        assert_eq!(becomes(&[0x48, 0x0F, 0x42, 0xC1], move_boundary), "cmovb %rcx,%rax -> cmovbe %rcx,%rax");
        assert!(move_boundary(&one(&[0x74, 0x02])).is_none());
        assert_eq!(becomes(&[0x78, 0x02], |i| Some(sign_to_order(i))), "js 0x1004 -> jle 0x1004");
        assert_eq!(becomes(&[0x0F, 0x99, 0xC0], |i| Some(sign_to_order(i))), "setns %al -> setg %al");
    }

    #[test]
    fn constants_change_when_the_new_one_fits() {
        assert_eq!(becomes(&[0xB8, 5, 0, 0, 0], |i| set_immediate(i, 6)), "mov $5,%eax -> mov $6,%eax");
        assert_eq!(becomes(&[0x31, 0xC0], |i| set_immediate(i, 1)), "xor %eax,%eax -> mov $1,%al");
        assert!(set_immediate(&one(&[0x83, 0xF8, 0x7F]), 128).is_none());
        assert_eq!(one(&[0x83, 0xF8, 0xFF]).classes, [Class::Integer(-1)]);
    }

    #[test]
    fn addresses_are_told_from_sums() {
        // add %rdx,%rax; mov (%rax),%ecx; add %rdx,%rcx; ret
        let code = decode(0, &[0x48, 0x01, 0xD0, 0x8B, 0x08, 0x48, 0x01, 0xD1, 0xC3]);
        assert_eq!(code.iter().map(|i| i.is_address).collect::<Vec<_>>(), [true, false, false, false]);
        assert!(one(&[0x48, 0x83, 0xEC, 0x10]).is_address, "the stack pointer");
    }

    #[test]
    fn a_condition_knows_its_comparison() {
        // cmp %esi,%edi; mov %eax,%ecx; jl
        let code = decode(0, &[0x39, 0xF7, 0x89, 0xC1, 0x7C, 0x00]);
        assert_eq!(code[2].compares, Some(0));
        assert_eq!(code[2].classes, [Class::Relational]);
    }
}
