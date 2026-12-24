// calculator/number_bases.h in GNU assembler, for Linux on x64.

        .section .rodata

digits:         .string "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
wrong_base:     .string "the base must be 2 to 36"
no_digits:      .string "a number needs digits"
wrong_digit:    .string "'%c' is not a digit in base %d"

        .text

// Both functions end here with a wrong base; the error is in %rcx.
fail_wrong_base:
        leaq    wrong_base(%rip), %rsi
        movq    %rcx, %rdi
        xorl    %eax, %eax
        jmp     calc_fail@PLT

// CalcStatus calc_format_base(int64_t value, int base, char text[BASE_TEXT_SIZE], CalcError *error)
        .globl  calc_format_base
        .type   calc_format_base, @function
calc_format_base:
        cmpl    $2, %esi
        jl      fail_wrong_base
        cmpl    $36, %esi
        jg      fail_wrong_base
        movslq  %esi, %rsi
        movq    %rdx, %r8               // where to write
        leaq    digits(%rip), %r9
        movq    %rdi, %rax
        testq   %rax, %rax
        jns     .Lcount
        movb    $'-', (%r8)
        incq    %r8
        negq    %rax
.Lcount:
        movq    %rax, %rdi
.Lnext_place:                           // makes room for each digit
        incq    %r8
        xorl    %edx, %edx
        divq    %rsi
        testq   %rax, %rax
        jnz     .Lnext_place
        movb    $0, (%r8)
        movq    %rdi, %rax
.Lnext_digit:                           // the digits come out last to first
        xorl    %edx, %edx
        divq    %rsi
        movb    (%r9,%rdx), %cl
        decq    %r8
        movb    %cl, (%r8)
        testq   %rax, %rax
        jnz     .Lnext_digit
        ret

// CalcStatus calc_parse_base(const char *text, int base, int64_t *result, CalcError *error)
        .globl  calc_parse_base
        .type   calc_parse_base, @function
calc_parse_base:
        cmpl    $2, %esi
        jl      fail_wrong_base
        cmpl    $36, %esi
        jg      fail_wrong_base
        movslq  %esi, %rsi
        xorl    %r8d, %r8d              // whether the number is negative
        cmpb    $'-', (%rdi)
        jne     .Lstart
        incl    %r8d
        incq    %rdi
.Lstart:
        xorl    %eax, %eax
        cmpb    $0, (%rdi)
        je      .Lno_digits
.Lnext_character:
        movzbl  (%rdi), %r9d
        testl   %r9d, %r9d
        jz      .Lparsed
        cmpl    $'a', %r9d
        jb      .Lupper
        cmpl    $'z', %r9d
        ja      .Lupper
        subl    $32, %r9d               // to upper case
.Lupper:
        movl    %r9d, %r10d
        cmpl    $'A', %r9d
        jb      .Ldecimal
        subl    $'A' - 10, %r10d
        jmp     .Ldigit
.Ldecimal:
        subl    $'0', %r10d
        cmpl    $9, %r10d
        ja      .Lwrong_digit
.Ldigit:
        cmpl    %esi, %r10d
        jae     .Lwrong_digit
        imulq   %rsi, %rax
        addq    %r10, %rax
        incq    %rdi
        jmp     .Lnext_character
.Lparsed:
        testl   %r8d, %r8d
        jz      .Lresult
        negq    %rax
.Lresult:
        movq    %rax, (%rdx)
        xorl    %eax, %eax
        ret
.Lno_digits:
        movq    %rcx, %rdi
        leaq    no_digits(%rip), %rsi
        xorl    %eax, %eax
        jmp     calc_fail@PLT
.Lwrong_digit:
        movq    %rcx, %rdi
        movl    %esi, %ecx
        movsbl  %r9b, %edx
        leaq    wrong_digit(%rip), %rsi
        xorl    %eax, %eax
        jmp     calc_fail@PLT

        .section .note.GNU-stack, "", @progbits
