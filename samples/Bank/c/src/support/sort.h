#ifndef SUPPORT_SORT_H
#define SUPPORT_SORT_H

#include <stddef.h>
#include <stdint.h>

typedef int (*Compare)(const void *left, const void *right);

// Sorts an array and keeps the order of equal items, which qsort does not promise.
void stable_sort(void *items, size_t count, size_t item_size, Compare compare);

// Below, equal to or above 0, as left is to right.
int compare_numbers(int64_t left, int64_t right);

#endif
