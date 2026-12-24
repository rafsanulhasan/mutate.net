
; What decides which mutant is on. mutate.net says it in the environment; without it every mutant is off.
@__mutate_mode = linkonce_odr hidden global i32 0
@__mutate_active = linkonce_odr hidden global i64 0
@__mutate_left = linkonce_odr hidden global i64 0
@__mutate_mask = linkonce_odr hidden global i64 0
@__mutate_table = linkonce_odr hidden global ptr null
@__mutate_name_coverage = private unnamed_addr constant [21 x i8] c"MUTATE_LLVM_COVERAGE\00"
@__mutate_name_slots = private unnamed_addr constant [18 x i8] c"MUTATE_LLVM_SLOTS\00"
@__mutate_name_mutant = private unnamed_addr constant [19 x i8] c"MUTATE_LLVM_MUTANT\00"
@__mutate_name_limit = private unnamed_addr constant [18 x i8] c"MUTATE_LLVM_LIMIT\00"

define linkonce_odr hidden i1 @__mutate_on(i64 %id) nounwind {
start:
  %mode = load i32, ptr @__mutate_mode
  switch i32 %mode, label %off [
    i32 0, label %init
    i32 2, label %active
    i32 3, label %cover
  ]

init:
  call void @__mutate_init()
  %again = call i1 @__mutate_on(i64 %id)
  ret i1 %again

active:
  %on = load i64, ptr @__mutate_active
  %same = icmp eq i64 %on, %id
  br i1 %same, label %hit, label %off

hit:
  %left = atomicrmw sub ptr @__mutate_left, i64 1 monotonic
  %over = icmp eq i64 %left, 0
  br i1 %over, label %stop, label %yes

stop:
  call void @_exit(i32 97)
  unreachable

yes:
  ret i1 true

cover:
  call void @__mutate_cover(i64 %id)
  ret i1 false

off:
  ret i1 false
}

define linkonce_odr hidden void @__mutate_cover(i64 %id) nounwind noinline {
start:
  %mask = load i64, ptr @__mutate_mask
  %table = load ptr, ptr @__mutate_table
  br label %look

look:
  %from = phi i64 [ %id, %start ], [ %next, %taken ]
  %looked = phi i64 [ 0, %start ], [ %more, %taken ]
  %slot = and i64 %from, %mask
  %at = mul i64 %slot, 16
  %entry = getelementptr i8, ptr %table, i64 %at
  %swap = cmpxchg ptr %entry, i64 0, i64 %id seq_cst seq_cst
  %old = extractvalue { i64, i1 } %swap, 0
  %empty = icmp eq i64 %old, 0
  %mine = icmp eq i64 %old, %id
  %found = or i1 %empty, %mine
  br i1 %found, label %count, label %taken

taken:
  %next = add i64 %slot, 1
  %more = add i64 %looked, 1
  %full = icmp ugt i64 %more, %mask
  br i1 %full, label %end, label %look

count:
  %counter = getelementptr i8, ptr %entry, i64 8
  %seen = atomicrmw add ptr %counter, i64 1 monotonic
  br label %end

end:
  ret void
}

define linkonce_odr hidden void @__mutate_init() nounwind noinline {
start:
  %file = call ptr @getenv(ptr @__mutate_name_coverage)
  %covers = icmp ne ptr %file, null
  br i1 %covers, label %coverage, label %mutant

coverage:
  %slots.text = call ptr @getenv(ptr @__mutate_name_slots)
  %slots = call i64 @strtoull(ptr %slots.text, ptr null, i32 10)
  %mask = sub i64 %slots, 1
  store i64 %mask, ptr @__mutate_mask
  %handle = call i32 (ptr, i32, ...) @open(ptr %file, i32 2)
  %size = mul i64 %slots, 16
  %table = call ptr @mmap(ptr null, i64 %size, i32 3, i32 1, i32 %handle, i64 0)
  %address = ptrtoint ptr %table to i64
  %failed = icmp eq i64 %address, -1
  br i1 %failed, label %off, label %mapped

mapped:
  store ptr %table, ptr @__mutate_table
  store atomic i32 3, ptr @__mutate_mode release, align 4
  ret void

mutant:
  %active.text = call ptr @getenv(ptr @__mutate_name_mutant)
  %none = icmp eq ptr %active.text, null
  br i1 %none, label %off, label %on

on:
  %active = call i64 @strtoull(ptr %active.text, ptr null, i32 10)
  store i64 %active, ptr @__mutate_active
  %limit.text = call ptr @getenv(ptr @__mutate_name_limit)
  %limit = call i64 @strtoull(ptr %limit.text, ptr null, i32 10)
  store i64 %limit, ptr @__mutate_left
  store atomic i32 2, ptr @__mutate_mode release, align 4
  ret void

off:
  store atomic i32 1, ptr @__mutate_mode release, align 4
  ret void
}
