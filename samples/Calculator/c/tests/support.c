#include "support.h"

#include <math.h>

#include "check.h"

bool close_to(double got, double want)
{
    return fabs(got - want) < 1e-12;
}

double evaluate(Session *session, const char *expression)
{
    double result;
    CalcError error;
    REQUIRE(session_evaluate(session, expression, &result, &error) == CALC_OK);
    return result;
}
