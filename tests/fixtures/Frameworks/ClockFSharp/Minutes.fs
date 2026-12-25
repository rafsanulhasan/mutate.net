module ClockFSharp.Minutes

let later (minute: int) (by: int) = minute + by

#if NET11_0_OR_GREATER
let newest () = 10 + 1
#else
let older () = 5 * 2
#endif
