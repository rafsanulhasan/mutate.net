module MeterFSharp.Scale

let add (a: int) (b: int) = a + b

#if BROWSER
let pixels (points: int) = points * 3
#else
let dots (points: int) = points - 3
#endif
