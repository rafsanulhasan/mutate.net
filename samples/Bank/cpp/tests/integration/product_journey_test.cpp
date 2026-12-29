#include <gmock/gmock.h>

#include <algorithm>
#include <chrono>
#include <format>
#include <map>
#include <memory>
#include <string>
#include <vector>

#include "bank/domain/text.hpp"
#include "fixture.hpp"
#include "product.hpp"

// Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
// and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
// the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.

namespace bank::testing {
namespace {

using application::MonthEndResult;
using application::ProductContract;
using application::ProductRequest;
using domain::Amount;
using domain::Customer;
using domain::Error;
using domain::make_date;
using domain::ProductTier;
using domain::Segment;
using domain::Uuid;
using ::testing::ElementsAre;
using ::testing::EndsWith;
using ::testing::HasSubstr;
using ::testing::TestWithParam;
using ::testing::Values;
using ::testing::ValuesIn;

int term_of(const std::string& code) {
    if (code == "TER11" || code == "PER12" || code == "CAR7" || code == "CRE10") {
        return 36;
    }

    return code == "MOR8" ? 66 : 0;
}

/// A bank with nothing in it, and the desk of one product.
struct Desk {
    explicit Desk(const std::string& product_code) : code(product_code), product(product_for(code, fixture.bank)) {}

    ProductContract open(const Customer& customer, Amount amount) {
        return product->open({customer.id, amount, term_of(code), "EUR", ""}).value();
    }

