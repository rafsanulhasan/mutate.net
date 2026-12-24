#include "calculator.h"

int fee(int amount, int percent) {
    int fee = amount * percent / 100;
    return fee < 5 ? 5 : fee;
}

int power(int base, int exponent) {
    int result = 1;
    for (int i = 0; i < exponent; i++) {
        result *= base;
    }
    return result;
}

int is_leap(int year) {
    return (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
}
