namespace FsCalculator

/// Basic arithmetic, with the edge cases a test suite should pin down.
module Calculator =
    let add a b = a + b

    let subtract a b = a - b

    let multiply a b = a * b

    let divide a b =
        if b = 0 then invalidArg (nameof b) "Cannot divide by zero."
        a / b

    let isPositive x = x > 0

    let clamp low high x =
        if x < low then low
        elif x > high then high
        else x

    let sign x =
        if x > 0 then 1
        elif x < 0 then -1
        else 0

    let negate x = -x

    let isEven x = x % 2 = 0

    let bothPositive a b = a > 0 && b > 0

    let eitherZero a b = a = 0 || b = 0

    let isNotEmpty (s: string) = not (System.String.IsNullOrEmpty s)