    std::string code;
    Fixture fixture = Fixture::empty();
    std::unique_ptr<Product> product;
};

struct LimitsCase {
    std::string code;
    Amount max_amount;
    int min_term;
    int max_term;
};

class LimitsJourney : public TestWithParam<LimitsCase> {};

TEST_P(LimitsJourney, ARequestOverTheLimitsIsToldEveryReason) {
    const auto& [code, max_amount, min_term, max_term] = GetParam();
    Desk desk(code);
    const Error term_range{"term.range", std::format("The term must be {} to {} months.", min_term, max_term)};

    const auto over = desk.product->open({Uuid{}, max_amount + Amount{1}, max_term + 1, "XYZ", std::string(201, 'x')});
    EXPECT_THAT(over.errors(), ElementsAre(Error{"customer.required", "A customer is required."},
                                           Error{"amount.max", std::format("The amount may not exceed {}.", max_amount.units / 100)},
                                           term_range, Error{"currency.unsupported", "The currency is not supported."},
                                           Error{"purpose.length", "The purpose is too long."}));

    const auto under = desk.product->open({Uuid::random(), Amount{0}, min_term - 1, "EUR", ""});
    EXPECT_THAT(under.errors(), ElementsAre(Error{"amount.positive", "The amount must be positive."}, term_range));

    // The limits themselves are allowed; what is wrong here is only the customer.
    for (const int term : {min_term, max_term}) {
        const auto unknown = desk.product->open({Uuid::random(), max_amount, term, "EUR", std::string(200, 'x')});
        EXPECT_THAT(unknown.errors(), ElementsAre(Error{"customer.notFound", "customer was not found."}));
    }
}

INSTANTIATE_TEST_SUITE_P(Products, LimitsJourney,
                         Values(LimitsCase{"SAV7", Amount{1'000'000'00}, 0, 0},
                                LimitsCase{"CHE8", Amount{250'000'00}, 0, 0},
                                LimitsCase{"TER11", Amount{2'000'000'00}, 3, 120},
                                LimitsCase{"REW7", Amount{100'000'00}, 0, 0},
                                LimitsCase{"MOR8", Amount{1'500'000'00}, 60, 360},
                                LimitsCase{"PER12", Amount{75'000'00}, 6, 96},
                                LimitsCase{"CAR7", Amount{120'000'00}, 12, 84},
                                LimitsCase{"CRE10", Amount{25'000'00}, 1, 36},
                                LimitsCase{"PAY8", Amount{500'000'00}, 0, 0},
                                LimitsCase{"FRA5", Amount{10'000'000'00}, 0, 0},
                                LimitsCase{"FOR15", Amount{1'000'000'00}, 0, 0},
                                LimitsCase{"COM10", Amount{10'000'000'00}, 0, 0}));

class ProductJourney : public TestWithParam<std::string> {
protected:
    Desk desk{GetParam()};
};

INSTANTIATE_TEST_SUITE_P(Products, ProductJourney, ValuesIn(product_codes()));

TEST_P(ProductJourney, CustomersTheProductIsNotForAreToldWhy) {
    const Customer abroad = desk.fixture.new_customer({.country = "PT"});
    ProductRequest request{abroad.id, Amount{1'000'00}, term_of(desk.code), "EUR", ""};
    EXPECT_THAT(desk.product->open(request).errors(),
                ElementsAre(Error{"customer.notEligible", "The customer may not hold this product."}));

    const Customer high_risk = desk.fixture.new_customer({.segment = Segment::business, .monthly_income = Amount{60'000'00}});
    EXPECT_EQ(high_risk.risk, domain::RiskRating::high);
    request.customer_id = high_risk.id;
    EXPECT_THAT(desk.product->open(request).errors(),
                ElementsAre(Error{"review.required", "The request needs a manual review."}));
    EXPECT_EQ(desk.product->portfolio(), Amount{0});
}

TEST_P(ProductJourney, ThePortfolioAddsUpContractsAndTiers) {
    const Customer retail = desk.fixture.new_customer({.monthly_income = Amount{9'000'00}});
    const Customer premier = desk.fixture.new_customer({.segment = Segment::premier, .monthly_income = Amount{9'000'00}});
    const ProductContract small = desk.open(retail, Amount{600'00});
    const ProductContract other = desk.open(retail, Amount{700'00});
    const ProductContract silver = desk.open(premier, Amount{800'00});
    EXPECT_EQ(desk.product->portfolio(), Amount{2'100'00});
    EXPECT_EQ(desk.product->tier_mix(), (std::map<ProductTier, int>{{ProductTier::bronze, 2}, {ProductTier::silver, 1}}));

    EXPECT_THAT(desk.product->show(small.starts_on, {small, silver, other}),
                ElementsAre(HasSubstr(" | 800.00 | "), HasSubstr(" | 700.00 | "),
                            HasSubstr(" | 600.00 | ")));
    EXPECT_THAT(desk.product->show(small.starts_on - std::chrono::days{1}, {small}), ElementsAre(EndsWith("pending")));
}

TEST_P(ProductJourney, MonthEndPassesOverFrozenAccounts) {
    const Customer customer = desk.fixture.new_customer({.monthly_income = Amount{9'000'00}});
    const ProductContract frozen = desk.open(customer, Amount{1'000'00});
    const ProductContract open = desk.open(customer, Amount{1'000'00});
    Bank& bank = desk.fixture.bank;

    // Month end goes by start date: the frozen account has to come first to show that the next one still has its turn.
    ProductContract earlier = frozen;
    earlier.starts_on = frozen.starts_on - std::chrono::days{1};
    bank.contracts.at(desk.code).add(earlier);
    bank.account_repository.get(frozen.account_id)->freeze();
    const auto before = bank.ledger.for_account(frozen.account_id).size();

    const MonthEndResult result = desk.product->apply_month_end(make_date(2026, 6, 30));
    EXPECT_EQ(result.product, desk.code);
    EXPECT_EQ(result.contracts, 1);
    EXPECT_EQ(bank.ledger.for_account(frozen.account_id).size(), before);
    EXPECT_EQ(bank.account_repository.get(open.account_id)->balance(), desk.fixture.booked_on(open.account_id));
}

struct ViewCase {
    std::string code;
    std::string rate;
    std::string rest;
};

class ViewJourney : public TestWithParam<ViewCase> {};

TEST_P(ViewJourney, AContractIsShownAndAnnounced) {
    const auto& [code, rate, rest] = GetParam();
    Desk desk(code);
    const ProductContract contract =
        desk.open(desk.fixture.new_customer({.monthly_income = Amount{9'000'00}}), Amount{10'000'00});
    const std::string id = domain::to_upper(contract.id.to_string().substr(0, 8));
    EXPECT_THAT(desk.product->show(contract.starts_on, {contract}),
                ElementsAre(std::format("{}-{} | 10,000.00 | {} | {}", code, id, rate, rest)));

    const auto sent = desk.fixture.bank.notifications.sent();
    ASSERT_EQ(sent.size(), 1);
    EXPECT_EQ(sent[0].values, (std::map<std::string, std::string>{{"amount", "10000.00"}, {"rate", rate}, {"tier", "Silver"}}));
}

INSTANTIATE_TEST_SUITE_P(Products, ViewJourney,
                         Values(ViewCase{"SAV7", "2.03 %", "silver | open-ended | active"},
                                ViewCase{"CHE8", "0.28 %", "silver | open-ended | active"},
                                ViewCase{"TER11", "3.13 %", "silver | 3 years | active"},
                                ViewCase{"REW7", "0.98 %", "silver | open-ended | active"},
                                ViewCase{"MOR8", "3.40 %", "silver | 5 years 6 months | active"},
                                ViewCase{"PER12", "6.40 %", "silver | 3 years | active"},
                                ViewCase{"CAR7", "5.00 %", "silver | 3 years | active"},
                                ViewCase{"CRE10", "14.90 %", "silver | 3 years | active"}));

struct LedgerCase {
    std::string code;
    std::vector<std::string> bookings;
    std::vector<std::string> totals;
};

class LedgerJourney : public TestWithParam<LedgerCase> {};

TEST_P(LedgerJourney, TheLedgerTellsTheWholeStory) {
    const auto& [code, bookings, totals] = GetParam();
    Desk desk(code);
    const ProductContract contract =
        desk.open(desk.fixture.new_customer({.monthly_income = Amount{9'000'00}}), Amount{1'000'00});

    // A loan account has nothing to withdraw, so this is refused there.
    (void)desk.fixture.bank.accounts.withdraw(contract.account_id, Amount{400'00}, "Cash");

    std::vector<std::string> booked_totals;
    for (const domain::Date month_end : {make_date(2026, 6, 30), make_date(2028, 7, 31)}) {
        const MonthEndResult result = desk.product->apply_month_end(month_end);
        booked_totals.push_back(std::format("{}/{}", to_string(result.credited), to_string(result.charged)));
    }

    std::vector<std::string> lines;
    for (const domain::LedgerEntry& entry : desk.fixture.bank.ledger.for_account(contract.account_id)) {
        lines.push_back(std::format("{} {}", entry.description, to_string(entry.signed_amount())));
    }

    std::ranges::sort(lines);
    EXPECT_EQ(lines, bookings);
    EXPECT_EQ(booked_totals, totals);
}

INSTANTIATE_TEST_SUITE_P(
    Products, LedgerJourney,
    Values(LedgerCase{"SAV7",
                       {"Cash -400.00", "Monthly fee -4.00", "Monthly fee -4.00", "Monthly interest 0.75",
                        "Monthly interest 0.87", "Opening deposit 1000.00"},
                       {"0.75/4.00", "0.87/4.00"}},
           LedgerCase{"CHE8",
                       {"Cash -400.00", "Monthly interest 0.05", "Monthly interest 0.18", "Opening deposit 1000.00"},
                       {"0.05/0.00", "0.18/0.00"}},
           LedgerCase{"TER11",
                       {"Cash -400.00", "Monthly fee -5.00", "Monthly fee -5.00", "Monthly interest 1.25",
                        "Monthly interest 1.37", "Opening deposit 1000.00"},
                       {"1.25/5.00", "1.37/5.00"}},
           LedgerCase{"REW7",
                       {"Cash -400.00", "Monthly interest 0.25", "Monthly interest 0.38", "Opening deposit 1000.00"},
                       {"0.25/0.00", "0.38/0.00"}},
           LedgerCase{"MOR8",
                       {"Instalment received 16.86", "Instalment received 16.86", "Loan disbursement -1000.00",
                        "Loan interest -3.21", "Loan interest -3.25"},
                       {"16.86/3.25", "16.86/3.21"}},
           LedgerCase{"PER12",
                       {"Instalment received 30.83", "Instalment received 30.83", "Loan disbursement -1000.00",
                        "Loan interest -5.61", "Loan interest -5.75"},
                       {"30.83/5.75", "30.83/5.61"}},
           LedgerCase{"CAR7",
                       {"Instalment received 30.20", "Instalment received 30.20", "Loan disbursement -1000.00",
                        "Loan interest -4.47", "Loan interest -4.58"},
                       {"30.20/4.58", "30.20/4.47"}},
           LedgerCase{"CRE10",
                       {"Instalment received 34.86", "Instalment received 34.86", "Loan disbursement -1000.00",
                        "Loan interest -12.55", "Loan interest -12.83"},
                       {"34.86/12.83", "34.86/12.55"}},
           LedgerCase{"PAY8",
                       {"Cash -400.00", "Funding 1000.00", "Monthly service charge -0.60", "Monthly service charge -0.60",
                        "Set-up charge -1.50"},
                       {"0.00/0.60", "0.00/0.60"}},
           LedgerCase{"FRA5",
                       {"Cash -400.00", "Funding 1000.00"},
                       {"0.00/0.00", "0.00/0.00"}},
           LedgerCase{"FOR15",
                       {"Cash -400.00", "Funding 1000.00", "Monthly service charge -1.60", "Monthly service charge -1.60",
                        "Set-up charge -4.00"},
                       {"0.00/1.60", "0.00/1.60"}},
           LedgerCase{"COM10",
                       {"Cash -400.00", "Funding 1000.00", "Monthly service charge -0.40", "Monthly service charge -0.40",
                        "Set-up charge -1.00"},
                       {"0.00/0.40", "0.00/0.40"}}));

}  // namespace
}  // namespace bank::testing
