#include "../src/calculator.h"

int main(void) {
    if (fee(1000, 3) != 30 || fee(10, 3) != 5) return 1;
    if (power(2, 10) != 1024) return 2;
    if (!is_leap(2000) || !is_leap(2024) || is_leap(1900)) return 3;
    return 0;
}
