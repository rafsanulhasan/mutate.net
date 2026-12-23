using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class PolicyTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Customer Person(int birthYear, string country, RiskRating risk = RiskRating.Low, Segment segment = Segment.Retail) =>
        new(Guid.NewGuid(), "P", new DateOnly(birthYear, 1, 1), country, risk, segment, 3000m);

    [Test]
    public async Task Savings_eligibility()
    {
        await Assert.That(Products.SavingsPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.SavingsPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.SavingsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.SavingsPolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "10000", ProductTier.Gold)]
    [Arguments(Segment.Business, "10000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "2500", ProductTier.Silver)]
    [Arguments(Segment.Retail, "2499", ProductTier.Bronze)]
    public async Task Savings_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.SavingsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task Checking_eligibility()
    {
        await Assert.That(Products.CheckingPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.CheckingPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.CheckingPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.CheckingPolicy.IsEligible(Person(2011, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "20000", ProductTier.Gold)]
    [Arguments(Segment.Business, "20000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "5000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "4999", ProductTier.Bronze)]
    public async Task Checking_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.CheckingPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task TermDeposit_eligibility()
    {
        await Assert.That(Products.TermDepositPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.TermDepositPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.TermDepositPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.TermDepositPolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "30000", ProductTier.Gold)]
    [Arguments(Segment.Business, "30000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "7500", ProductTier.Silver)]
    [Arguments(Segment.Retail, "7499", ProductTier.Bronze)]
    public async Task TermDeposit_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.TermDepositPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task Rewards_eligibility()
    {
        await Assert.That(Products.RewardsPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.RewardsPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.RewardsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.RewardsPolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "40000", ProductTier.Gold)]
    [Arguments(Segment.Business, "40000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "10000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "9999", ProductTier.Bronze)]
    public async Task Rewards_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.RewardsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task Mortgage_eligibility()
    {
        await Assert.That(Products.MortgagePolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.MortgagePolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.MortgagePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.MortgagePolicy.IsEligible(Person(2006, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "10000", ProductTier.Gold)]
    [Arguments(Segment.Business, "10000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "2500", ProductTier.Silver)]
    [Arguments(Segment.Retail, "2499", ProductTier.Bronze)]
    public async Task Mortgage_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.MortgagePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task PersonalLoan_eligibility()
    {
        await Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "20000", ProductTier.Gold)]
    [Arguments(Segment.Business, "20000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "5000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "4999", ProductTier.Bronze)]
    public async Task PersonalLoan_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.PersonalLoanPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task CarLoan_eligibility()
    {
        await Assert.That(Products.CarLoanPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.CarLoanPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.CarLoanPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.CarLoanPolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "30000", ProductTier.Gold)]
    [Arguments(Segment.Business, "30000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "7500", ProductTier.Silver)]
    [Arguments(Segment.Retail, "7499", ProductTier.Bronze)]
    public async Task CarLoan_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.CarLoanPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task CreditCard_eligibility()
    {
        await Assert.That(Products.CreditCardPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.CreditCardPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.CreditCardPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.CreditCardPolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "40000", ProductTier.Gold)]
    [Arguments(Segment.Business, "40000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "10000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "9999", ProductTier.Bronze)]
    public async Task CreditCard_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.CreditCardPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task Payments_eligibility()
    {
        await Assert.That(Products.PaymentsPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.PaymentsPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.PaymentsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.PaymentsPolicy.IsEligible(Person(2011, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "10000", ProductTier.Gold)]
    [Arguments(Segment.Business, "10000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "2500", ProductTier.Silver)]
    [Arguments(Segment.Retail, "2499", ProductTier.Bronze)]
    public async Task Payments_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.PaymentsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task Fraud_eligibility()
    {
        await Assert.That(Products.FraudPolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.FraudPolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.FraudPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "20000", ProductTier.Gold)]
    [Arguments(Segment.Business, "20000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "5000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "4999", ProductTier.Bronze)]
    public async Task Fraud_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.FraudPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task ForeignExchange_eligibility()
    {
        await Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
        await Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(2009, "NL"), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "30000", ProductTier.Gold)]
    [Arguments(Segment.Business, "30000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "7500", ProductTier.Silver)]
    [Arguments(Segment.Retail, "7499", ProductTier.Bronze)]
    public async Task ForeignExchange_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.ForeignExchangePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);

    [Test]
    public async Task Compliance_eligibility()
    {
        await Assert.That(Products.CompliancePolicy.IsEligible(Person(1980, "NL"), Today)).IsTrue();
        await Assert.That(Products.CompliancePolicy.IsEligible(Person(1980, "PT"), Today)).IsFalse();
        await Assert.That(Products.CompliancePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today)).IsFalse();
    }

    [Test]
    [Arguments(Segment.Premier, "40000", ProductTier.Gold)]
    [Arguments(Segment.Business, "40000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "10000", ProductTier.Silver)]
    [Arguments(Segment.Retail, "9999", ProductTier.Bronze)]
    public async Task Compliance_tiers(Segment segment, string amount, ProductTier expected) =>
        await Assert.That(Products.CompliancePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))).IsEqualTo(expected);
}
