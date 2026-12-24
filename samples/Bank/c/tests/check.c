#include "check.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int failures;

void check_true(bool holds, const char *what, const char *file, int line)
{
    if (!holds) {
        failures++;
        fprintf(stderr, "%s:%d: %s does not hold\n", file, line, what);
    }
}

void check_required(bool holds, const char *what, const char *file, int line)
{
    check_true(holds, what, file, line);
    if (!holds) {
        exit(EXIT_FAILURE);
    }
}

void check_int(long long got, long long want, const char *what, const char *file, int line)
{
    if (got != want) {
        failures++;
        fprintf(stderr, "%s:%d: %s is %lld, want %lld\n", file, line, what, got, want);
    }
}

void check_number(double got, double want, const char *what, const char *file, int line)
{
    // Written this way round so that NaN fails too.
    if (!(got == want)) {
        failures++;
        fprintf(stderr, "%s:%d: %s is %.17g, want %.17g\n", file, line, what, got, want);
    }
}

void check_text(const char *got, const char *want, const char *what, const char *file, int line)
{
    if (strcmp(got, want) != 0) {
        failures++;
        fprintf(stderr, "%s:%d: %s is \"%s\", want \"%s\"\n", file, line, what, got, want);
    }
}

int check_main(int argc, char **argv, const CheckTest *tests, size_t count)
{
    size_t ran = 0;
    for (size_t i = 0; i < count; i++) {
        if (argc < 2 || strcmp(argv[1], tests[i].name) == 0) {
            tests[i].run();
            ran++;
        }
    }

    if (ran == 0) {
        fprintf(stderr, "no test is named %s\n", argv[1]);
        return EXIT_FAILURE;
    }

    printf("%zu tests, %d failures\n", ran, failures);
    return failures == 0 ? EXIT_SUCCESS : EXIT_FAILURE;
}
