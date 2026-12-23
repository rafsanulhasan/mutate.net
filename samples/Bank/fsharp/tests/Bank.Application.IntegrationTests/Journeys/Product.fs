namespace Bank.Application.IntegrationTests.Journeys

open System
open Bank.Application
open Bank.Application.CarLoan
open Bank.Application.Checking
open Bank.Application.Compliance
open Bank.Application.CreditCard
open Bank.Application.ForeignExchange
open Bank.Application.Fraud
open Bank.Application.Mortgage
open Bank.Application.Payments
open Bank.Application.PersonalLoan
open Bank.Application.Rewards
open Bank.Application.Savings
open Bank.Application.TermDeposit
open Bank.Domain

/// One product through its public services, so that a journey can be told once and run for all twelve.
type Product =
    {
        Open: ProductRequest -> Outcome<ProductContract>
        Portfolio: unit -> decimal
        TierMix: unit -> (ProductTier * int) list
        MonthEnd: DateOnly -> MonthEndResult
        /// The contracts as customers see them.
        Show: DateOnly -> ProductContract list -> string list
    }

[<RequireQualifiedAccess>]
module Product =
    let private line reference amount rate tier term status =
        $"{reference} | {amount} | {rate} | {tier} | {term} | {status}"

    let private monthEnd (participant: IMonthEndParticipant) = participant.ApplyMonthEnd

    let private savings (service: SavingsService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in SavingsMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private checking (service: CheckingService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in CheckingMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private termDeposit (service: TermDepositService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in TermDepositMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private rewards (service: RewardsService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in RewardsMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private mortgage (service: MortgageService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in MortgageMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private personalLoan (service: PersonalLoanService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in PersonalLoanMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private carLoan (service: CarLoanService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in CarLoanMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private creditCard (service: CreditCardService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in CreditCardMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private payments (service: PaymentsService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in PaymentsMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private fraud (service: FraudService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in FraudMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private foreignExchange (service: ForeignExchangeService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in ForeignExchangeMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let private compliance (service: ComplianceService) =
        {
            Open = service.Open
            Portfolio = service.Portfolio
            TierMix = service.TierMix
            MonthEnd = monthEnd service
            Show =
                fun today contracts ->
                    [
                        for view in ComplianceMapper.toViews today contracts ->
                            line view.Reference view.Amount view.Rate view.Tier view.Term view.Status
                    ]
        }

    let forCode code (services: BankServices) =
        match code with
        | "SAV7" -> savings services.Savings
        | "CHE8" -> checking services.Checking
        | "TER11" -> termDeposit services.TermDeposit
        | "REW7" -> rewards services.Rewards
        | "MOR8" -> mortgage services.Mortgage
        | "PER12" -> personalLoan services.PersonalLoan
        | "CAR7" -> carLoan services.CarLoan
        | "CRE10" -> creditCard services.CreditCard
        | "PAY8" -> payments services.Payments
        | "FRA5" -> fraud services.Fraud
        | "FOR15" -> foreignExchange services.ForeignExchange
        | "COM10" -> compliance services.Compliance
        | _ -> invalidArg (nameof code) $"No such product: {code}"
