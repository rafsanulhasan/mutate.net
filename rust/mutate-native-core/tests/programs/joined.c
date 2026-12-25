// Compiled for the tests in src/analyze.rs, see README.md.
int all(int a, int b, int c) { return a > 1 && b < 2 && c != 3; }
int any(int a, int b, int c) { return a > 1 || b < 2 || !c; }
int nested(int a, int b, int c) {
    if ((a >= 1 || c) && b <= 0) {
        return 5;
    }

    return a < b;
}
int product(int a, int b) { return a * 10 + b; }
int floats(double a, double b) { return a < b; }
_Bool small(char c) {
    if (c >= 'a' && c <= 'z') {
        return 1;
    }

    return 0;
}
int large(char c) {
    if (!small(c)) {
        return 7;
    }

    return 9;
}
void _start(void) {}
