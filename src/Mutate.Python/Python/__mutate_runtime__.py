"""The switch of code instrumented by mutate.net. Written by mutate.net for each run; do not edit.

MUTATE_ACTIVE names the active mutant. With no mutant active and MUTATE_COVERAGE set, every mutant reached is
recorded with the test that reached it (the pytest plugin names the test), or as reached on import.

A module- or class-level function with mutants in its body keeps its own code, and an instrumented copy of it is
registered through __mutate_hook__. While one of its mutants is active (or while the switches record coverage) the
function runs the copy's code; otherwise its own, at full speed. _activate switches the mutant in a running worker.
"""

import os as _os

_active = int(_os.environ.get("MUTATE_ACTIVE") or 0)
_coverage = _os.environ.get("MUTATE_COVERAGE") or None
_test = None
_hits = {}
_static = set()
# mutant id -> [(function, its own code, the instrumented copy's code)]
_functions = {}
_swapped = []


def __mutate__(mutant):
    if _active:
        return mutant == _active
    if _coverage is not None:
        if _test is None:
            _static.add(mutant)
        else:
            _hits.setdefault(_test, set()).add(mutant)
    return False


def __mutate_hook__(copy, ids):
    """The innermost decorator of a function with mutants in its body: registers the copy, returns the function."""

    def hook(function):
        entry = (function, function.__code__, copy.__code__)
        if len(entry[1].co_freevars) != len(entry[2].co_freevars):
            raise RuntimeError(f"mutate.net: the copy of {function.__qualname__} does not match it")
        for mutant in ids:
            _functions.setdefault(mutant, []).append(entry)
        if _coverage is not None or _active in ids:
            function.__code__ = entry[2]
            if _coverage is None:
                _swapped.append(entry)
        return function

    return hook


def _activate(mutant):
    """Makes mutant (0: none) the active one, and runs the copies of the functions that hold it."""
    global _active
    while _swapped:
        function, own, _ = _swapped.pop()
        function.__code__ = own
    _active = mutant
    # -1: every function runs its copy with no mutant on, to time the copies (each switch then returns False).
    entries = {id(e): e for es in _functions.values() for e in es}.values() if mutant == -1 else _functions.get(mutant, ())
    for entry in entries:
        entry[0].__code__ = entry[2]
        _swapped.append(entry)
