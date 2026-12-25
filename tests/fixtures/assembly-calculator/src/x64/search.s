        .intel_syntax noprefix
        .text
        .globl find, count_above, fill, apply

# long find(const char *text, long length, char wanted): the index, or -1
find:
        xor     eax, eax
.Lscan: cmp     rax, rsi
        jae     .Lnone
        cmp     byte ptr [rdi+rax], dl
        je      .Lfound
        inc     rax
        jmp     short .Lscan
.Lnone: mov     rax, -1
.Lfound:
        ret

# int count_above(const int *values, long count, int limit): the carry goes through the loop
count_above:
        xor     r8d, r8d
        mov     rcx, rsi
        jrcxz   .Ldone
.Leach: cmp     edx, dword ptr [rdi+rcx*4-4]
        setl    r9b
        movzx   r9d, r9b
        add     r8d, r9d
        loop    .Leach
.Ldone: mov     eax, r8d
        ret

# void fill(char *text, long length, char value)
fill:
        mov     rcx, rsi
        mov     al, dl
        rep stosb
        mov     byte ptr [rdi], 0
        ret

# long apply(long (*function)(long), long value): value + function(value)
apply:
        push    rbx
        mov     rbx, rsi
        mov     rax, rdi
        mov     rdi, rsi
        call    rax
        add     rax, rbx
        pop     rbx
        ret

        .section .note.GNU-stack,"",@progbits
