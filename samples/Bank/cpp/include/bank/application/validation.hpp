#pragma once

#include <functional>
#include <string>
#include <utility>
#include <vector>

#include "bank/domain/result.hpp"

namespace bank::application {

/// A list of rules over a request; each broken rule is an error with a code.
template <class Request>
class Validator {
public:
    /// An error for each rule the request breaks.
    domain::Errors validate(const Request& request) const {
        domain::Errors errors;
        for (const Rule& rule : rules_) {
            if (!rule.holds(request)) {
                errors.push_back(rule.error);
            }
        }

        return errors;
    }

    bool is_valid(const Request& request) const { return validate(request).empty(); }

protected:
    Validator() = default;

    void rule_for(std::function<bool(const Request&)> holds, std::string code, std::string message) {
        rules_.push_back({std::move(holds), {std::move(code), std::move(message)}});
    }

private:
    struct Rule {
        std::function<bool(const Request&)> holds;
        domain::Error error;
    };

    std::vector<Rule> rules_;
};

}  // namespace bank::application
