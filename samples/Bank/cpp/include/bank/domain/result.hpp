#pragma once

#include <algorithm>
#include <optional>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace bank::domain {

/// A validation or business error, by code.
struct Error {
    std::string code;
    std::string message;

    /// Says that something was not found.
    static Error not_found(const std::string& what) { return {what + ".notFound", what + " was not found."}; }

    friend bool operator==(const Error&, const Error&) = default;
};

/// Every rule a request breaks.
using Errors = std::vector<Error>;

/// The outcome of an operation that can fail on business rules: a value, or errors.
template <class T>
class [[nodiscard]] Result {
public:
    Result(T value) : value_(std::move(value)) {}
    Result(Error error) : errors_{std::move(error)} {}
    Result(Errors errors) : errors_(std::move(errors)) {}

    bool is_success() const { return errors_.empty(); }
    explicit operator bool() const { return is_success(); }

    /// The value; throws std::bad_optional_access after a failure.
    const T& value() const { return value_.value(); }
    const T& operator*() const { return value(); }
    const T* operator->() const { return &value(); }

    const Errors& errors() const { return errors_; }

    bool has_error(std::string_view code) const {
        return std::ranges::any_of(errors_, [code](const Error& error) { return error.code == code; });
    }

    /// Changes the value, or passes the errors on.
    template <class Function>
    auto map(Function function) const -> Result<decltype(function(std::declval<const T&>()))> {
        if (!is_success()) {
            return errors_;
        }

        return function(value());
    }

private:
    std::optional<T> value_;
    Errors errors_;
};

}  // namespace bank::domain
