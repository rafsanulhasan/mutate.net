namespace Bank.Application.Reporting

open System
open Bank.Application
open Bank.Domain

type ExposureLine =
    {
        Product: string
        Contracts: int
        Amount: decimal
        AverageRate: decimal
    }

/// Portfolio figures across products, for management reports.
[<Sealed>]
type ReportingService(stores: IContractRepository list, customers: ICustomerRepository, clock: IClock) =
    let allContracts () =
        stores |> List.collect (fun store -> store.All())

    member _.Exposure() =
        [
            for store in stores |> List.sortBy _.Product do
                let active =
                    store.All() |> List.filter (fun contract -> contract.IsActiveOn clock.Today)

                if not active.IsEmpty then
                    let amount = active |> List.sumBy _.Amount

                    let weighted =
                        if amount = 0m then
                            0m
                        else
                            (active |> List.sumBy (fun contract -> contract.Rate * contract.Amount))
                            / amount

                    {
                        Product = store.Product
                        Contracts = active.Length
                        Amount = amount
                        AverageRate = Math.Round(weighted, 4)
                    }
        ]

    /// The amounts by risk rating; a contract of an unknown customer counts as high risk.
    member _.ExposureByRisk() =
        let risk =
            customers.All()
            |> List.map (fun customer -> customer.Id, customer.Risk)
            |> Map.ofList

        allContracts ()
        |> List.groupBy (fun contract -> risk |> Map.tryFind contract.CustomerId |> Option.defaultValue RiskRating.High)
        |> List.map (fun (rating, contracts) -> rating, contracts |> List.sumBy _.Amount)
        |> Map.ofList

    /// The customers with the largest amounts, largest first.
    member _.TopCustomers count =
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero count

        allContracts ()
        |> List.groupBy _.CustomerId
        |> List.map (fun (customer, contracts) -> customer, contracts |> List.sumBy _.Amount)
        |> List.sortBy fst
        |> List.sortByDescending snd
        |> List.truncate count
