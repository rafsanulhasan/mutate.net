namespace Bank.Domain

/// A broken business rule.
type DomainException(message: string) =
    inherit System.Exception(message)
