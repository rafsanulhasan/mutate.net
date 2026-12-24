#pragma once

#include <optional>
#include <string>
#include <vector>

namespace calculator {

using Amount = long long;

constexpr int square(int value) {
    return value * value;
}

template <typename T>
T sum(const std::vector<T>& values) {
    T total{};
    for (const T& value : values) {
        total = total + value;
    }

    return total;
}

class Account {
public:
    explicit Account(Amount balance) : balance_(balance < 0 ? 0 : balance) {}

    bool withdraw(Amount amount);
    Amount balance() const { return balance_; }

private:
    Amount balance_;
};

std::string join(const std::string& a, const std::string& b);
std::optional<int> parse(const std::string& text);

}  // namespace calculator
