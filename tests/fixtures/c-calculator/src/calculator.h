#ifndef CALCULATOR_H
#define CALCULATOR_H

#include <stdbool.h>
#include <stdint.h>

#define BASE (5 * 2)

typedef int64_t Amount;

typedef enum {
    STATUS_OK,
    STATUS_NEGATIVE,
    STATUS_LARGE = 1 << 3,
} Status;

Amount add(Amount a, Amount b);
int power(int value, int exponent);
const char *find(const char *text, char wanted);
Status check(int value);
bool is_even(int value);

#endif
