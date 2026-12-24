#include "support/id.h"

#include <stdio.h>
#include <string.h>
#include <time.h>

// The SplitMix64 generator.
static uint64_t next_random(void)
{
    static uint64_t state;
    if (state == 0) {
        struct timespec now;
        timespec_get(&now, TIME_UTC);
        state = (uint64_t)now.tv_sec * 1000000007U ^ (uint64_t)now.tv_nsec ^ (uint64_t)(uintptr_t)&now;
    }

    state += 0x9E3779B97F4A7C15U;
    uint64_t mixed = state;
    mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9U;
    mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBU;
    return mixed ^ (mixed >> 31);
}

Id id_new(void)
{
    uint64_t halves[2] = {next_random(), next_random()};
    Id id;
    memcpy(id.bytes, halves, sizeof id.bytes);
    return id;
}

bool id_is_none(Id id)
{
    return id_equals(id, (Id){0});
}

bool id_equals(Id left, Id right)
{
    return id_compare(left, right) == 0;
}

int id_compare(Id left, Id right)
{
    return memcmp(left.bytes, right.bytes, sizeof left.bytes);
}

ShortText id_short_text(Id id)
{
    ShortText result;
    snprintf(result.text, sizeof result.text, "%02X%02X%02X%02X", id.bytes[0], id.bytes[1], id.bytes[2], id.bytes[3]);
    return result;
}
