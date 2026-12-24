#include <time.h>

#include "infrastructure/stores.h"

Moment clock_now(const Clock *clock)
{
    if (clock->fixed_now == 0) {
        struct timespec now;
        timespec_get(&now, TIME_UTC);
        return (Moment)now.tv_sec * 1000 + now.tv_nsec / 1000000;
    }

    return clock->fixed_now;
}

Date clock_today(const Clock *clock)
{
    return date_of(clock_now(clock));
}
