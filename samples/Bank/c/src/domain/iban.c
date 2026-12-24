#include "domain/iban.h"

#include <ctype.h>
#include <inttypes.h>
#include <stdio.h>
#include <string.h>

static bool is_letter(char c)
{
    return c >= 'A' && c <= 'Z';
}

static bool is_digit(char c)
{
    return c >= '0' && c <= '9';
}

static void to_upper(char *text)
{
    for (; *text != '\0'; text++) {
        *text = (char)toupper((unsigned char)*text);
    }
}

// Goes on with a remainder over the next characters. Letters are read as 10 to 35; the text holds nothing but capital
// letters and digits.
static int mod97(int remainder, const char *text, size_t length)
{
    for (size_t i = 0; i < length; i++) {
        if (is_letter(text[i])) {
            remainder = (remainder * 100 + text[i] - 'A' + 10) % 97;
        } else {
            remainder = (remainder * 10 + text[i] - '0') % 97;
        }
    }

    return remainder;
}

void iban_new(char iban[IBAN_SIZE], const char *country, const char *bank, int64_t number)
{
    char end[31];
    snprintf(iban, IBAN_SIZE, "%.2s00", country);
    snprintf(end, sizeof end, "%.10s%010" PRId64, bank, number);
    to_upper(iban);
    to_upper(end);
    int check = 98 - mod97(mod97(0, end, strlen(end)), iban, 4);
    iban[2] = (char)('0' + check / 10);
    iban[3] = (char)('0' + check % 10);
    strcat(iban, end);
}

bool iban_is_valid(const char *iban)
{
    char compact[IBAN_SIZE];
    size_t length = 0;
    for (; *iban != '\0'; iban++) {
        if (*iban == ' ') {
            continue;
        }

        char c = (char)toupper((unsigned char)*iban);
        if (length == IBAN_SIZE - 1 || (!is_letter(c) && !is_digit(c))) {
            return false;
        }

        compact[length++] = c;
    }

    if (length < 15) {
        return false;
    }

    return mod97(mod97(0, compact + 4, length - 4), compact, 4) == 1;
}
