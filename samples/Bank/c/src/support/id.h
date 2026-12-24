#ifndef SUPPORT_ID_H
#define SUPPORT_ID_H

#include <stdbool.h>
#include <stdint.h>

#include "support/text.h"

// The id of a record: 16 bytes; all zero means none.
typedef struct {
    uint8_t bytes[16];
} Id;

// A new random id. The samples need unique ids, not ones that are hard to guess.
Id id_new(void);

bool id_is_none(Id id);

bool id_equals(Id left, Id right);

// Below, equal to or above 0, as left is to right.
int id_compare(Id left, Id right);

// The first 8 hexadecimal digits, in capitals.
ShortText id_short_text(Id id);

#endif
