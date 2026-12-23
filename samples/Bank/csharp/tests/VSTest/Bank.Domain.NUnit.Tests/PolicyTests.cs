using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class PolicyTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Customer Person(int birthYear, string country, RiskRating risk = RiskRating.Low, Segment segment = Segment.Retail) =>
        new(Guid.NewGuid(), "P", new DateOnly(birthYear, 1, 1), country, risk, segment, 3000m);

    [Test]
    public void Savings_eligibility()
    {
        Assert.That(Products.SavingsPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.SavingsPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.SavingsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.SavingsPolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "10000", ProductTier.Gold)]
    [TestCase(Segment.Business, "10000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "2500", ProductTier.Silver)]
    [TestCase(Segment.Retail, "2499", ProductTier.Bronze)]
    public void Savings_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.SavingsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void Checking_eligibility()
    {
        Assert.That(Products.CheckingPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.CheckingPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.CheckingPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.CheckingPolicy.IsEligible(Person(2011, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "20000", ProductTier.Gold)]
    [TestCase(Segment.Business, "20000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "5000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "4999", ProductTier.Bronze)]
    public void Checking_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.CheckingPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void TermDeposit_eligibility()
    {
        Assert.That(Products.TermDepositPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.TermDepositPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.TermDepositPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.TermDepositPolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "30000", ProductTier.Gold)]
    [TestCase(Segment.Business, "30000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "7500", ProductTier.Silver)]
    [TestCase(Segment.Retail, "7499", ProductTier.Bronze)]
    public void TermDeposit_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.TermDepositPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void Rewards_eligibility()
    {
        Assert.That(Products.RewardsPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.RewardsPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.RewardsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.RewardsPolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "40000", ProductTier.Gold)]
    [TestCase(Segment.Business, "40000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "10000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "9999", ProductTier.Bronze)]
    public void Rewards_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.RewardsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void Mortgage_eligibility()
    {
        Assert.That(Products.MortgagePolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.MortgagePolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.MortgagePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.MortgagePolicy.IsEligible(Person(2006, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "10000", ProductTier.Gold)]
    [TestCase(Segment.Business, "10000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "2500", ProductTier.Silver)]
    [TestCase(Segment.Retail, "2499", ProductTier.Bronze)]
    public void Mortgage_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.MortgagePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void PersonalLoan_eligibility()
    {
        Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.PersonalLoanPolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "20000", ProductTier.Gold)]
    [TestCase(Segment.Business, "20000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "5000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "4999", ProductTier.Bronze)]
    public void PersonalLoan_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.PersonalLoanPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void CarLoan_eligibility()
    {
        Assert.That(Products.CarLoanPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.CarLoanPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.CarLoanPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.CarLoanPolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "30000", ProductTier.Gold)]
    [TestCase(Segment.Business, "30000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "7500", ProductTier.Silver)]
    [TestCase(Segment.Retail, "7499", ProductTier.Bronze)]
    public void CarLoan_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.CarLoanPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void CreditCard_eligibility()
    {
        Assert.That(Products.CreditCardPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.CreditCardPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.CreditCardPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.CreditCardPolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "40000", ProductTier.Gold)]
    [TestCase(Segment.Business, "40000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "10000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "9999", ProductTier.Bronze)]
    public void CreditCard_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.CreditCardPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void Payments_eligibility()
    {
        Assert.That(Products.PaymentsPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.PaymentsPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.PaymentsPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.PaymentsPolicy.IsEligible(Person(2011, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "10000", ProductTier.Gold)]
    [TestCase(Segment.Business, "10000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "2500", ProductTier.Silver)]
    [TestCase(Segment.Retail, "2499", ProductTier.Bronze)]
    public void Payments_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.PaymentsPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void Fraud_eligibility()
    {
        Assert.That(Products.FraudPolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.FraudPolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.FraudPolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
    }

    [TestCase(Segment.Premier, "20000", ProductTier.Gold)]
    [TestCase(Segment.Business, "20000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "5000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "4999", ProductTier.Bronze)]
    public void Fraud_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.FraudPolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void ForeignExchange_eligibility()
    {
        Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
        Assert.That(Products.ForeignExchangePolicy.IsEligible(Person(2009, "NL"), Today), Is.False);
    }

    [TestCase(Segment.Premier, "30000", ProductTier.Gold)]
    [TestCase(Segment.Business, "30000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "7500", ProductTier.Silver)]
    [TestCase(Segment.Retail, "7499", ProductTier.Bronze)]
    public void ForeignExchange_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.ForeignExchangePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));

    [Test]
    public void Compliance_eligibility()
    {
        Assert.That(Products.CompliancePolicy.IsEligible(Person(1980, "NL"), Today), Is.True);
        Assert.That(Products.CompliancePolicy.IsEligible(Person(1980, "PT"), Today), Is.False);
        Assert.That(Products.CompliancePolicy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today), Is.False);
    }

    [TestCase(Segment.Premier, "40000", ProductTier.Gold)]
    [TestCase(Segment.Business, "40000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "10000", ProductTier.Silver)]
    [TestCase(Segment.Retail, "9999", ProductTier.Bronze)]
    public void Compliance_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.That(Products.CompliancePolicy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));
}
