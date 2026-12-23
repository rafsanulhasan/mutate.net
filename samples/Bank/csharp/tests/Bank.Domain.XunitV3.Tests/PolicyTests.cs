using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class PolicyTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Customer Person(int birthYear, string country, RiskRating risk = RiskRating.Low, Segment segment = Segment.Retail) =>
        new(Guid.NewGuid(), "P", new DateOnly(birthYear, 1, 1), country, risk, segment, 3000m);

    [Fact]
    public void Savings_eligibility()
    {
        Assert.True(Products.SavingsPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.SavingsPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.SavingsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.SavingsPolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "10000", ProductTier.Gold)]
    [InlineData(Segment.Business, "10000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "2500", ProductTier.Silver)]
    [InlineData(Segment.Retail, "2499", ProductTier.Bronze)]
    public void Savings_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.SavingsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Checking_eligibility()
    {
        Assert.True(Products.CheckingPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.CheckingPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.CheckingPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.CheckingPolicy.IsEligible(Person(2011, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "20000", ProductTier.Gold)]
    [InlineData(Segment.Business, "20000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "5000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "4999", ProductTier.Bronze)]
    public void Checking_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.CheckingPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void TermDeposit_eligibility()
    {
        Assert.True(Products.TermDepositPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.TermDepositPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.TermDepositPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.TermDepositPolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "30000", ProductTier.Gold)]
    [InlineData(Segment.Business, "30000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "7500", ProductTier.Silver)]
    [InlineData(Segment.Retail, "7499", ProductTier.Bronze)]
    public void TermDeposit_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.TermDepositPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Rewards_eligibility()
    {
        Assert.True(Products.RewardsPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.RewardsPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.RewardsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.RewardsPolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "40000", ProductTier.Gold)]
    [InlineData(Segment.Business, "40000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "10000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "9999", ProductTier.Bronze)]
    public void Rewards_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.RewardsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Mortgage_eligibility()
    {
        Assert.True(Products.MortgagePolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.MortgagePolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.MortgagePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.MortgagePolicy.IsEligible(Person(2006, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "10000", ProductTier.Gold)]
    [InlineData(Segment.Business, "10000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "2500", ProductTier.Silver)]
    [InlineData(Segment.Retail, "2499", ProductTier.Bronze)]
    public void Mortgage_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.MortgagePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void PersonalLoan_eligibility()
    {
        Assert.True(Products.PersonalLoanPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.PersonalLoanPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.PersonalLoanPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.PersonalLoanPolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "20000", ProductTier.Gold)]
    [InlineData(Segment.Business, "20000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "5000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "4999", ProductTier.Bronze)]
    public void PersonalLoan_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.PersonalLoanPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void CarLoan_eligibility()
    {
        Assert.True(Products.CarLoanPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.CarLoanPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.CarLoanPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.CarLoanPolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "30000", ProductTier.Gold)]
    [InlineData(Segment.Business, "30000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "7500", ProductTier.Silver)]
    [InlineData(Segment.Retail, "7499", ProductTier.Bronze)]
    public void CarLoan_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.CarLoanPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void CreditCard_eligibility()
    {
        Assert.True(Products.CreditCardPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.CreditCardPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.CreditCardPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.CreditCardPolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "40000", ProductTier.Gold)]
    [InlineData(Segment.Business, "40000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "10000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "9999", ProductTier.Bronze)]
    public void CreditCard_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.CreditCardPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Payments_eligibility()
    {
        Assert.True(Products.PaymentsPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.PaymentsPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.PaymentsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.PaymentsPolicy.IsEligible(Person(2011, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "10000", ProductTier.Gold)]
    [InlineData(Segment.Business, "10000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "2500", ProductTier.Silver)]
    [InlineData(Segment.Retail, "2499", ProductTier.Bronze)]
    public void Payments_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.PaymentsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Fraud_eligibility()
    {
        Assert.True(Products.FraudPolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.FraudPolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.FraudPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "20000", ProductTier.Gold)]
    [InlineData(Segment.Business, "20000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "5000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "4999", ProductTier.Bronze)]
    public void Fraud_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.FraudPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void ForeignExchange_eligibility()
    {
        Assert.True(Products.ForeignExchangePolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.ForeignExchangePolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.ForeignExchangePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
        Assert.False(Products.ForeignExchangePolicy.IsEligible(Person(2009, "NL"), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "30000", ProductTier.Gold)]
    [InlineData(Segment.Business, "30000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "7500", ProductTier.Silver)]
    [InlineData(Segment.Retail, "7499", ProductTier.Bronze)]
    public void ForeignExchange_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.ForeignExchangePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Compliance_eligibility()
    {
        Assert.True(Products.CompliancePolicy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.CompliancePolicy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.CompliancePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
    }

    [Theory]
    [InlineData(Segment.Premier, "40000", ProductTier.Gold)]
    [InlineData(Segment.Business, "40000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "10000", ProductTier.Silver)]
    [InlineData(Segment.Retail, "9999", ProductTier.Bronze)]
    public void Compliance_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.CompliancePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
}
