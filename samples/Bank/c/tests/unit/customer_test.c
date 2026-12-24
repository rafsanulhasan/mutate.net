#include "domain/customer.h"

#include <string.h>

#include "check.h"
#include "domain/iban.h"
#include "domain/status.h"

TEST(age_counts_full_years)
{
    const struct {
        Date born;
        int age;
    } cases[] = {{date_new(2000, 6, 15), 26}, {date_new(2000, 6, 16), 25}, {date_new(2008, 6, 15), 18}, {date_new(2008, 6, 16), 17}};

    Date today = date_new(2026, 6, 15);
    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        Customer customer = {.id = id_new(), .name = "A", .date_of_birth = cases[i].born, .country = "NL"};
        CHECK_INT(customer_age_on(&customer, today), cases[i].age);
        CHECK_INT(customer_is_adult_on(&customer, today), cases[i].age >= 18);
    }
}

TEST(business_customers_are_labelled)
{
    Customer customer = {.id = id_new(), .name = "Acme", .date_of_birth = date_new(2000, 1, 1), .country = "NL", .segment = SEGMENT_BUSINESS};
    char name[40];
    customer_display_name(&customer, name, sizeof name);
    CHECK_TEXT(name, "Acme (business)");
}

TEST(iban_round_trip)
{
    static const struct {
        const char *country;
        const char *bank;
        int64_t number;
    } cases[] = {{"NL", "ABNA", 417164300}, {"DE", "DEUT", 123456789}};

    for (size_t i = 0; i < COUNT_OF(cases); i++) {
        char iban[IBAN_SIZE];
        iban_new(iban, cases[i].country, cases[i].bank, cases[i].number);
        CHECK(strncmp(iban, cases[i].country, 2) == 0);
        CHECK(iban_is_valid(iban));

        char *last = iban + strlen(iban) - 1;
        *last = *last == '0' ? '1' : '0';
        CHECK(!iban_is_valid(iban));
    }
}

TEST(invalid_ibans)
{
    CHECK(!iban_is_valid(""));
    CHECK(!iban_is_valid("NL12"));
    CHECK(!iban_is_valid("NL91 ABNA 0417 1643 0!"));
}

TEST(refusals_carry_errors)
{
    Errors errors = {0};
    CHECK(!errors_have_code(&errors, "thing.notFound"));
    CHECK_INT(refuse_not_found(&errors, "thing"), BANK_REFUSED);
    CHECK(errors_have_code(&errors, "thing.notFound"));
    CHECK_INT(refuse(&errors, "other", "Other."), BANK_REFUSED);
    CHECK(!errors_have_code(&errors, "thing.notFound"));
}
