#include "support/memory.h"

#include <stdlib.h>
#include <string.h>

static void *require_memory(void *memory)
{
    if (memory == NULL) {
        abort();
    }

    return memory;
}

void *allocate(size_t count, size_t item_size)
{
    // One more item, because calloc may return NULL for none.
    return require_memory(calloc(count + 1, item_size));
}

void *grow(void *items, size_t count, size_t *capacity, size_t item_size)
{
    if (count < *capacity) {
        return items;
    }

    *capacity = count * 2 + 8;
    return require_memory(realloc(items, *capacity * item_size));
}

char *copy_text(const char *text)
{
    size_t size = strlen(text) + 1;
    return memcpy(allocate(size, 1), text, size);
}
