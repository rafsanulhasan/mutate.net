#include "calculator/number_bases.h"

#include <ctype.h>
#include <stdbool.h>
#include <string.h>

#include "calculator/arithmetic.h"

static const char digits[] = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

static CalcStatus require_base(int base, CalcError *error)
{
    if (base < 2 || base > 36) {
        return calc_fail(error, "the base must be 2 to 36");
    }

    return CALC_OK;
}

CalcStatus calc_format_base(int64_t value, int base, char text[BASE_TEXT_SIZE], CalcError *error)
{
    if (require_base(base, error) != CALC_OK) {
        return CALC_FAILED;
    }

    if (value == 0) {
        strcpy(text, "0");
        return CALC_OK;
    }

    // The digits come out last to first, so they are written from the end of the buffer.
    char buffer[BASE_TEXT_SIZE] = "";
    char *start = buffer + BASE_TEXT_SIZE - 1;
    for (uint64_t rest = (uint64_t)calc_absolute(value); rest > 0; rest /= (uint64_t)base) {
        *--start = digits[rest % (uint64_t)base];
    }

    if (value < 0) {
        *--start = '-';
    }

    strcpy(text, start);
    return CALC_OK;
}

CalcStatus calc_parse_base(const char *text, int base, int64_t *result, CalcError *error)
{
    if (require_base(base, error) != CALC_OK) {
        return CALC_FAILED;
    }

    bool negative = text[0] == '-';
    const char *rest = negative ? text + 1 : text;
    if (*rest == '\0') {
        return calc_fail(error, "a number needs digits");
    }

    int64_t value = 0;
    for (; *rest != '\0'; rest++) {
        char c = (char)toupper((unsigned char)*rest);
        const char *found = strchr(digits, c);
        if (found == NULL || found - digits >= base) {
            return calc_fail(error, "'%c' is not a digit in base %d", c, base);
        }

        value = value * base + (found - digits);
    }

    *result = negative ? -value : value;
    return CALC_OK;
}
