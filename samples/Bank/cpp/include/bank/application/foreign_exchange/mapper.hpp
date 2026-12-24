#pragma once

#include <string>
#include <vector>

#include "bank/application/contract.hpp"

namespace bank::application::foreign_exchange {

/// A contract as text, for a screen or a letter.
struct View {
    std::string reference;
    std::string amount;
    std::string rate;
    std::string tier;
    std::string term;
    std::string status;
};

/// Writes out a contract as it stands today.
View to_view(const ProductContract& contract, domain::Date today);

/// Writes out contracts, the largest first.
std::vector<View> to_views(std::vector<ProductContract> contracts, domain::Date today);

}  // namespace bank::application::foreign_exchange
