/// The currencies the bank holds accounts in.
module Bank.Domain.Currencies

let private places =
    Map [ "EUR", 2; "USD", 2; "GBP", 2; "CHF", 2; "JPY", 0; "SEK", 2 ]

let isSupported code = Map.containsKey code places

let decimalPlaces code =
    places |> Map.tryFind code |> Option.defaultValue 2

let all = places |> Map.keys |> List.ofSeq
