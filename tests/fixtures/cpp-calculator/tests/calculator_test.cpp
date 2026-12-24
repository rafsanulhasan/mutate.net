#include "calculator.hpp"

#include <iostream>

#define CHECK(...)                                                      \
    if (!(__VA_ARGS__)) {                                               \
        std::cerr << __FILE__ << ':' << __LINE__ << ": " #__VA_ARGS__ "\n"; \
        return 1;                                                       \
    }

using namespace calculator;

int main(int, char** argv) {
    const std::string name = argv[1];
    if (name == "add") {
        CHECK(square(4) == 16);
    } else if (name == "sum") {
        CHECK(sum(std::vector<int>{1, 2, 3}) == 6);
        CHECK(sum(std::vector<std::string>{"a", "b"}) == "ab");
    } else if (name == "account") {
        Account account(20);
        CHECK(account.withdraw(5));
        CHECK(account.balance() == 15);
        CHECK(!account.withdraw(50));
        CHECK(Account(-1).balance() == 0);
    } else if (name == "text") {
        CHECK(join("a", "b") == "a-b");
        CHECK(join("", "b") == "b");
        CHECK(parse("4 2") == 42);
        CHECK(parse("x") == std::nullopt);
        CHECK(parse("12345") == std::nullopt);
    }

    return 0;
}
