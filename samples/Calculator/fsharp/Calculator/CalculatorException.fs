namespace Calculator

/// An expression or operation the calculator cannot work out; the message is meant for its user.
[<Sealed>]
type CalculatorException(message: string) =
    inherit System.Exception(message)
