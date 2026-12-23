package products_test

import (
	"fmt"
	"testing"

	"github.com/google/uuid"

	"example.com/bank/domain"
	"example.com/bank/domain/products"
)

var today = domain.NewDate(2026, 6, 15)

type policy interface {
	IsEligible(customer domain.Customer, today domain.Date) bool
	TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier
}

type eligibility struct {
	birthYear int
	country   string
	risk      domain.RiskRating
	want      bool
}

type tier struct {
	segment domain.Segment
	amount  domain.Amount
	want    domain.ProductTier
}

func person(birthYear int, country string, risk domain.RiskRating, segment domain.Segment) domain.Customer {
	return domain.Customer{
		ID:            uuid.New(),
		Name:          "P",
		DateOfBirth:   domain.NewDate(birthYear, 1, 1),
		Country:       country,
		Risk:          risk,
		Segment:       segment,
		MonthlyIncome: 3_000_00,
	}
}

func wantEligibility(t *testing.T, policy policy, tests []eligibility) {
	t.Helper()
	for _, tt := range tests {
		if got := policy.IsEligible(person(tt.birthYear, tt.country, tt.risk, domain.SegmentRetail), today); got != tt.want {
			t.Errorf("born in %d, from %s, %s risk: got %t, want %t", tt.birthYear, tt.country, tt.risk, got, tt.want)
		}
	}
}

func wantTiers(t *testing.T, policy policy, tests []tier) {
	t.Helper()
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s %s", tt.segment, tt.amount), func(t *testing.T) {
			if got := policy.TierFor(person(1980, "NL", domain.RiskLow, tt.segment), tt.amount); got != tt.want {
				t.Errorf("got %s, want %s", got, tt.want)
			}
		})
	}
}

func TestSavingsEligibility(t *testing.T) {
	wantEligibility(t, products.SavingsPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestSavingsTiers(t *testing.T) {
	wantTiers(t, products.SavingsPolicy{}, []tier{
		{domain.SegmentPremier, 10_000_00, domain.TierGold},
		{domain.SegmentBusiness, 10_000_00, domain.TierSilver},
		{domain.SegmentRetail, 2_500_00, domain.TierSilver},
		{domain.SegmentRetail, 2_499_00, domain.TierBronze},
	})
}

func TestCheckingEligibility(t *testing.T) {
	wantEligibility(t, products.CheckingPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2011, "NL", domain.RiskLow, false},
	})
}

func TestCheckingTiers(t *testing.T) {
	wantTiers(t, products.CheckingPolicy{}, []tier{
		{domain.SegmentPremier, 20_000_00, domain.TierGold},
		{domain.SegmentBusiness, 20_000_00, domain.TierSilver},
		{domain.SegmentRetail, 5_000_00, domain.TierSilver},
		{domain.SegmentRetail, 4_999_00, domain.TierBronze},
	})
}

