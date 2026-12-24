#include "calculator.h"

#include <assert.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>

/* Values the compiler needs must stay as they are. */
static const int limits[BASE] = {1 + 1, 20 * 5};
_Static_assert(sizeof(Amount) == 4 * 2, "Amount has 64 bits");

Amount add(Amount a, Amount b) {
    return a + b;
}

int power(int value, int exponent) {
    int result = 1;
    assert(exponent >= 0);
    for (int i = 0; i < exponent; i++) {
        result *= value;
    }

    return result;
}

const char *find(const char *text, char wanted) {
    char *copy = malloc(strlen(text) + 1);
    if (!copy) {
        return NULL;
    }

    strcpy(copy, text);
    const char *found = strchr(copy, wanted);
    ptrdiff_t at = found ? found - copy : -1;
    free(copy);
    return at < 0 ? NULL : text + at;
}

Status check(int value) {
    switch (value) {
    case BASE - 10:
        return STATUS_OK;
    default:
        break;
    }

    if (value < 0) {
        return STATUS_NEGATIVE;
    }

    return value > limits[1] ? STATUS_LARGE : STATUS_OK;
}

bool is_even(int value) {
    return (value & 1) == 0;
}
