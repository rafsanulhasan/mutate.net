; The calculators of the four deposit products in NASM, for Linux on x64. They differ in their terms only.

default rel

extern div_round

RATE_SCALE      equ 1000000
LONG_TENURE     equ 24                  ; months

struc terms
        .high_balance:  resq 1
        .high_margin:   resq 1
        .mid_balance:   resq 1
        .mid_margin:    resq 1
        .base_rate:     resq 1
        .rate_cap:      resq 1
        .min_balance:   resq 1
        .monthly_fee:   resq 1
        .free:          resq 1
        .fee_each:      resq 1
        .fee_cap:       resq 1
endstruc

section .rodata
        align 8

;                       high balance, margin    middle balance, margin  base    cap     least   fee     free    each    cap
checking:       dq      2500000, 1500,          250000, 500,            1000,   5000,   50000,  750,    20,     10,     2500
rewards:        dq      1000000, 3500,          100000, 2000,           5000,   10000,  25000,  200,    10,     5,      600
savings:        dq      5000000, 9000,          500000, 4000,           15000,  30000,  100000, 400,    5,      25,     1500
term_deposit:   dq      10000000, 5000,         1000000, 2500,          25000,  40000,  0,      0,      0,      500,    5000

section .text

; The functions of a product hand its terms to the shared ones.
%macro product 1
global %1_annual_rate
global %1_monthly_interest
global %1_fee
global %1_project
global %1_interest_schedule
%1_annual_rate:
        lea     rdx, [%1]
        jmp     annual_rate
%1_monthly_interest:
        lea     rdx, [%1]
        jmp     monthly_interest
%1_fee:
        lea     rdx, [%1]
        jmp     fee
%1_project:
        lea     rcx, [%1]
        jmp     project
%1_interest_schedule:
        lea     r8, [%1]
        jmp     interest_schedule
%endmacro

        product checking
        product rewards
        product savings
        product term_deposit

; Rate annual_rate(Amount balance, int tenure_months, const terms *terms)
annual_rate:
        mov     rax, [rdx+terms.base_rate]
        cmp     rdi, [rdx+terms.high_balance]
        jge     .high
        cmp     rdi, [rdx+terms.mid_balance]
        jl      .tenure
        add     rax, [rdx+terms.mid_margin]
        jmp     .tenure
.high:
        add     rax, [rdx+terms.high_margin]
.tenure:
        cmp     esi, LONG_TENURE
        jle     .cap
        add     rax, 2500               ; 0.25 %
.cap:
        cmp     rax, [rdx+terms.rate_cap]
        cmovg   rax, [rdx+terms.rate_cap]
        ret

; Amount monthly_interest(Amount balance, int tenure_months, const terms *terms)
monthly_interest:
        test    rdi, rdi
        jle     .none
        call    annual_rate
        imul    rdi, rax
        mov     esi, 12 * RATE_SCALE
        jmp     div_round
.none:
        xor     eax, eax
        ret

; Amount fee(Amount balance, int transactions, const terms *terms)
fee:
        xor     eax, eax
        cmp     rdi, [rdx+terms.min_balance]
        jge     .transactions
        mov     rax, [rdx+terms.monthly_fee]
.transactions:
        movsxd  rsi, esi
        sub     rsi, [rdx+terms.free]
        jle     .cap
        imul    rsi, [rdx+terms.fee_each]
        add     rax, rsi
.cap:
        cmp     rax, [rdx+terms.fee_cap]
        cmovg   rax, [rdx+terms.fee_cap]
        ret

; Amount project(Amount balance, int months, int tenure_months, const terms *terms)
project:
        push    rbx
        push    rbp
        push    r12
        push    r13
        sub     rsp, 8
        mov     rbx, rdi
        mov     ebp, esi
        mov     r12d, edx
        mov     r13, rcx
.next:
        test    ebp, ebp
        jle     .done
        mov     rdi, rbx
        xor     esi, esi
        mov     rdx, r13
        call    fee
        push    rax
        push    rax
        mov     rdi, rbx
        mov     esi, r12d
        mov     rdx, r13
        call    monthly_interest
        pop     rcx
        pop     rcx
        add     rbx, rax
        sub     rbx, rcx
        inc     r12d
        dec     ebp
        jmp     .next
.done:
        mov     rax, rbx
        add     rsp, 8
        pop     r13
        pop     r12
        pop     rbp
        pop     rbx
        ret

; void interest_schedule(Amount balance, int months, int tenure_months, Amount *schedule, const terms *terms)
interest_schedule:
        push    rbx
        push    rbp
        push    r12
        push    r13
        push    r14
        mov     rbx, rdi
        mov     ebp, esi
        mov     r12d, edx
        mov     r13, rcx
        mov     r14, r8
.next:
        test    ebp, ebp
        jle     .done
        mov     rdi, rbx
        mov     esi, r12d
        mov     rdx, r14
        call    monthly_interest
        mov     [r13], rax
        add     r13, 8
        inc     r12d
        dec     ebp
        jmp     .next
.done:
        pop     r14
        pop     r13
        pop     r12
        pop     rbp
        pop     rbx
        ret

section .note.GNU-stack noalloc noexec nowrite progbits
