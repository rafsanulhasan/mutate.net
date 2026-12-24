; domain/amount.h in NASM, for Linux on x64. Amounts are 64-bit numbers of cents.

default rel

extern snprintf
extern strcat

global div_round
global div_round_away
global smallest_of
global largest_of
global amount_absolute
global amount_text
global amount_grouped
global rate_percent
global format_fixed
global group_thousands
global power_of_ten

TEXT_SIZE       equ 40                  ; sizeof(ShortText)

section .rodata

no_sign:        db 0
minus:          db "-", 0
percent:        db " %", 0
whole_format:   db "%s%ld", 0
fixed_format:   db "%s%ld.%0*ld", 0

section .text

; int64_t div_round(int64_t dividend, int64_t divisor)
div_round:
        mov     rax, rdi
        cqo
        idiv    rsi
        test    rdx, rdx
        jns     .compare
        dec     rax                     ; idiv rounds to 0, this rounds down
        add     rdx, rsi
.compare:
        add     rdx, rdx
        cmp     rdx, rsi
        jg      .up
        jne     .done
        test    al, 1                   ; a half goes to the even number
        jz      .done
.up:
        inc     rax
.done:
        ret

; int64_t div_round_away(int64_t dividend, int64_t divisor)
div_round_away:
        mov     rax, rdi
        test    rax, rax
        jns     .positive
        neg     rdi
        sub     rsp, 8
        call    div_round_away
        add     rsp, 8
        neg     rax
        ret
.positive:
        mov     rcx, rsi
        shr     rcx, 1
        add     rax, rcx
        cqo
        idiv    rsi
        ret

; int64_t smallest_of(int64_t left, int64_t right)
smallest_of:
        mov     rax, rdi
        cmp     rdi, rsi
        cmovg   rax, rsi
        ret

; int64_t largest_of(int64_t left, int64_t right)
largest_of:
        mov     rax, rdi
        cmp     rdi, rsi
        cmovl   rax, rsi
        ret

; Amount amount_absolute(Amount amount)
amount_absolute:
        mov     rax, rdi
        neg     rax
        cmovs   rax, rdi
        ret

; int64_t power_of_ten(int exponent)
power_of_ten:
        mov     eax, 1
.next:
        test    edi, edi
        jle     .done
        imul    rax, rax, 10
        dec     edi
        jmp     .next
.done:
        ret

; A ShortText is returned in memory: the caller passes its address in rdi, before the arguments.

; ShortText amount_text(Amount amount)
amount_text:
        mov     edx, 2
        jmp     format_fixed

; ShortText amount_grouped(Amount amount)
amount_grouped:
        push    rbx
        sub     rsp, 48
        mov     rbx, rdi
        mov     rdi, rsp
        call    amount_text
        mov     rdi, rbx
        mov     rsi, rsp
        call    group_thousands
        add     rsp, 48
        pop     rbx
        ret

; ShortText rate_percent(Rate rate)
rate_percent:
        push    rbx
        mov     rbx, rdi
        mov     rdi, rsi
        mov     esi, 100                ; millionths to hundredths of a percent
        call    div_round_away
        mov     rdi, rbx
        mov     rsi, rax
        mov     edx, 2
        call    format_fixed
        mov     rdi, rbx
        lea     rsi, [percent]
        call    strcat wrt ..plt
        mov     rax, rbx
        pop     rbx
        ret

; ShortText format_fixed(int64_t value, int places)
format_fixed:
        push    rbx
        push    r12
        push    r13
        push    r14
        sub     rsp, 24
        mov     rbx, rdi
        mov     r13, rsi
        mov     r14d, edx
        lea     r12, [no_sign]
        test    r13, r13
        jns     .positive
        lea     r12, [minus]
        neg     r13
.positive:
        test    r14d, r14d
        jnz     .fraction
        mov     rdi, rbx
        mov     esi, TEXT_SIZE
        lea     rdx, [whole_format]
        mov     rcx, r12
        mov     r8, r13
        xor     eax, eax
        call    snprintf wrt ..plt
        jmp     .done
.fraction:
        mov     edi, r14d
        call    power_of_ten
        mov     rcx, rax
        mov     rax, r13
        cqo
        idiv    rcx
        mov     [rsp], rdx
        mov     r8, rax
        mov     r9d, r14d
        mov     rdi, rbx
        mov     esi, TEXT_SIZE
        lea     rdx, [fixed_format]
        mov     rcx, r12
        xor     eax, eax
        call    snprintf wrt ..plt
.done:
        mov     rax, rbx
        add     rsp, 24
        pop     r14
        pop     r13
        pop     r12
        pop     rbx
        ret

; ShortText group_thousands(const char *number)
group_thousands:
        mov     r8, rdi
        cmp     byte [rsi], '-'
        jne     .measure
        mov     byte [rdi], '-'
        inc     rdi
        inc     rsi
.measure:
        xor     ecx, ecx                ; the digits in front of the point
.count:
        mov     al, [rsi+rcx]
        test    al, al
        jz      .counted
        cmp     al, '.'
        je      .counted
        inc     rcx
        jmp     .count
.counted:
        xor     r9d, r9d                ; the digits written
        mov     r10d, 3
.next:
        test    rcx, rcx
        jz      .rest
        test    r9, r9
        jz      .digit
        mov     rax, rcx
        xor     edx, edx
        div     r10
        test    rdx, rdx
        jnz     .digit
        mov     byte [rdi], ','
        inc     rdi
.digit:
        mov     al, [rsi]
        mov     [rdi], al
        inc     rsi
        inc     rdi
        inc     r9
        dec     rcx
        jmp     .next
.rest:
        mov     al, [rsi]
        mov     [rdi], al
        inc     rsi
        inc     rdi
        test    al, al
        jnz     .rest
        mov     rax, r8
        ret

section .note.GNU-stack noalloc noexec nowrite progbits
