namespace Bank.Application.IntegrationTests.Journeys

open System
open System.Globalization
open Bank.Application
open Bank.Application.IntegrationTests
open Bank.Domain
open Xunit

/// Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
/// and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
/// the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.
type ProductJourneyTests() =
    let bank = EmptyBankFixture()

    let desk code = Product.forCode code bank.Services

    let termOf code =
        match code with
        | "TER11"
        | "PER12"
        | "CAR7"
        | "CRE10" -> 36
        | "MOR8" -> 66
        | _ -> 0

    let openContract code (customer: Customer) amount =
        (desk code).Open(Request.create customer.Id amount (termOf code))
        |> Outcome.value

    let entries (contract: ProductContract) =
        bank.Ports.Ledger.ForAccount contract.AccountId

    let money (amount: decimal) =
        amount.ToString("F2", CultureInfo.InvariantCulture)

    let statement contract =
        entries contract
        |> List.map (fun entry -> $"{entry.Description} {money entry.SignedAmount}")
        |> List.sort

    static member Products = TheoryData<string>(BankServices.ProductCodes)

    [<Theory>]
    [<InlineData("SAV7", 1000000, 0, 0)>]
    [<InlineData("CHE8", 250000, 0, 0)>]
    [<InlineData("TER11", 2000000, 3, 120)>]
    [<InlineData("REW7", 100000, 0, 0)>]
    [<InlineData("MOR8", 1500000, 60, 360)>]
    [<InlineData("PER12", 75000, 6, 96)>]
    [<InlineData("CAR7", 120000, 12, 84)>]
    [<InlineData("CRE10", 25000, 1, 36)>]
    [<InlineData("PAY8", 500000, 0, 0)>]
    [<InlineData("FRA5", 10000000, 0, 0)>]
    [<InlineData("FOR15", 1000000, 0, 0)>]
    [<InlineData("COM10", 10000000, 0, 0)>]
    member _.``A request over the limits is told every reason``
        (code: string)
        (maxAmount: int)
        (minTerm: int)
        (maxTerm: int)
        =
        let refusals request =
            (desk code).Open request |> Outcome.errors

        let texts errors =
            errors |> List.map (fun error -> $"{error.Code}: {error.Message}")

        let over =
            {
                CustomerId = Guid.Empty
                Amount = decimal maxAmount + 0.01m
                TermMonths = maxTerm + 1
                Currency = "XYZ"
                Purpose = Some(String('x', 201))
            }

        Assert.Equal<string list>(
            [
                "customer.required: A customer is required."
                $"amount.max: The amount may not exceed {maxAmount}."
                $"term.range: The term must be {minTerm} to {maxTerm} months."
                "currency.unsupported: The currency is not supported."
                "purpose.length: The purpose is too long."
            ],
            texts (refusals over)
        )

        let under = Request.create (Guid.NewGuid()) 0m (minTerm - 1)

        Assert.Equal<string list>(
            [
                "The amount must be positive."
                $"The term must be {minTerm} to {maxTerm} months."
            ],
            refusals under |> List.map _.Message
        )

        // The limits themselves are allowed; what is wrong here is only the customer.
        for term in [ minTerm; maxTerm ] do
            let atLimit =
                { Request.create (Guid.NewGuid()) (decimal maxAmount) term with
                    Purpose = Some(String('x', 200))
                }

            Assert.Equal<string list>([ "customer.notFound: customer was not found." ], texts (refusals atLimit))

    [<Theory; MemberData(nameof ProductJourneyTests.Products)>]
    member _.``Customers the product is not for are told why``(code: string) =
        let refusals (customer: Customer) =
            (desk code).Open(Request.create customer.Id 1000m (termOf code))
            |> Outcome.errors

        let abroad = bank.NewCustomer(country = "PT")

        Assert.Equal<DomainError list>(
            [
                DomainError.create "customer.notEligible" "The customer may not hold this product."
            ],
            refusals abroad
        )

        let highRisk = bank.NewCustomer(segment = Segment.Business, income = 60000m)
        Assert.Equal(RiskRating.High, highRisk.Risk)

        Assert.Equal<DomainError list>(
            [ DomainError.create "review.required" "The request needs a manual review." ],
            refusals highRisk
        )

        Assert.Equal(0m, (desk code).Portfolio())

    [<Theory>]
    [<InlineData("SAV7", "10,000.00 | 2.03 % | silver | open-ended | active")>]
    [<InlineData("CHE8", "10,000.00 | 0.28 % | silver | open-ended | active")>]
    [<InlineData("TER11", "10,000.00 | 3.13 % | silver | 3 years | active")>]
    [<InlineData("REW7", "10,000.00 | 0.98 % | silver | open-ended | active")>]
    [<InlineData("MOR8", "10,000.00 | 3.40 % | silver | 5 years 6 months | active")>]
    [<InlineData("PER12", "10,000.00 | 6.40 % | silver | 3 years | active")>]
    [<InlineData("CAR7", "10,000.00 | 5.00 % | silver | 3 years | active")>]
    [<InlineData("CRE10", "10,000.00 | 14.90 % | silver | 3 years | active")>]
    member _.``A contract is shown and announced`` (code: string) (expected: string) =
        let customer = bank.NewCustomer(income = 9000m)
        let contract = openContract code customer 10000m

        let reference =
            $"{code}-{contract.Id.ToString().Substring(0, 8).ToUpperInvariant()}"

        Assert.Equal<string list>([ $"{reference} | {expected}" ], (desk code).Show contract.StartsOn [ contract ])

        let sent = Assert.Single bank.Notifications.Sent
        let rate = expected.Split(" | ")[1]
        Assert.Equal<Map<string, string>>(Map [ "amount", "10000.00"; "rate", rate; "tier", "Silver" ], sent.Values)

    [<Theory; MemberData(nameof ProductJourneyTests.Products)>]
    member _.``The portfolio adds up contracts and tiers``(code: string) =
        let retail = bank.NewCustomer(income = 9000m)
        let premier = bank.NewCustomer(segment = Segment.Premier, income = 9000m)
        let small = openContract code retail 600m
        let other = openContract code retail 700m
        let silver = openContract code premier 800m
        let desk = desk code
        Assert.Equal(2100m, desk.Portfolio())
        Assert.Equal<(ProductTier * int) list>([ ProductTier.Bronze, 2; ProductTier.Silver, 1 ], desk.TierMix())

        let amounts =
            desk.Show small.StartsOn [ small; silver; other ]
            |> List.map (fun line -> line.Split(" | ")[1])

        Assert.Equal<string list>([ "800.00"; "700.00"; "600.00" ], amounts)
        let dayBefore = small.StartsOn.AddDays -1
        Assert.EndsWith("pending", List.head (desk.Show dayBefore [ small ]), StringComparison.Ordinal)

    [<Theory; MemberData(nameof ProductJourneyTests.Products)>]
    member _.``Month end passes over frozen accounts``(code: string) =
        let customer = bank.NewCustomer(income = 9000m)
        let frozen = openContract code customer 1000m
        let active = openContract code customer 1000m

        // Month end goes by start date: the frozen account has to come first to show that the next one still has its turn.
        let contracts = bank.Ports.Contracts |> List.find (fun c -> c.Product = code)

        contracts.Add
            { frozen with
                StartsOn = frozen.StartsOn.AddDays -1
            }

        (bank.Account frozen.AccountId).Freeze()
        let before = entries frozen

        let result = (desk code).MonthEnd(DateOnly(2026, 6, 30))

        Assert.Equal((code, 1), (result.Product, result.Contracts))
        Assert.Equal(before.Length, (entries frozen).Length)
        Assert.Equal((bank.Account active.AccountId).Balance, entries active |> List.sumBy _.SignedAmount)

    [<Theory>]
    [<InlineData("SAV7",
                 "Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00; 0.75/4.00, 0.87/4.00")>]
    [<InlineData("CHE8",
                 "Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00; 0.05/0.00, 0.18/0.00")>]
    [<InlineData("TER11",
                 "Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00; 1.25/5.00, 1.37/5.00")>]
    [<InlineData("REW7",
                 "Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00; 0.25/0.00, 0.38/0.00")>]
    [<InlineData("MOR8",
                 "Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25; 16.86/3.25, 16.86/3.21")>]
    [<InlineData("PER12",
                 "Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75; 30.83/5.75, 30.83/5.61")>]
    [<InlineData("CAR7",
                 "Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58; 30.20/4.58, 30.20/4.47")>]
    [<InlineData("CRE10",
                 "Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83; 34.86/12.83, 34.86/12.55")>]
    [<InlineData("PAY8",
                 "Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50; 0.00/0.60, 0.00/0.60")>]
    [<InlineData("FRA5", "Cash -400.00, Funding 1000.00; 0.00/0.00, 0.00/0.00")>]
    [<InlineData("FOR15",
                 "Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00; 0.00/1.60, 0.00/1.60")>]
    [<InlineData("COM10",
                 "Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00; 0.00/0.40, 0.00/0.40")>]
    member _.``The ledger tells the whole story`` (code: string) (expected: string) =
        let customer = bank.NewCustomer(income = 9000m)
        let contract = openContract code customer 1000m

        // Refused for the loans, whose accounts hold nothing to withdraw.
        bank.Services.Accounts.Withdraw(contract.AccountId, 400m, "Cash") |> ignore

        let totals =
            [ DateOnly(2026, 6, 30); DateOnly(2028, 7, 31) ]
            |> List.map (fun monthEnd ->
                let result = (desk code).MonthEnd monthEnd
                $"{money result.Credited}/{money result.Charged}")
            |> String.concat ", "

        let story = statement contract |> String.concat ", "
        Assert.Equal(expected, $"{story}; {totals}")
