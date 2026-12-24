#ifndef CALCULATOR_VARIABLES_H
#define CALCULATOR_VARIABLES_H

#include <stddef.h>

// A named value.
typedef struct {
    char *name;
    double value;
} Variable;

// The names an expression can use. Start with {0}, and free with variables_free.
typedef struct {
    Variable *items;
    size_t count;
    size_t capacity;
} Variables;

// The value of a name, or NULL. It is valid until the next variables_set.
const double *variables_find(const Variables *variables, const char *name);

// Adds or changes a variable; the name is copied.
void variables_set(Variables *variables, const char *name, double value);

void variables_free(Variables *variables);

#endif
