#ifndef CALCULATOR_ERROR_H
#define CALCULATOR_ERROR_H

// Whether a call worked. Results are only set on CALC_OK.
typedef enum {
    CALC_OK,
    CALC_FAILED,
} CalcStatus;

// Why an expression or operation cannot be worked out; the message is meant for the calculator's user.
typedef struct {
    char message[160];
} CalcError;

// Writes the message and returns CALC_FAILED.
#if defined(__GNUC__)
__attribute__((format(printf, 2, 3)))
#endif
CalcStatus calc_fail(CalcError *error, const char *format, ...);

#endif
