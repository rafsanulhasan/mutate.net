#pragma once

#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

#include "bank/domain/amount.hpp"

namespace bank::domain {

/// Whether the bank holds accounts in a currency.
bool is_supported_currency(std::string_view code);

/// The number of decimals amounts in a currency are rounded to.
int decimal_places(std::string_view code);

/// The supported currencies, in order.
std::vector<std::string> currencies();

/// Divides a number of cents and rounds half to even, to the places of the currency.
Amount round_to_currency(std::int64_t cents, std::int64_t divisor, std::string_view currency);

}  // namespace bank::domain
