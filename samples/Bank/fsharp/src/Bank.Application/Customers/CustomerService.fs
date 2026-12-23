namespace Bank.Application.Customers

open System
open Bank.Application
open Bank.Domain

type RegisterCustomer =
    {
        Name: string
        DateOfBirth: DateOnly
        Country: string
        Segment: Segment
        MonthlyIncome: decimal
    }

module RegisterCustomerValidator =
    let private sanctionedCountries = Set [ "XX"; "ZZ" ]

    let validate (request: RegisterCustomer) =
        Validation.errors
            [
                Validation.rule "name.required" "A name is required." (not (String.IsNullOrWhiteSpace request.Name))
                Validation.rule "name.length" "The name is too long." (request.Name.Length <= 100)
                Validation.rule
                    "country.format"
                    "Use a two-letter country code."
                    (request.Country.Length = 2 && request.Country |> Seq.forall Char.IsUpper)
                Validation.rule
                    "country.sanctioned"
                    "The bank does not serve this country."
                    (not (sanctionedCountries.Contains request.Country))
                Validation.rule "income.negative" "The income cannot be negative." (request.MonthlyIncome >= 0m)
                Validation.rule "dob.range" "The date of birth is not plausible." (request.DateOfBirth.Year >= 1900)
            ]

/// Registers customers and keeps their risk rating.
[<Sealed>]
type CustomerService(customers: ICustomerRepository, accounts: IAccountRepository, clock: IClock) =
    static member InitialRisk(request: RegisterCustomer) =
        let countryPoints =
            match request.Country with
            | "NL"
            | "BE"
            | "DE"
            | "LU" -> 0
            | _ -> 2

        let segmentPoints = if request.Segment = Segment.Business then 1 else 0

        let incomePoints =
            if request.MonthlyIncome = 0m then 1
            elif request.MonthlyIncome > 50000m then 2
            else 0

        match countryPoints + segmentPoints + incomePoints with
        | 0 -> RiskRating.Low
        | 1
        | 2 -> RiskRating.Medium
        | _ -> RiskRating.High

    member _.Register(request: RegisterCustomer) : Outcome<Customer> =
        match RegisterCustomerValidator.validate request with
        | [] when request.DateOfBirth > clock.Today -> Outcome.fail "dob.future" "The date of birth is in the future."
        | [] ->
            let customer =
                {
                    Id = Guid.NewGuid()
                    Name = request.Name.Trim()
                    DateOfBirth = request.DateOfBirth
                    Country = request.Country
                    Risk = CustomerService.InitialRisk request
                    Segment = request.Segment
                    MonthlyIncome = request.MonthlyIncome
                }

            customers.Add customer
            Ok customer
        | errors -> Error errors

    member _.ReviewRisk customerId : Outcome<Customer> =
        match customers.Get customerId with
        | None -> Outcome.notFound "customer"
        | Some customer ->
            let held = accounts.ByCustomer customerId

            let overdrawn =
                held
                |> List.filter (fun account -> account.Balance < 0m)
                |> List.sumBy (fun account -> -account.Balance)

            let rating =
                if overdrawn > customer.MonthlyIncome * 3m && customer.Risk < RiskRating.High then
                    if customer.Risk = RiskRating.Low then
                        RiskRating.Medium
                    else
                        RiskRating.High
                elif overdrawn = 0m && held.Length >= 2 && customer.Risk = RiskRating.Medium then
                    RiskRating.Low
                else
                    customer.Risk

            let updated = { customer with Risk = rating }
            customers.Update updated
            Ok updated
