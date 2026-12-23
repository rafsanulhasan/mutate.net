namespace Calculator

[<RequireQualifiedAccess>]
type TokenKind =
    | Number
    | Name
    | Symbol
    | End

/// One piece of an expression, and where it starts.
[<Struct>]
type Token =
    {
        Kind: TokenKind
        Text: string
        Value: float
        Position: int
    }
