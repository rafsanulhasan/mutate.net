#include "memory.h"

#include <stdlib.h>
#include <string.h>

static void *require_memory(void *memory)
{
    if (memory == NULL) {
        abort();
    }

    return memory;
}

void *grow(void *items, size_t count, size_t *capacity, size_t item_size)
{
    if (count < *capacity) {
        return items;
    }

    *capacity = count * 2 + 8;
    return require_memory(realloc(items, *capacity * item_size));
}

void *copy_items(const void *items, size_t count, size_t item_size)
{
    void *copy = require_memory(malloc(count * item_size));
    memcpy(copy, items, count * item_size);
    return copy;
}

char *copy_text(const char *text, size_t length)
{
    char *copy = require_memory(malloc(length + 1));
    memcpy(copy, text, length);
    copy[length] = '\0';
    return copy;
}
