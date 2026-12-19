"""The switch of code instrumented by mutate.net. Written by mutate.net for each run; do not edit.

MUTATE_ACTIVE names the active mutant. With no mutant active and MUTATE_COVERAGE set, every mutant reached is
recorded with the test that reached it (the pytest plugin names the test), or as reached on import.
"""

import os as _os

_active = int(_os.environ.get("MUTATE_ACTIVE") or 0)
_coverage = _os.environ.get("MUTATE_COVERAGE") or None
_test = None
_hits = {}
_static = set()


def __mutate__(mutant):
    if _active:
        return mutant == _active
    if _coverage is not None:
        if _test is None:
            _static.add(mutant)
        else:
            _hits.setdefault(_test, set()).add(mutant)
    return False
