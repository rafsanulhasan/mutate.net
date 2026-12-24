#ifndef CALCULATOR_MEMORY_H
#define CALCULATOR_MEMORY_H

#include <stddef.h>

// These end the program when there is no memory left, so callers need no check.

// Makes room for one more item in a growable array, and returns the array.
void *grow(void *items, size_t count, size_t *capacity, size_t item_size);

// Copies an array; the caller frees the copy.
void *copy_items(const void *items, size_t count, size_t item_size);

// Copies part of a text; the caller frees the copy.
char *copy_text(const char *text, size_t length);

#endif
