namespace Bank.Application.IntegrationTests.Core

open System
open Bank.Application.IntegrationTests
open Bank.Application.Transfers
open Bank.Domain
open Xunit

[<Collection("Bank")>]
type TransferServiceTests(bank: BankFixture) =
    let openAccounts sourceCurrency targetCurrency (balance: decimal) (owner: Customer) =
        let accounts = bank.Services.Accounts
        let source = accounts.Open(owner.Id, "CUR", sourceCurrency, 0m) |> Outcome.value
        let target = accounts.Open(owner.Id, "CUR", targetCurrency, 0m) |> Outcome.value

        if balance > 0m then
            accounts.Deposit(source.Id, balance, "funding") |> Outcome.value |> ignore

        source, target

    let openEuroAccounts balance =
        bank.NewCustomer() |> openAccounts "EUR" "EUR" balance

    let request source target amount reference =
        {
            From = source
            To = target
            Amount = amount
            Reference = reference
            Instant = false
        }

    let transfer source target amount reference =
        bank.Services.Transfers.Transfer(request source target amount reference)

    [<Fact>]
    member _.``A transfer moves the amount``() =
        let source, target = openEuroAccounts 1000m
        let receipt = transfer source.Id target.Id 300m "rent" |> Outcome.value
        Assert.Equal(700m, source.Balance)
        Assert.Equal(300m, target.Balance)
        Assert.Equal(0m, receipt.Fee)
        Assert.Equal(1m, receipt.Rate)

    [<Fact>]
    member _.``Instant transfers cost a fee``() =
        let source, target = openEuroAccounts 1000m

        let receipt =
            bank.Services.Transfers.Transfer
                { request source.Id target.Id 100m "now" with
                    Instant = true
                }
            |> Outcome.value

        Assert.Equal(0.50m, receipt.Fee)
        Assert.Equal(899.50m, source.Balance)

    [<Theory>]
    [<InlineData("EUR", "USD", "1000", "1086.96", "2.50")>]
    [<InlineData("GBP", "EUR", "200", "234.00", "2.00")>]
    [<InlineData("EUR", "JPY", "100", "16393", "2.00")>]
    member _.``Cross currency transfers convert and charge``
        (sourceCurrency: string)
        (targetCurrency: string)
        (amount: string)
        (credited: string)
        (fee: string)
        =
        let source, target =
            bank.NewCustomer() |> openAccounts sourceCurrency targetCurrency 5000m

        let receipt = transfer source.Id target.Id (decimal amount) "fx" |> Outcome.value
        Assert.Equal(decimal credited, target.Balance)
        Assert.Equal(decimal fee, receipt.Fee)

    [<Theory>]
    [<InlineData("")>]
    [<InlineData("   ")>]
    member _.``A reference is required``(reference: string) =
        let source, target = openEuroAccounts 0m

        Assert.True(
            transfer source.Id target.Id 1m reference
            |> Outcome.hasError "reference.invalid"
        )

    [<Fact>]
    member _.``Same account unknown account and insufficient funds are refused``() =
        let source, target = openEuroAccounts 50m
        Assert.True(transfer source.Id source.Id 1m "x" |> Outcome.hasError "transfer.sameAccount")

        Assert.True(
            transfer source.Id (Guid.NewGuid()) 1m "x"
            |> Outcome.hasError "account.notFound"
        )

        Assert.True(transfer source.Id target.Id 50.01m "x" |> Outcome.hasError "funds.insufficient")
        Assert.True(transfer source.Id target.Id 0m "x" |> Outcome.hasError "amount.positive")

    [<Fact>]
    member _.``An amount that converts to nothing is refused``() =
        let source, target = bank.NewCustomer() |> openAccounts "JPY" "EUR" 100m
        Assert.True(transfer source.Id target.Id 0.50m "fx" |> Outcome.hasError "amount.tooSmall")
        Assert.Equal(100m, source.Balance)

    [<Fact>]
    member _.``Large transfers of high risk customers need review``() =
        let source, target =
            bank.NewCustomer(country = "PT", income = 0m) |> openAccounts "EUR" "EUR" 20000m

        Assert.True(transfer source.Id target.Id 15000m "big" |> Outcome.hasError "transfer.review")
        Assert.True((transfer source.Id target.Id 14999m "big").IsOk)

    [<Fact>]
    member _.``A batch runs instant transfers first and smallest first``() =
        let source, target = openEuroAccounts 100m
        let request = request source.Id target.Id

        let results =
            bank.Services.Transfers.Batch [ request 60m "a"; { request 30m "b" with Instant = true }; request 50m "c" ]

        Assert.Equal<bool list>([ true; true; false ], results |> List.map _.IsOk)
        Assert.Equal(19.50m, source.Balance)
