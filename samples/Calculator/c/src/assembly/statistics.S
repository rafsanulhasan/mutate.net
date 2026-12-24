// calculator/statistics.h in GNU assembler, for Linux on x64.

        .section .rodata

no_values:      .string "at least one value is needed"

        .balign 8
two:            .double 2

        .text

// The functions that need a value end here without one; the error is in %rcx.
fail_without_values:
        movq    %rcx, %rdi
        leaq    no_values(%rip), %rsi
        xorl    %eax, %eax
        jmp     calc_fail@PLT

// int compare_numbers(const void *left, const void *right)
compare_numbers:
        movsd   (%rdi), %xmm0
        movsd   (%rsi), %xmm1
        xorl    %eax, %eax
        xorl    %ecx, %ecx
        comisd  %xmm1, %xmm0
        seta    %al
        comisd  %xmm0, %xmm1
        seta    %cl
        subl    %ecx, %eax
        ret

// double calc_sum(const double *values, size_t count)
        .globl  calc_sum
        .type   calc_sum, @function
calc_sum:
        xorpd   %xmm0, %xmm0
        xorl    %eax, %eax
.Lnext_value:
        cmpq    %rsi, %rax
        jae     .Lsum
        addsd   (%rdi,%rax,8), %xmm0
        incq    %rax
        jmp     .Lnext_value
.Lsum:
        ret

// CalcStatus calc_mean(const double *values, size_t count, double *result, CalcError *error)
        .globl  calc_mean
        .type   calc_mean, @function
calc_mean:
        testq   %rsi, %rsi
        jz      fail_without_values
        call    calc_sum
        cvtsi2sdq %rsi, %xmm1
        divsd   %xmm1, %xmm0
        movsd   %xmm0, (%rdx)
        xorl    %eax, %eax
        ret

// CalcStatus calc_median(const double *values, size_t count, double *result, CalcError *error)
        .globl  calc_median
        .type   calc_median, @function
calc_median:
        testq   %rsi, %rsi
        jz      fail_without_values
        pushq   %rbx
        pushq   %r12
        pushq   %r13
        movq    %rsi, %rbx
        movq    %rdx, %r12
        movl    $8, %edx
        call    copy_items
        movq    %rax, %r13
        movq    %rax, %rdi
        movq    %rbx, %rsi
        movl    $8, %edx
        leaq    compare_numbers(%rip), %rcx
        call    qsort@PLT
        movq    %rbx, %rax
        shrq    $1, %rax                // the odd bit goes to the carry flag
        movsd   (%r13,%rax,8), %xmm0
        jc      .Lmedian
        addsd   -8(%r13,%rax,8), %xmm0
        divsd   two(%rip), %xmm0
.Lmedian:
        movsd   %xmm0, (%r12)
        movq    %r13, %rdi
        call    free@PLT
        xorl    %eax, %eax
        popq    %r13
        popq    %r12
        popq    %rbx
        ret

// CalcStatus calc_variance(const double *values, size_t count, double *result, CalcError *error)
        .globl  calc_variance
        .type   calc_variance, @function
calc_variance:
        testq   %rsi, %rsi
        jz      fail_without_values
        call    calc_mean
        movsd   (%rdx), %xmm2
        xorpd   %xmm0, %xmm0
        xorl    %eax, %eax
.Lnext_deviation:
        movsd   (%rdi,%rax,8), %xmm1
        subsd   %xmm2, %xmm1
        mulsd   %xmm1, %xmm1
        addsd   %xmm1, %xmm0
        incq    %rax
        cmpq    %rsi, %rax
        jb      .Lnext_deviation
        cvtsi2sdq %rsi, %xmm1
        divsd   %xmm1, %xmm0
        movsd   %xmm0, (%rdx)
        xorl    %eax, %eax
        ret

// CalcStatus calc_standard_deviation(const double *values, size_t count, double *result, CalcError *error)
        .globl  calc_standard_deviation
        .type   calc_standard_deviation, @function
calc_standard_deviation:
        testq   %rsi, %rsi
        jz      fail_without_values
        call    calc_variance
        sqrtsd  (%rdx), %xmm0
        movsd   %xmm0, (%rdx)
        ret

// CalcStatus calc_smallest(const double *values, size_t count, double *result, CalcError *error)
        .globl  calc_smallest
        .type   calc_smallest, @function
calc_smallest:
        testq   %rsi, %rsi
        jz      fail_without_values
        movsd   (%rdi), %xmm0
.Lnext_smaller:
        minsd   -8(%rdi,%rsi,8), %xmm0
        decq    %rsi
        jnz     .Lnext_smaller
        movsd   %xmm0, (%rdx)
        xorl    %eax, %eax
        ret

// CalcStatus calc_largest(const double *values, size_t count, double *result, CalcError *error)
        .globl  calc_largest
        .type   calc_largest, @function
calc_largest:
        testq   %rsi, %rsi
        jz      fail_without_values
        movsd   (%rdi), %xmm0
.Lnext_larger:
        maxsd   -8(%rdi,%rsi,8), %xmm0
        decq    %rsi
        jnz     .Lnext_larger
        movsd   %xmm0, (%rdx)
        xorl    %eax, %eax
        ret

        .section .note.GNU-stack, "", @progbits
