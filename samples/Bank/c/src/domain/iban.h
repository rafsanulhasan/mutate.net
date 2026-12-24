#ifndef DOMAIN_IBAN_H
#define DOMAIN_IBAN_H

#include <stdbool.h>
#include <stdint.h>

// The most characters of an IBAN, and the end of the text.
#define IBAN_SIZE 35

// Builds an account number in IBAN form, from a country of 2 letters and a bank of up to 10.
void iban_new(char iban[IBAN_SIZE], const char *country, const char *bank, int64_t number);

// Checks the length, the characters and the check digits; spaces are ignored.
bool iban_is_valid(const char *iban);

#endif
