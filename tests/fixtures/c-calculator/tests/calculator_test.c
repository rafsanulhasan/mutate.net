#include "calculator.h"

#include <stdio.h>
#include <string.h>

#define CHECK(condition)                                                       \
    do {                                                                       \
        if (!(condition)) {                                                    \
            fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition);    \
            return 1;                                                          \
        }                                                                      \
    } while (0)

int main(int argc, char **argv) {
    const char *name = argc > 1 ? argv[1] : "";
    if (strcmp(name, "add") == 0) {
        CHECK(add(2, 3) == 5);
    } else if (strcmp(name, "power") == 0) {
        CHECK(power(2, 3) == 8);
        CHECK(power(7, 0) == 1);
    } else if (strcmp(name, "find") == 0) {
        const char *text = "abc";
        CHECK(find(text, 'c') == text + 2);
        CHECK(find(text, 'x') == NULL);
    } else if (strcmp(name, "status") == 0) {
        CHECK(check(0) == STATUS_OK);
        CHECK(check(-5) == STATUS_NEGATIVE);
        CHECK(check(500) == STATUS_LARGE);
    } else {
        return 2;
    }

    return 0;
}
