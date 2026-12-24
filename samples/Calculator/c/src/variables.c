#include "calculator/variables.h"

#include <stdlib.h>
#include <string.h>

#include "memory.h"

static Variable *find(const Variables *variables, const char *name)
{
    for (size_t i = 0; i < variables->count; i++) {
        if (strcmp(variables->items[i].name, name) == 0) {
            return &variables->items[i];
        }
    }

    return NULL;
}

const double *variables_find(const Variables *variables, const char *name)
{
    const Variable *variable = find(variables, name);
    return variable == NULL ? NULL : &variable->value;
}

void variables_set(Variables *variables, const char *name, double value)
{
    Variable *variable = find(variables, name);
    if (variable != NULL) {
        variable->value = value;
        return;
    }

    variables->items = grow(variables->items, variables->count, &variables->capacity, sizeof *variables->items);
    variables->items[variables->count++] = (Variable){copy_text(name, strlen(name)), value};
}

void variables_free(Variables *variables)
{
    for (size_t i = 0; i < variables->count; i++) {
        free(variables->items[i].name);
    }

    free(variables->items);
    *variables = (Variables){0};
}
