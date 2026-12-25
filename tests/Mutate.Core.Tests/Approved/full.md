## Mutation testing

**Score 33.3%** ❌ bad: below low 65.5% · covered code 42.9% · mutate.net 1.2.3-preview<4>

Thresholds: high 90% · low 65.5% · break 12.25% · **passed**

**Incomplete run:** The --time-budget of 5 min <ran> out. The score covers only the mutants that were tested.

| Outcome | Mutants | % of mutants |
| --- | ---: | ---: |
| Killed | 3 | 30.0% |
| Survived | 4 | 40.0% |
| No coverage | 2 | 20.0% |
| Pending | 1 | 10.0% |
| **Total** | **10** | 100% |

| Not counted as mutants | |
| --- | ---: |
| Timeout | 1 |
| Hit limit | 1 |
| Compile error | 1 |
| Runtime error | 1 |
| Ignored | 1 |

| Code coverage | Covered | Total | % |
| --- | ---: | ---: | ---: |
| Lines | 5 | 7 | 71.4% |
| Branches | 1 | 2 | 50.0% |
| Methods | 3 | 4 | 75.0% |

Bank.Api: No <branches> here.

2 verdicts were reused from an earlier run (result cache or incremental file).

3 static mutants (code that runs once per process): 1 tested against every test, 1.2 s of test time, 1 ignored (--ignore-static)

### Survived (4)

| Location | Change | Mutator | Tests |
| --- | --- | --- | ---: |
| `Accounts/Account.cs:3` | `10 + 1` → `10 - 1` | arith.plus-to-minus (static) | 12 |
| `Accounts/Account.cs:4` | `a > 0` → `a >= 0` | rel.gt-to-ge | 1 |
| `Ledger\|'old'.cs:5` | `p \| 'q' r` → `p & q` | rel.lt-to-le |  |
| `api.go:2` | `a < b` → `a <= b` | rel.lt-to-le |  |
