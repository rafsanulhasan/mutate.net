#include "bank/domain/customer.hpp"

namespace bank::domain {

std::string_view to_string(ProductTier tier) {
    switch (tier) {
        case ProductTier::bronze:
            return "Bronze";
        case ProductTier::silver:
            return "Silver";
        default:
            return "Gold";
    }
}

int Customer::age_on(Date today) const {
    int age = year_of(today) - year_of(date_of_birth);
    if (date_of_birth > add_years(today, -age)) {
        age--;
    }

    return age;
}

std::string Customer::display_name() const {
    return segment == Segment::business ? name + " (business)" : name;
}

}  // namespace bank::domain
