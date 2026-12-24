// calculator/arithmetic.h in GNU assembler, for Linux on x64.

        .set    LARGEST_FACTORIAL, 170
        .set    LARGEST_DIGITS, 15

        .section .rodata

divide_by_zero: .string "cannot divide by zero"
not_real:       .string "the power is not a real number"
negative_root:  .string "the root of a negative number is not real"
no_logarithm:   .string "the logarithm is not defined"
no_factorial:   .string "the factorial needs a whole number from 0 to %d"
wrong_digits:   .string "round to 0 to 15 digits"

        .balign 8
half:           .double 0.5
one:            .double 1
ten:            .double 10
largest:        .double 170

        .text

// Calls calc_fail(error, message) for the caller; the error is in %rsi.
fail:
        movq    %rsi, %rdi
        movq    %rax, %rsi
        xorl    %eax, %eax
        jmp     calc_fail@PLT

// CalcStatus calc_divide(double left, double right, double *result, CalcError *error)
        .globl  calc_divide
        .type   calc_divide, @function
calc_divide:
        xorpd   %xmm2, %xmm2
        ucomisd %xmm2, %xmm1
        jp      .Ldivide                // not a number
        je      by_zero
.Ldivide:
        divsd   %xmm1, %xmm0
        movsd   %xmm0, (%rdi)
        xorl    %eax, %eax
        ret

by_zero:
        leaq    divide_by_zero(%rip), %rax
        jmp     fail

// CalcStatus calc_modulo(double left, double right, double *result, CalcError *error)
        .globl  calc_modulo
        .type   calc_modulo, @function
calc_modulo:
        xorpd   %xmm2, %xmm2
        ucomisd %xmm2, %xmm1
        jp      .Lmodulo
        je      by_zero
.Lmodulo:
        subq    $24, %rsp
        movsd   %xmm0, (%rsp)
        movsd   %xmm1, 8(%rsp)
        movq    %rdi, 16(%rsp)
        divsd   %xmm1, %xmm0
        call    floor@PLT
        mulsd   8(%rsp), %xmm0
        movsd   (%rsp), %xmm1
        subsd   %xmm0, %xmm1
        movq    16(%rsp), %rdi
        movsd   %xmm1, (%rdi)
        addq    $24, %rsp
        xorl    %eax, %eax
        ret

// CalcStatus calc_power(double value, double exponent, double *result, CalcError *error)
        .globl  calc_power
        .type   calc_power, @function
calc_power:
        xorpd   %xmm2, %xmm2
        ucomisd %xmm2, %xmm0
        jp      .Lpower
        jne     .Lpower
        ucomisd %xmm1, %xmm2
        ja      by_zero                 // 0 to a negative power
.Lpower:
        pushq   %rdi
        pushq   %rsi
        subq    $8, %rsp
        call    pow@PLT
        addq    $8, %rsp
        popq    %rsi
        popq    %rdi
        ucomisd %xmm0, %xmm0
        jp      .Lnot_real
        movsd   %xmm0, (%rdi)
        xorl    %eax, %eax
        ret
.Lnot_real:
        leaq    not_real(%rip), %rax
        jmp     fail

// CalcStatus calc_square_root(double value, double *result, CalcError *error)
        .globl  calc_square_root
        .type   calc_square_root, @function
calc_square_root:
        xorpd   %xmm1, %xmm1
        ucomisd %xmm0, %xmm1
        ja      .Lnegative
        sqrtsd  %xmm0, %xmm0
        movsd   %xmm0, (%rdi)
        xorl    %eax, %eax
        ret
.Lnegative:
        leaq    negative_root(%rip), %rax
        jmp     fail

// CalcStatus calc_logarithm(double value, double base, double *result, CalcError *error)
        .globl  calc_logarithm
        .type   calc_logarithm, @function
calc_logarithm:
        xorpd   %xmm2, %xmm2
        comisd  %xmm0, %xmm2
        jae     .Lundefined
        comisd  %xmm1, %xmm2
        jae     .Lundefined
        ucomisd one(%rip), %xmm1
        jp      .Llogarithm
        je      .Lundefined
.Llogarithm:
        subq    $24, %rsp
        movsd   %xmm1, (%rsp)
        movq    %rdi, 16(%rsp)
        call    log@PLT
        movsd   %xmm0, 8(%rsp)
        movsd   (%rsp), %xmm0
        call    log@PLT
        movsd   8(%rsp), %xmm1
        divsd   %xmm0, %xmm1
        movq    16(%rsp), %rdi
        movsd   %xmm1, (%rdi)
        addq    $24, %rsp
        xorl    %eax, %eax
        ret
.Lundefined:
        leaq    no_logarithm(%rip), %rax
        jmp     fail

// CalcStatus calc_factorial(double value, double *result, CalcError *error)
        .globl  calc_factorial
        .type   calc_factorial, @function
