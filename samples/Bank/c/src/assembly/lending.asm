; The calculators of the four loan products in NASM, for Linux on x64. They differ in their terms only.

default rel

extern div_round

RATE_SCALE      equ 1000000

; RiskRating
RISK_LOW        equ 0
RISK_MEDIUM     equ 1
RISK_HIGH       equ 2

struc terms
        .base_apr:      resq 1
        .min_apr:       resq 1
        .max_apr:       resq 1
        .max_debt:      resq 1
        .long_term:     resq 1
endstruc

; CarLoanLine, CreditCardLine, MortgageLine and PersonalLoanLine
struc line
        .month:         resq 1
        .payment:       resq 1
        .interest:      resq 1
        .principal:     resq 1
        .remaining:     resq 1
endstruc

section .rodata
        align 8

;                       base    least   most    debt    long term
car_loan:       dq      55000,  35000,  120000, 200000, 48
credit_card:    dq      149000, 99000,  249000, 100000, 24
mortgage:       dq      39000,  25000,  90000,  350000, 240
personal_loan:  dq      69000,  45000,  160000, 250000, 60

one:            dq      1.0
months_a_year:  dq      12.0
rate_scale:     dq      1000000.0

section .text

; The functions of a product hand its terms to the shared ones.
%macro product 1
global %1_apr
global %1_monthly_payment
global %1_total_interest
global %1_is_affordable
global %1_schedule
%1_apr:
        lea     rdx, [%1]
        jmp     apr
%1_monthly_payment:
        jmp     monthly_payment
%1_total_interest:
        jmp     total_interest
%1_is_affordable:
        lea     rdx, [%1]
        jmp     is_affordable
%1_schedule:
        jmp     schedule
%endmacro

        product car_loan
        product credit_card
        product mortgage
        product personal_loan

; Rate apr(RiskRating risk, int months, const terms *terms)
apr:
        mov     rax, [rdx+terms.base_apr]
        cmp     edi, RISK_LOW
        je      .term
        cmp     edi, RISK_MEDIUM
        je      .medium
        cmp     edi, RISK_HIGH
        je      .high
        add     rax, 80000              ; 8.00 %
        jmp     .term
.medium:
        add     rax, 15000              ; 1.50 %
        jmp     .term
.high:
        add     rax, 40000              ; 4.00 %
.term:
        movsxd  rsi, esi
        cmp     rsi, [rdx+terms.long_term]
        jle     .bounds
        add     rax, 5000               ; 0.50 %
.bounds:
        cmp     rax, [rdx+terms.min_apr]
        cmovl   rax, [rdx+terms.min_apr]
        cmp     rax, [rdx+terms.max_apr]
        cmovg   rax, [rdx+terms.max_apr]
        ret

; Amount monthly_payment(Amount principal, int months, Rate annual_rate)
monthly_payment:
        test    rdi, rdi
        jle     .nothing
        test    esi, esi
        jle     .nothing
        test    rdx, rdx
        jnz     .annuity
        movsxd  rsi, esi
        jmp     div_round
.nothing:
        xor     eax, eax
        ret
.annuity:
        cvtsi2sd xmm1, rdx              ; the rate of a month
        divsd   xmm1, [rate_scale]
        divsd   xmm1, [months_a_year]
        movsd   xmm3, [one]
        addsd   xmm3, xmm1
        movsd   xmm2, [one]             ; the growth over the term
.next:
        mulsd   xmm2, xmm3
        dec     esi
        jnz     .next
        cvtsi2sd xmm0, rdi
        mulsd   xmm0, xmm1
        mulsd   xmm0, xmm2
        subsd   xmm2, [one]
        divsd   xmm0, xmm2
        cvtsd2si rax, xmm0              ; rounds half to even
        ret

; Amount total_interest(Amount principal, int months, Rate annual_rate)
total_interest:
        push    rdi
        push    rsi
        sub     rsp, 8
        call    monthly_payment
        add     rsp, 8
        pop     rsi
        pop     rdi
        movsxd  rsi, esi
        imul    rax, rsi
        sub     rax, rdi
        ret

; bool is_affordable(Amount payment, Amount monthly_income, const terms *terms)
is_affordable:
        xor     eax, eax
        test    rsi, rsi
        jle     .done
        imul    rdi, rdi, RATE_SCALE
        imul    rsi, [rdx+terms.max_debt]
        cmp     rdi, rsi
        setle   al
.done:
        ret

; void schedule(Amount principal, int months, Rate annual_rate, line *lines)
schedule:
        push    rbx
        push    rbp
        push    r12
        push    r13
        push    r14
        push    r15
        sub     rsp, 8
        mov     rbx, rdi                ; what remains
        mov     ebp, esi                ; the months left
        mov     r12, rdx
        mov     r13, rcx
        call    monthly_payment
        mov     r14, rax
        mov     r15d, 1
.next:
        test    ebp, ebp
        jle     .done
        mov     rdi, rbx
        imul    rdi, r12
        mov     esi, 12 * RATE_SCALE
        call    div_round
        mov     rcx, r14
        sub     rcx, rax                ; the part that pays off
        cmp     ebp, 1
        cmove   rcx, rbx                ; all of it in the last month
        sub     rbx, rcx
        mov     [r13+line.month], r15d
        mov     [r13+line.interest], rax
        mov     [r13+line.principal], rcx
        mov     [r13+line.remaining], rbx
        add     rax, rcx
        mov     [r13+line.payment], rax
        add     r13, line_size
        inc     r15d
        dec     ebp
        jmp     .next
.done:
        add     rsp, 8
        pop     r15
        pop     r14
        pop     r13
        pop     r12
        pop     rbp
        pop     rbx
        ret

section .note.GNU-stack noalloc noexec nowrite progbits
