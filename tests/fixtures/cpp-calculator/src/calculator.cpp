#include "calculator.hpp"

#include <algorithm>
#include <sstream>

namespace calculator {

static_assert(square(3) == 9, "square works while compiling");

namespace {
constexpr int kSize = 2 + 2;
const int kLargest = std::max(10, 99);
}  // namespace

bool Account::withdraw(Amount amount) {
    if (amount <= 0 || amount > balance_) {
        return false;
    }

    balance_ -= amount;
    return true;
}

std::string join(const std::string& a, const std::string& b) {
    std::ostringstream out;
    out << a << '-' << b;
    return a.empty() ? a + b : out.str();
}

std::optional<int> parse(const std::string& text) {
    int digits[kSize] = {};
    int count = 0;
    for (char c : text) {
        if (c == ' ') {
            continue;
        }

        if (c < '0' || c > '9' || count == kSize) {
            return std::nullopt;
        }

        digits[count++] = c - '0';
    }

    int value = 0;
    for (int i = 0; i < count; ++i) {
        value = value * 10 + digits[i];
    }

    return std::min(value, kLargest);
}

}  // namespace calculator