calc_factorial:
        xorpd   %xmm1, %xmm1
        ucomisd %xmm0, %xmm1
        ja      .Lno_factorial
        ucomisd largest(%rip), %xmm0
        ja      .Lno_factorial
        cvttsd2si %xmm0, %rcx           // the whole part
        cvtsi2sdq %rcx, %xmm1
        ucomisd %xmm1, %xmm0
        jp      .Lno_factorial
        jne     .Lno_factorial
        movsd   one(%rip), %xmm0
        movl    $2, %eax
.Lnext_factor:
        cmpq    %rcx, %rax
        jg      .Lfactorial
        cvtsi2sdq %rax, %xmm1
        mulsd   %xmm1, %xmm0
        incq    %rax
        jmp     .Lnext_factor
.Lfactorial:
        movsd   %xmm0, (%rdi)
        xorl    %eax, %eax
        ret
.Lno_factorial:
        movl    $LARGEST_FACTORIAL, %edx
        leaq    no_factorial(%rip), %rax
        jmp     fail

// int64_t calc_greatest_common_divisor(int64_t left, int64_t right)
        .globl  calc_greatest_common_divisor
        .type   calc_greatest_common_divisor, @function
calc_greatest_common_divisor:
        call    calc_absolute
        movq    %rax, %rcx
        movq    %rsi, %rdi
        call    calc_absolute
        xchgq   %rax, %rcx              // left in rax, right in rcx
.Lnext_rest:
        testq   %rcx, %rcx
        jz      .Lcommon_divisor
        cqto
        idivq   %rcx
        movq    %rcx, %rax
        movq    %rdx, %rcx
        jmp     .Lnext_rest
.Lcommon_divisor:
        ret

// int64_t calc_least_common_multiple(int64_t left, int64_t right)
        .globl  calc_least_common_multiple
        .type   calc_least_common_multiple, @function
calc_least_common_multiple:
        testq   %rdi, %rdi
        jz      .Lzero
        testq   %rsi, %rsi
        jz      .Lzero
        pushq   %rdi
        pushq   %rsi
        call    calc_greatest_common_divisor
        movq    %rax, %rcx
        popq    %rsi
        popq    %rax
        cqto
        idivq   %rcx
        imulq   %rsi, %rax
        movq    %rax, %rdi
        jmp     calc_absolute
.Lzero:
        xorl    %eax, %eax
        ret

// CalcStatus calc_round(double value, int digits, double *result, CalcError *error)
        .globl  calc_round
        .type   calc_round, @function
calc_round:
        testl   %edi, %edi
        js      .Lwrong_digits
        cmpl    $LARGEST_DIGITS, %edi
        jg      .Lwrong_digits
        movsd   one(%rip), %xmm2        // 10 to the power of digits
.Lnext_digit:
        testl   %edi, %edi
        jz      .Lscaled
        mulsd   ten(%rip), %xmm2
        decl    %edi
        jmp     .Lnext_digit
.Lscaled:
        subq    $24, %rsp
        movsd   %xmm0, (%rsp)
        movsd   %xmm2, 8(%rsp)
        movq    %rsi, 16(%rsp)
        call    fabs@PLT
        mulsd   8(%rsp), %xmm0
        addsd   half(%rip), %xmm0
        call    floor@PLT
        divsd   8(%rsp), %xmm0
        xorpd   %xmm1, %xmm1
        ucomisd (%rsp), %xmm1
        jbe     .Lrounded
        subsd   %xmm0, %xmm1            // 0 - rounded
        movapd  %xmm1, %xmm0
.Lrounded:
        movq    16(%rsp), %rdi
        movsd   %xmm0, (%rdi)
        addq    $24, %rsp
        xorl    %eax, %eax
        ret
.Lwrong_digits:
        movq    %rdx, %rsi
        leaq    wrong_digits(%rip), %rax
        jmp     fail

// bool calc_is_prime(int64_t value)
        .globl  calc_is_prime
        .type   calc_is_prime, @function
calc_is_prime:
        cmpq    $2, %rdi
        jl      .Lnot_prime
        movl    $2, %ecx
.Lnext_divisor:
        movq    %rcx, %rax
        imulq   %rcx, %rax
        cmpq    %rdi, %rax
        jg      .Lprime
        movq    %rdi, %rax
        cqto
        idivq   %rcx
        testq   %rdx, %rdx
        jz      .Lnot_prime
        incq    %rcx
        jmp     .Lnext_divisor
.Lprime:
        movl    $1, %eax
        ret
.Lnot_prime:
        xorl    %eax, %eax
        ret

// int64_t calc_absolute(int64_t value)
        .globl  calc_absolute
        .type   calc_absolute, @function
calc_absolute:
        movq    %rdi, %rax
        testq   %rax, %rax
        jns     .Labsolute
        negq    %rax
.Labsolute:
        ret

        .section .note.GNU-stack, "", @progbits
