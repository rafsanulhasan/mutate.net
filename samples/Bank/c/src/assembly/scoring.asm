; The calculators of the four scoring products in NASM, for Linux on x64. They differ in their terms only.

default rel

extern div_round

RATE_SCALE      equ 1000000

; Decision
APPROVE         equ 0
REVIEW          equ 1
BLOCK           equ 2

; RiskSignals
struc signals
        .amount:        resq 1
        .mismatch:      resb 1
        .new_device:    resb 1
                        resb 2
        .attempts:      resd 1
        .age_days:      resd 1
                        resb 4
endstruc

struc terms
        .high_amount:   resq 1
        .medium_amount: resq 1
        .review_at:     resq 1
        .block_at:      resq 1
        .fee_rate:      resq 1
        .min_fee:       resq 1
        .max_fee:       resq 1
        .surcharge:     resq 1
endstruc

section .rodata
        align 8

;                       high     medium  review block   rate    least   most    surcharge
compliance:     dq      1500000, 300000, 30,    60,     1000,   0,      1000,   100
foreign_exchange: dq    2000000, 500000, 45,    80,     4000,   100,    7500,   500
fraud:          dq      500000,  100000, 35,    65,     0,      0,      0,      0
payments:       dq      1000000, 250000, 40,    70,     1500,   50,     2500,   250

section .text

; The functions of a product hand its terms to the shared ones.
%macro product 1
global %1_score
global %1_decide
global %1_fee
global %1_summarize
%1_score:
        lea     rsi, [%1]
        jmp     score
%1_decide:
        lea     rsi, [%1]
        jmp     decide
%1_fee:
        lea     rdx, [%1]
        jmp     fee
%1_summarize:
        lea     rdx, [%1]
        jmp     summarize
%endmacro

        product compliance
        product foreign_exchange
        product fraud
        product payments

; int score(const RiskSignals *signals, const terms *terms)
score:
        xor     eax, eax
        mov     rcx, [rdi+signals.amount]
        cmp     rcx, [rsi+terms.high_amount]
        jg      .high
        cmp     rcx, [rsi+terms.medium_amount]
        jle     .country
        add     eax, 15
        jmp     .country
.high:
        add     eax, 30
.country:
        cmp     byte [rdi+signals.mismatch], 0
        je      .device
        add     eax, 25
.device:
        cmp     byte [rdi+signals.new_device], 0
        je      .attempts
        add     eax, 10
.attempts:
        imul    ecx, dword [rdi+signals.attempts], 5
        mov     edx, 20
        cmp     ecx, edx
        cmovg   ecx, edx
        add     eax, ecx
        cmp     dword [rdi+signals.age_days], 30
        jge     .bounds
        add     eax, 15
.bounds:
        xor     ecx, ecx
        test    eax, eax
        cmovs   eax, ecx
        mov     ecx, 100
        cmp     eax, ecx
        cmovg   eax, ecx
        ret

; Decision decide(int score, const terms *terms)
decide:
        cmp     edi, [rsi+terms.block_at]
        jge     .block
        cmp     edi, [rsi+terms.review_at]
        jge     .review
        mov     eax, APPROVE
        ret
.review:
        mov     eax, REVIEW
        ret
.block:
        mov     eax, BLOCK
        ret

; Amount fee(Amount amount, bool international, const terms *terms)
fee:
        push    rbx
        push    rbp
        sub     rsp, 8
        mov     rbx, rdx
        mov     ebp, esi
        imul    rdi, [rbx+terms.fee_rate]
        mov     esi, RATE_SCALE
        call    div_round
        cmp     rax, [rbx+terms.min_fee]
        cmovl   rax, [rbx+terms.min_fee]
        test    bpl, bpl
        jz      .cap
        add     rax, [rbx+terms.surcharge]
.cap:
        cmp     rax, [rbx+terms.max_fee]
        cmovg   rax, [rbx+terms.max_fee]
        add     rsp, 8
        pop     rbp
        pop     rbx
        ret

; DecisionCounts summarize(const RiskSignals *batch, size_t count, const terms *terms)
; The three counts of 32 bits come back in rax and rdx.
summarize:
        push    rbx
        push    rbp
        push    r12
        sub     rsp, 16
        mov     rbx, rdi
        mov     rbp, rsi
        mov     r12, rdx
        mov     qword [rsp], 0
        mov     qword [rsp+8], 0
.next:
        test    rbp, rbp
        jz      .done
        mov     rdi, rbx
        mov     rsi, r12
        call    score
        mov     edi, eax
        mov     rsi, r12
        call    decide
        inc     dword [rsp+rax*4]
        add     rbx, signals_size
        dec     rbp
        jmp     .next
.done:
        mov     rax, [rsp]
        mov     rdx, [rsp+8]
        add     rsp, 16
        pop     r12
        pop     rbp
        pop     rbx
        ret

section .note.GNU-stack noalloc noexec nowrite progbits
