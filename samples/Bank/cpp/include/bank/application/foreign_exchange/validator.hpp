#pragma once

#include "bank/application/contract.hpp"
#include "bank/application/validation.hpp"

namespace bank::application::foreign_exchange {

/// Checks a request for the product.
class Validator : public application::Validator<ProductRequest> {
public:
    Validator();
};

}  // namespace bank::application::foreign_exchange
