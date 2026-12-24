#include <stdio.h>
#include <string.h>

int add(int a, int b);
int larger(int a, int b);
int clamp(int value, int least, int most);
long factorial(long n);
long sum_to(long n);
int power_of_two(int n);
int half(int n);
long find(const char *text, long length, char wanted);
int count_above(const int *values, long count, int limit);
void fill(char *text, long length, char value);
long apply(long (*function)(long), long value);
double dot(const double *a, const double *b, long count);
void scale(double *a, long count, double factor);

void add_wide(unsigned long *sum, const unsigned long *value);

static int failures;
static const char *selected;

static void check(int holds, int line)
{
    if (!holds) {
        printf("line %d\n", line);
        failures++;
    }
}

#define CHECK(holds) check(holds, __LINE__)
#define TEST(name) if (strcmp(selected, #name) == 0)

static long triple(long value)
{
    return value * 3;
}

int main(int argc, char **argv)
{
    const int values[] = {4, 9, 5, 7};
    const double a[] = {1.5, 2, 3};
    const double b[] = {2, 4, 0.5};
    double scaled[] = {1, 2, 3, 4};
    char text[] = "xxxxxx";
    selected = argc > 1 ? argv[1] : "";

    TEST(add) CHECK(add(2, 3) == 5);
    TEST(larger) {
        CHECK(larger(2, 3) == 3);
        CHECK(larger(7, 3) == 7);
    }
    TEST(clamp) {
        CHECK(clamp(5, 1, 9) == 5);
        CHECK(clamp(-5, 1, 9) == 1);
        CHECK(clamp(50, 1, 9) == 9);
    }
    TEST(factorial) CHECK(factorial(5) == 120);
    TEST(sum_to) {
        CHECK(sum_to(4) == 10);
        CHECK(sum_to(0) == 0);
    }
    TEST(power_of_two) CHECK(power_of_two(5) == 32);
    TEST(half) CHECK(half(-6) == -3);
    TEST(find) {
        CHECK(find("abcd", 4, 'c') == 2);
        CHECK(find("abcd", 3, 'd') == -1);
    }
    TEST(count_above) {
        CHECK(count_above(values, 4, 4) == 3);
        CHECK(count_above(values, 0, 5) == 0);
    }
    TEST(fill) {
        fill(text, 3, 'a');
        CHECK(strcmp(text, "aaa") == 0);
    }
    TEST(apply) CHECK(apply(triple, 5) == 20);
    TEST(dot) {
        CHECK(dot(a, b, 3) == 12.5);
        CHECK(dot(a, b, 0) == 0);
    }
    TEST(scale) {
        scale(scaled, 3, 2);
        CHECK(scaled[0] == 2 && scaled[1] == 4 && scaled[2] == 6 && scaled[3] == 4);
    }
    TEST(add_wide) {
        unsigned long sum[] = {~0UL, 1};
        const unsigned long one[] = {1, 2};
        add_wide(sum, one);
        CHECK(sum[0] == 0 && sum[1] == 4);
    }
    return failures != 0;
}
