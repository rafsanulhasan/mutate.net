#ifdef __APPLE__
#define NAME(name) _##name
#else
#define NAME(name) name
#endif

        .text
        .globl NAME(add), NAME(larger), NAME(clamp), NAME(factorial), NAME(sum_to), NAME(power_of_two), NAME(half)
        .globl NAME(find), NAME(count_above), NAME(fill), NAME(apply), NAME(dot), NAME(scale), NAME(add_wide)
        .p2align 2

NAME(add):
        add w0, w0, w1
        ret

NAME(larger):
        cmp w0, w1
        csel w0, w0, w1, gt
        ret

NAME(clamp):
        cmp w0, w1
        b.ge 1f
        mov w0, w1
1:      cmp w0, w2
        b.le 2f
        mov w0, w2
2:      ret

NAME(factorial):
        cmp x0, #1
        b.gt .Lmore
        mov x0, #1
        ret
.Lmore: stp x29, x30, [sp, #-32]!
        str x0, [sp, #16]
        sub x0, x0, #1
        bl NAME(factorial)
        ldr x1, [sp, #16]
        mul x0, x0, x1
        ldp x29, x30, [sp], #32
        ret

NAME(sum_to):
        mov x1, x0
        mov x0, #0
        cbz x1, 2f
1:      add x0, x0, x1
        subs x1, x1, #1
        b.ne 1b
2:      ret

NAME(power_of_two):
        mov w1, #1
        lsl w0, w1, w0
        ret

NAME(half):
        asr w0, w0, #1
        ret

NAME(find):
        mov x3, x0
        mov x0, #0
1:      cmp x0, x1
        b.hs 2f
        ldrb w4, [x3, x0]
        cmp w4, w2, uxtb
        b.eq 3f
        add x0, x0, #1
        b 1b
2:      mov x0, #-1
3:      ret

NAME(count_above):
        mov w3, #0
        cbz x1, 2f
1:      ldr w4, [x0], #4
        cmp w4, w2
        cset w5, gt
        add w3, w3, w5
        sub x1, x1, #1
        tbz x1, #63, 3f                 // still 0 or more
3:      cbnz x1, 1b
2:      mov w0, w3
        ret

NAME(fill):
        cbz x1, 2f
1:      strb w2, [x0], #1
        subs x1, x1, #1
        b.ne 1b
2:      strb wzr, [x0]
        ret

NAME(apply):
        stp x29, x30, [sp, #-32]!
        str x19, [sp, #16]
        mov x19, x1
        mov x2, x0
        mov x0, x1
        blr x2
        add x0, x0, x19
        ldr x19, [sp, #16]
        ldp x29, x30, [sp], #32
        ret

NAME(dot):
        fmov d2, xzr
        cmp x2, #0
        b.le 2f
1:      ldr d0, [x0], #8
        ldr d1, [x1], #8
        fmul d0, d0, d1
        fadd d2, d2, d0
        subs x2, x2, #1
        b.ne 1b
2:      fmov d0, d2
        ret

NAME(scale):
        cmp x1, #0
        b.le 2f
        fmov d31, d0
1:      ldr d1, [x0]
        fmul d1, d1, d31
        str d1, [x0]
        add x0, x0, #8
        subs x1, x1, #1
        b.ne 1b
2:      ret

NAME(add_wide):
        ldp x2, x3, [x0]
        ldp x4, x5, [x1]
        adds x2, x2, x4
        adc x3, x3, x5                  // needs the carry from the line above
        stp x2, x3, [x0]
        ret

#if defined(__linux__)
        .section .note.GNU-stack,"",%progbits
#endif
