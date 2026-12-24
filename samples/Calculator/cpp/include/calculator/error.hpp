#pragma once

#include <stdexcept>

namespace calculator {

/// An expression or operation the calculator cannot work out; the message is meant for its user.
class Error : public std::runtime_error {
public:
    using std::runtime_error::runtime_error;
};

}  // namespace calculator
