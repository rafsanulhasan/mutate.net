#include "calculator/error.h"

#include <stdarg.h>
#include <stdio.h>

CalcStatus calc_fail(CalcError *error, const char *format, ...)
{
    va_list arguments;
    va_start(arguments, format);
    vsnprintf(error->message, sizeof error->message, format, arguments);
    va_end(arguments);
    return CALC_FAILED;
}
