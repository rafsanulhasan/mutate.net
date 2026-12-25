/* The C preprocessor reads this file first. */
#define RESULT %eax
#ifdef __APPLE__
#define NAME(name) _##name
#else
#define NAME(name) name
#endif

        .text
        .globl NAME(add), NAME(larger), NAME(clamp), NAME(factorial), NAME(sum_to), NAME(power_of_two), NAME(half), NAME(add_wide)

        .macro keep value, limit
        cmpl \limit, \value             # not mutated: it is in a macro
        .endm

NAME(add):
        leal (%rdi,%rsi), RESULT
        ret

NAME(larger):
        movl %edi, RESULT
        cmpl %esi, %edi
        cmovll %esi, RESULT             # a # in a comment; and a semicolon
        ret

NAME(clamp):                            /* int clamp(int value, int least, int most) */
        movl %edi, RESULT
        keep RESULT, %esi
        jge 1f
        movl %esi, RESULT
1:      cmpl %edx, RESULT; jle 2f
        movl %edx, RESULT
2:      ret

NAME(factorial):                        // long factorial(long n), recursive
        cmpq $1, %rdi
        jg .Lmore
        movl $1, %eax
        ret
.Lmore: pushq %rdi
        subq $1, %rdi
        call NAME(factorial)
        popq %rdi
        imulq %rdi, %rax
        ret

NAME(sum_to):                           # keeps its count in the red zone
        movq %rdi, -8(%rsp)
        xorl RESULT, RESULT
        jmp .Ltest
.Lnext: addq -8(%rsp), %rax
        decq -8(%rsp)
.Ltest: cmpq $0, -8(%rsp)
        jne .Lnext
        ret

NAME(power_of_two):
        movl %edi, %ecx
        movl $1, RESULT
        shll %cl, RESULT
#if 0
        addl $7, RESULT
#endif
        ret

NAME(half):                             # rounds down, also below 0
        movl %edi, RESULT
        sarl $1, RESULT
        ret

NAME(add_wide):                         # void add_wide(unsigned long *sum, const unsigned long *value): 128 bits
        movq (%rsi), %rax
        movq 8(%rsi), %rcx
        addq %rax, (%rdi)
        adcq %rcx, 8(%rdi)              # needs the carry from the line above
        ret

#if defined(__linux__)
        .section .note.GNU-stack,"",@progbits
#endif
