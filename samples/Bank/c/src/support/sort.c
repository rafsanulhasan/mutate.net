#include "support/sort.h"

#include <stdlib.h>
#include <string.h>

#include "support/memory.h"

void stable_sort(void *items, size_t count, size_t item_size, Compare compare)
{
    char *array = items;
    char *moved = allocate(1, item_size);
    for (size_t i = 1; i < count; i++) {
        size_t place = i;
        while (place > 0 && compare(array + (place - 1) * item_size, array + i * item_size) > 0) {
            place--;
        }

        memcpy(moved, array + i * item_size, item_size);
        memmove(array + (place + 1) * item_size, array + place * item_size, (i - place) * item_size);
        memcpy(array + place * item_size, moved, item_size);
    }

    free(moved);
}

int compare_numbers(int64_t left, int64_t right)
{
    return (left > right) - (left < right);
}
