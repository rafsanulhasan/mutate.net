namespace FsCalculator

/// A price list with discounts: lists, records and pipelines.
module Pricing =
    type Item = { Name: string; Price: decimal; Quantity: int }

    let defaultTags = [ "new"; "sale" ]

    let lineTotal item = item.Price * decimal item.Quantity

    let total items = items |> List.sumBy lineTotal

    let discount (amount: decimal) =
        if amount >= 100.0m then amount * 0.1m else 0.0m

    let label item =
        if item.Quantity > 1 then item.Name + " x" + string item.Quantity else item.Name

    let greeting name = "Hello, " + name

    let isFree item = item.Price = 0.0m

    let describe items =
        match items with
        | [] -> "empty"
        | [ _ ] -> "one item"
        | _ -> sprintf "%d items" (List.length items)

    let expensive threshold items =
        items |> List.filter (fun i -> i.Price > threshold) |> List.map (fun i -> i.Name)

    let fullName (first: string) (last: string) = first + " " + last

    let joinCodes (a: string) (b: string) = a + b