func TestTermDepositEligibility(t *testing.T) {
	wantEligibility(t, products.TermDepositPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestTermDepositTiers(t *testing.T) {
	wantTiers(t, products.TermDepositPolicy{}, []tier{
		{domain.SegmentPremier, 30_000_00, domain.TierGold},
		{domain.SegmentBusiness, 30_000_00, domain.TierSilver},
		{domain.SegmentRetail, 7_500_00, domain.TierSilver},
		{domain.SegmentRetail, 7_499_00, domain.TierBronze},
	})
}

func TestRewardsEligibility(t *testing.T) {
	wantEligibility(t, products.RewardsPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestRewardsTiers(t *testing.T) {
	wantTiers(t, products.RewardsPolicy{}, []tier{
		{domain.SegmentPremier, 40_000_00, domain.TierGold},
		{domain.SegmentBusiness, 40_000_00, domain.TierSilver},
		{domain.SegmentRetail, 10_000_00, domain.TierSilver},
		{domain.SegmentRetail, 9_999_00, domain.TierBronze},
	})
}

func TestMortgageEligibility(t *testing.T) {
	wantEligibility(t, products.MortgagePolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2006, "NL", domain.RiskLow, false},
	})
}

func TestMortgageTiers(t *testing.T) {
	wantTiers(t, products.MortgagePolicy{}, []tier{
		{domain.SegmentPremier, 10_000_00, domain.TierGold},
		{domain.SegmentBusiness, 10_000_00, domain.TierSilver},
		{domain.SegmentRetail, 2_500_00, domain.TierSilver},
		{domain.SegmentRetail, 2_499_00, domain.TierBronze},
	})
}

func TestPersonalLoanEligibility(t *testing.T) {
	wantEligibility(t, products.PersonalLoanPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestPersonalLoanTiers(t *testing.T) {
	wantTiers(t, products.PersonalLoanPolicy{}, []tier{
		{domain.SegmentPremier, 20_000_00, domain.TierGold},
		{domain.SegmentBusiness, 20_000_00, domain.TierSilver},
		{domain.SegmentRetail, 5_000_00, domain.TierSilver},
		{domain.SegmentRetail, 4_999_00, domain.TierBronze},
	})
}

func TestCarLoanEligibility(t *testing.T) {
	wantEligibility(t, products.CarLoanPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestCarLoanTiers(t *testing.T) {
	wantTiers(t, products.CarLoanPolicy{}, []tier{
		{domain.SegmentPremier, 30_000_00, domain.TierGold},
		{domain.SegmentBusiness, 30_000_00, domain.TierSilver},
		{domain.SegmentRetail, 7_500_00, domain.TierSilver},
		{domain.SegmentRetail, 7_499_00, domain.TierBronze},
	})
}

func TestCreditCardEligibility(t *testing.T) {
	wantEligibility(t, products.CreditCardPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestCreditCardTiers(t *testing.T) {
	wantTiers(t, products.CreditCardPolicy{}, []tier{
		{domain.SegmentPremier, 40_000_00, domain.TierGold},
		{domain.SegmentBusiness, 40_000_00, domain.TierSilver},
		{domain.SegmentRetail, 10_000_00, domain.TierSilver},
		{domain.SegmentRetail, 9_999_00, domain.TierBronze},
	})
}

func TestPaymentsEligibility(t *testing.T) {
	wantEligibility(t, products.PaymentsPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2011, "NL", domain.RiskLow, false},
	})
}

func TestPaymentsTiers(t *testing.T) {
	wantTiers(t, products.PaymentsPolicy{}, []tier{
		{domain.SegmentPremier, 10_000_00, domain.TierGold},
		{domain.SegmentBusiness, 10_000_00, domain.TierSilver},
		{domain.SegmentRetail, 2_500_00, domain.TierSilver},
		{domain.SegmentRetail, 2_499_00, domain.TierBronze},
	})
}

func TestFraudEligibility(t *testing.T) {
	wantEligibility(t, products.FraudPolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
	})
}

func TestFraudTiers(t *testing.T) {
	wantTiers(t, products.FraudPolicy{}, []tier{
		{domain.SegmentPremier, 20_000_00, domain.TierGold},
		{domain.SegmentBusiness, 20_000_00, domain.TierSilver},
		{domain.SegmentRetail, 5_000_00, domain.TierSilver},
		{domain.SegmentRetail, 4_999_00, domain.TierBronze},
	})
}

func TestForeignExchangeEligibility(t *testing.T) {
	wantEligibility(t, products.ForeignExchangePolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
		{2009, "NL", domain.RiskLow, false},
	})
}

func TestForeignExchangeTiers(t *testing.T) {
	wantTiers(t, products.ForeignExchangePolicy{}, []tier{
		{domain.SegmentPremier, 30_000_00, domain.TierGold},
		{domain.SegmentBusiness, 30_000_00, domain.TierSilver},
		{domain.SegmentRetail, 7_500_00, domain.TierSilver},
		{domain.SegmentRetail, 7_499_00, domain.TierBronze},
	})
}

func TestComplianceEligibility(t *testing.T) {
	wantEligibility(t, products.CompliancePolicy{}, []eligibility{
		{1980, "NL", domain.RiskLow, true},
		{1980, "PT", domain.RiskLow, false},
		{1980, "NL", domain.RiskProhibited, false},
	})
}

func TestComplianceTiers(t *testing.T) {
	wantTiers(t, products.CompliancePolicy{}, []tier{
		{domain.SegmentPremier, 40_000_00, domain.TierGold},
		{domain.SegmentBusiness, 40_000_00, domain.TierSilver},
		{domain.SegmentRetail, 10_000_00, domain.TierSilver},
		{domain.SegmentRetail, 9_999_00, domain.TierBronze},
	})
}
