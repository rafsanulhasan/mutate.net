#include "bank/domain/products/foreign_exchange_policy.hpp"

#include <algorithm>
#include <array>
#include <string_view>

namespace bank::domain::products {
namespace {

constexpr std::array<std::string_view, 4> countries{"NL", "BE", "DE", "FR"};

}  // namespace

bool ForeignExchangePolicy::is_eligible(const Customer& customer, Date today) {
    const int age = customer.age_on(today);
    if (age < min_age || age > max_age) {
        return false;
    }

    if (customer.risk == RiskRating::prohibited) {
        return false;
    }

    return std::ranges::find(countries, customer.country) != countries.end();
}

ProductTier ForeignExchangePolicy::tier_for(const Customer& customer, Amount amount) {
    switch (customer.segment) {
        case Segment::premier:
            return amount >= Amount{30'000'00} ? ProductTier::gold : ProductTier::silver;
        case Segment::business:
            return amount >= Amount{60'000'00} ? ProductTier::gold : ProductTier::silver;
        default:
            return amount >= Amount{7'500'00} ? ProductTier::silver : ProductTier::bronze;
    }
}

Rate ForeignExchangePolicy::tier_discount(ProductTier tier) {
    switch (tier) {
        case ProductTier::gold:
            return Rate{10'000};  // 1.00 %
        case ProductTier::silver:
            return Rate{5'000};  // 0.50 %
        default:
            return Rate{0};
    }
}

bool ForeignExchangePolicy::needs_manual_review(const Customer& customer, Amount amount) {
    return customer.risk == RiskRating::high || (customer.risk == RiskRating::medium && amount > Amount{90'000'00});
}

}  // namespace bank::domain::products
