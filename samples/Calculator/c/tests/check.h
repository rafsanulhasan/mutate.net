#ifndef CHECK_H
#define CHECK_H

#include <stdbool.h>
#include <stddef.h>

// A small test harness. TEST(name) starts a test; the program runs the test named by its argument, or all of them.
// CHECK macros report a failure and go on; REQUIRE ends the program, for checks the rest of a test depends on.

typedef struct {
    const char *name;
    void (*run)(void);
} CheckTest;

#define TEST(name) void test_##name(void)

#define CHECK(condition) check_true((condition), #condition, __FILE__, __LINE__)
#define REQUIRE(condition) check_required((condition), #condition, __FILE__, __LINE__)
#define CHECK_INT(got, want) check_int((got), (want), #got, __FILE__, __LINE__)
#define CHECK_NUMBER(got, want) check_number((got), (want), #got, __FILE__, __LINE__)
#define CHECK_TEXT(got, want) check_text((got), (want), #got, __FILE__, __LINE__)

#define COUNT_OF(array) (sizeof(array) / sizeof((array)[0]))

void check_true(bool holds, const char *what, const char *file, int line);
void check_required(bool holds, const char *what, const char *file, int line);
void check_int(long long got, long long want, const char *what, const char *file, int line);
void check_number(double got, double want, const char *what, const char *file, int line);
void check_text(const char *got, const char *want, const char *what, const char *file, int line);

int check_main(int argc, char **argv, const CheckTest *tests, size_t count);

#endif
