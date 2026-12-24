; domain/account.h in NASM, for Linux on x64.

default rel

global account_status_name
global ledger_entry_is_credit
global ledger_entry_signed_amount
global account_new
global account_available
global account_credit
global account_debit
global account_freeze
global account_unfreeze
global account_close
global account_change_overdraft

; Account
struc account
        .id:            resb 16
        .customer_id:   resb 16
        .product:       resb 16
        .currency:      resb 4
        .opened_on:     resd 1
        .overdraft:     resq 1
        .balance:       resq 1
        .status:        resd 1
endstruc

; LedgerEntry
struc entry
        .id:            resb 16
        .account_id:    resb 16
        .amount:        resq 1
        .currency:      resb 4
        .kind:          resd 1
endstruc

; AccountStatus
OPEN                    equ 0
FROZEN                  equ 1
CLOSED                  equ 2

; EntryKind
DEPOSIT                 equ 0
TRANSFER_IN             equ 2
INTEREST                equ 4

; Status
BANK_OK                 equ 0
CREDIT_NOT_POSITIVE     equ 3
DEBIT_NOT_POSITIVE      equ 4
INSUFFICIENT_FUNDS      equ 5
ACCOUNT_NOT_OPEN        equ 6
BALANCE_NOT_ZERO        equ 7
NEGATIVE_OVERDRAFT      equ 8
BELOW_OVERDRAFT         equ 9

section .rodata

open_name:      db "Open", 0
frozen_name:    db "Frozen", 0
closed_name:    db "Closed", 0

section .data.rel.ro progbits alloc noexec write align=8

status_names:   dq open_name, frozen_name, closed_name

section .text

; const char *account_status_name(AccountStatus status)
account_status_name:
        mov     edi, edi
        lea     rax, [status_names]
        mov     rax, [rax+rdi*8]
        ret

; bool ledger_entry_is_credit(const LedgerEntry *entry)
ledger_entry_is_credit:
        mov     ecx, [rdi+entry.kind]
        cmp     ecx, DEPOSIT
        je      .credit
        cmp     ecx, TRANSFER_IN
        je      .credit
        cmp     ecx, INTEREST
        je      .credit
        xor     eax, eax
        ret
.credit:
        mov     eax, 1
        ret

; Amount ledger_entry_signed_amount(const LedgerEntry *entry)
ledger_entry_signed_amount:
        call    ledger_entry_is_credit
        test    al, al
        mov     rax, [rdi+entry.amount]
        jnz     .done
        neg     rax
.done:
        ret

; Account account_new(Id id, Id customer_id, const char *product, const char *currency, Date opened_on, Amount overdraft_limit)
; rdi: the new account; the ids are in rsi and rdx, and in rcx and r8; r9: the product; the rest is on the stack.
account_new:
        mov     [rdi+account.id], rsi
        mov     [rdi+account.id+8], rdx
        mov     [rdi+account.customer_id], rcx
        mov     [rdi+account.customer_id+8], r8
        mov     eax, [rsp+16]
        mov     [rdi+account.opened_on], eax
        mov     rax, [rsp+24]
        mov     [rdi+account.overdraft], rax
        mov     qword [rdi+account.balance], 0
        mov     dword [rdi+account.status], OPEN
        mov     rax, rdi
        mov     rsi, r9
        lea     r10, [rdi+account.product]
        mov     ecx, 16
        call    copy
        mov     rsi, [rsp+8]
        lea     r10, [rdi+account.currency]
        mov     ecx, 4
        call    copy
        ret

; Copies the text at rsi to r10, cut off so that rcx bytes hold it with its end.
copy:
        dec     rcx
        jz      .end
        mov     dl, [rsi]
        test    dl, dl
        jz      .end
        mov     [r10], dl
        inc     rsi
        inc     r10
        jmp     copy
.end:
        mov     byte [r10], 0
        ret

; Amount account_available(const Account *account)
account_available:
        mov     rax, [rdi+account.balance]
        add     rax, [rdi+account.overdraft]
        ret

; Status account_credit(Account *account, Amount amount)
account_credit:
        cmp     dword [rdi+account.status], OPEN
        jne     not_open
        test    rsi, rsi
        jle     .not_positive
        add     [rdi+account.balance], rsi
        xor     eax, eax
        ret
.not_positive:
        mov     eax, CREDIT_NOT_POSITIVE
        ret

; Status account_debit(Account *account, Amount amount)
account_debit:
        cmp     dword [rdi+account.status], OPEN
        jne     not_open
        test    rsi, rsi
        jle     .not_positive
        call    account_available
        cmp     rsi, rax
        jg      .insufficient
        sub     [rdi+account.balance], rsi
        xor     eax, eax
        ret
.not_positive:
        mov     eax, DEBIT_NOT_POSITIVE
        ret
.insufficient:
        mov     eax, INSUFFICIENT_FUNDS
        ret

not_open:
        mov     eax, ACCOUNT_NOT_OPEN
        ret

; Status account_freeze(Account *account)
account_freeze:
        cmp     dword [rdi+account.status], CLOSED
        je      not_open
        mov     dword [rdi+account.status], FROZEN
        xor     eax, eax
        ret

; void account_unfreeze(Account *account)
account_unfreeze:
        cmp     dword [rdi+account.status], FROZEN
        jne     .done
        mov     dword [rdi+account.status], OPEN
.done:
        ret

; Status account_close(Account *account)
account_close:
        cmp     qword [rdi+account.balance], 0
        jne     .not_zero
        mov     dword [rdi+account.status], CLOSED
        xor     eax, eax
        ret
.not_zero:
        mov     eax, BALANCE_NOT_ZERO
        ret

; Status account_change_overdraft(Account *account, Amount limit)
account_change_overdraft:
        test    rsi, rsi
        js      .negative
        mov     rax, rsi
        neg     rax
        cmp     [rdi+account.balance], rax
        jl      .below
        mov     [rdi+account.overdraft], rsi
        xor     eax, eax
        ret
.negative:
        mov     eax, NEGATIVE_OVERDRAFT
        ret
.below:
        mov     eax, BELOW_OVERDRAFT
        ret

section .note.GNU-stack noalloc noexec nowrite progbits
