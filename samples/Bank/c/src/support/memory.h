#ifndef SUPPORT_MEMORY_H
#define SUPPORT_MEMORY_H

#include <stddef.h>

// These end the program when there is no memory left, so callers need no check.

// Memory for some items, all zero; the caller frees it.
void *allocate(size_t count, size_t item_size);

// Makes room for one more item in a growable array, and returns the array.
void *grow(void *items, size_t count, size_t *capacity, size_t item_size);

// Copies a text; the caller frees the copy.
char *copy_text(const char *text);

#endif
