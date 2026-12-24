#include "domain/status.h"

#include <stdarg.h>
#include <stdio.h>
#include <string.h>

static void add(Errors *errors, const char *code, const char *format, va_list arguments)
{
    if (errors->count == MAX_ERRORS) {
        return;
    }

    Error *error = &errors->items[errors->count++];
    snprintf(error->code, sizeof error->code, "%s", code);
    vsnprintf(error->message, sizeof error->message, format, arguments);
}

void errors_add(Errors *errors, const char *code, const char *format, ...)
{
    va_list arguments;
    va_start(arguments, format);
    add(errors, code, format, arguments);
    va_end(arguments);
}

Status refuse(Errors *errors, const char *code, const char *format, ...)
{
    errors->count = 0;
    va_list arguments;
    va_start(arguments, format);
    add(errors, code, format, arguments);
    va_end(arguments);
    return BANK_REFUSED;
}

Status refuse_not_found(Errors *errors, const char *what)
{
    char code[sizeof errors->items[0].code];
    snprintf(code, sizeof code, "%s.notFound", what);
    return refuse(errors, code, "%s was not found.", what);
}

bool errors_have_code(const Errors *errors, const char *code)
{
    for (size_t i = 0; i < errors->count; i++) {
        if (strcmp(errors->items[i].code, code) == 0) {
            return true;
        }
    }

    return false;
}
