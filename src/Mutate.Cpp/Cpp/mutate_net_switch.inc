/* The switch behind which mutate.net puts every mutant. It is linked into each target of the mutated copy.
   MUTATE_ACTIVE is the active mutant's id, MUTATE_HIT_LIMIT how often its code may run, and MUTATE_COVERAGE a file
   that gets the ids of the mutants the process reaches. */

#include <stdio.h>
#include <stdlib.h>

#ifdef __cplusplus
extern "C" {
extern int mutate_net_active;
int mutate_net_on(int id);
void *mutate_net_asm_pick(void **site);
}
#else
extern int mutate_net_active;
int mutate_net_on(int id);
void *mutate_net_asm_pick(void **site);
#endif

/* Not 0 until the first call has read the environment: code can run before main does. */
int mutate_net_active = 1;

static int mutate_net_mutant = -1;
static long mutate_net_limit = 0;
static long mutate_net_hits = 0;
static FILE *mutate_net_coverage = 0;
static unsigned int *mutate_net_counts = 0;
static int mutate_net_size = 0;

static int mutate_net_number(const char *name)
{
    const char *value = getenv(name);
    return value ? atoi(value) : 0;
}

/* The mutant comes last: a thread that sees it also sees the rest. */
static void mutate_net_start(void)
{
    const char *file = getenv("MUTATE_COVERAGE");
    int mutant = mutate_net_number("MUTATE_ACTIVE");
    mutate_net_limit = mutate_net_number("MUTATE_HIT_LIMIT");
    if (file && *file) {
        mutate_net_size = mutate_net_number("MUTATE_COUNT") + 1;
        mutate_net_counts = (unsigned int *)calloc((size_t)mutate_net_size, sizeof(unsigned int));
        mutate_net_coverage = fopen(file, "a");
    }

    mutate_net_active = mutant > 0 || mutate_net_coverage;
    mutate_net_mutant = mutant;
}

/* A line "id count" each time a count reaches a power of two, so that a process that crashes leaves them too. */
static void mutate_net_cover(int id)
{
    unsigned int count;
    if (!mutate_net_counts || id >= mutate_net_size) {
        return;
    }

    count = ++mutate_net_counts[id];
    if (count && (count & (count - 1)) == 0) {
        fprintf(mutate_net_coverage, "%d %u\n", id, count);
        fflush(mutate_net_coverage);
    }
}

int mutate_net_on(int id)
{
    if (mutate_net_mutant < 0) {
        mutate_net_start();
    }

    if (mutate_net_coverage) {
        mutate_net_cover(id);
        return 0;
    }

    if (id != mutate_net_mutant) {
        return 0;
    }

    if (mutate_net_limit > 0 && ++mutate_net_hits > mutate_net_limit) {
        fputs("\nmutate.net: hit limit reached\n", stderr);
        fflush(stderr);
        _Exit(86);
    }

    return 1;
}

/* Where assembly code goes at a site: the active mutant's code, or the original. The site holds the variable its jump
   reads, the original code, the number of mutants, and then the id and the code of each. */
void *mutate_net_asm_pick(void **site)
{
    void *target = site[1];
    size_t count = (size_t)site[2];
    size_t i;
    for (i = 0; i < count; i++) {
        if (mutate_net_on((int)(size_t)site[3 + 2 * i])) {
            target = site[4 + 2 * i];
        }
    }

    /* The answer stays the same, unless hits are to be counted. */
    if (!mutate_net_coverage && (target == site[1] || mutate_net_limit <= 0)) {
        *(void **)site[0] = target;
    }

    return target;
}
