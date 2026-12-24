#include "bank/application/contract.hpp"

namespace bank::application {

domain::Date ProductContract::ends_on() const {
    if (term_months == 0) {
        return domain::max_date;
    }

    return domain::add_months(starts_on, term_months);
}

}  // namespace bank::application
