; NASM: double dot(const double *a, const double *b, long count); void scale(double *a, long count, double factor)
default rel
bits 64

%macro epilogue 0
        add     rsp, 8                  ; not mutated: it is in a macro
        ret
%endmacro

section .text
global dot
global scale

dot:
        sub     rsp, 8
        xorpd   xmm0, xmm0
        test    rdx, rdx
        jle     short .done
.next:                                  ; a local label, before and after a mutant
        movsd   xmm1, [rdi]
        mulsd   xmm1, [rsi]
        addsd   xmm0, xmm1
        lea     rdi, [rdi + 8]
        add     rsi, 8
        dec     rdx
        jnz     .next
.done:
        epilogue

scale:
        test    rsi, rsi
        jle     .done
        movapd  xmm15, xmm0             ; the switch must keep all registers
.next:
        movsd   xmm1, [rdi + rsi*8 - 8]
        mulsd   xmm1, xmm15
        movsd   [rdi + rsi*8 - 8], xmm1
        sub     rsi, 1
        jnz     .next
.done:
        ret

%ifidn __OUTPUT_FORMAT__, elf64
section .note.GNU-stack noalloc noexec nowrite progbits
%endif
