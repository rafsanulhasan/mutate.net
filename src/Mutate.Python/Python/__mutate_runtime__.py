"""The switch of code instrumented by mutate.net. Written by mutate.net for each run; do not edit.

MUTATE_ACTIVE names the active mutant. With no mutant active and MUTATE_COVERAGE set, every mutant reached is
recorded with the test that reached it (the pytest plugin names the test), or as reached on import.

A module- or class-level function with mutants in its body keeps its own code, and an instrumented copy of it is
registered through __mutate_hook__. While one of its mutants is active (or while the switches record coverage) the
function runs the copy's code; otherwise its own, at full speed. _activate switches the mutant in a running worker.

With a hit limit (MUTATE_HIT_LIMIT in a fresh process, or _activate's limit in a worker) the switch counts the active
mutant's hits; past the limit the mutant most likely made a loop endless. A worker then raises HitLimitReached (a
BaseException, so `except Exception` does not swallow it, and every later hit raises again) and reports the run; a
fresh process writes a marker to standard error and exits with code 86 at once. With _counts set to a dict (while a
worker times the instrumented code with no mutant active), the switch counts every mutant it reaches there.
MUTATE_COUNT_IMPORT=1 starts a worker that way, with every function on its copy, to count what runs on import.
"""

import os as _os

_active = int(_os.environ.get("MUTATE_ACTIVE") or 0)
_coverage = _os.environ.get("MUTATE_COVERAGE") or None
_test = None
# Coverage: test -> {mutant: times reached}; mutant -> times reached outside a test.
_hits = {}
_static = {}
_limit = int(_os.environ.get("MUTATE_HIT_LIMIT") or 0)
_exit_at_limit = _limit > 0
_count = 0
_limit_reached = False
_counts = None
if _os.environ.get("MUTATE_COUNT_IMPORT") == "1":
    _active = -1
    _counts = {}
# The plugin sets a copy of standard error taken before pytest captures it, so the marker reaches mutate.net.
_stderr = 2
# mutant id -> [(function, its own code, the instrumented copy's code)]
_functions = {}
_swapped = []


class HitLimitReached(BaseException):
    """Raised by the active mutant's switch past the hit limit."""


def __mutate__(mutant):
    global _count
    if _active:
        if mutant != _active:
            if _counts is not None:
                _counts[mutant] = _counts.get(mutant, 0) + 1
            return False
        if _limit:
            _count += 1
            if _count > _limit:
                _hit_limit()
        return True
    if _coverage is not None:
        if _test is None:
            _static[mutant] = _static.get(mutant, 0) + 1
        else:
            hits = _hits.get(_test)
            if hits is None:
                hits = _hits[_test] = {}
            hits[mutant] = hits.get(mutant, 0) + 1
    return False


def _hit_limit():
    global _limit_reached
    _limit_reached = True
    message = f"mutate.net: hit limit reached: the active mutant's code ran more than {_limit} times (likely an endless loop)"
    if _exit_at_limit:
        _os.write(_stderr, (message + "\n").encode())
        _os._exit(86)
    raise HitLimitReached(message)


def __mutate_hook__(copy, ids):
    """The innermost decorator of a function with mutants in its body: registers the copy, returns the function."""

    def hook(function):
        entry = (function, function.__code__, copy.__code__)
        if len(entry[1].co_freevars) != len(entry[2].co_freevars):
            raise RuntimeError(f"mutate.net: the copy of {function.__qualname__} does not match it")
        for mutant in ids:
            _functions.setdefault(mutant, []).append(entry)
        if _coverage is not None or _active == -1 or _active in ids:
            function.__code__ = entry[2]
            if _coverage is None:
                _swapped.append(entry)
        return function

    return hook


def _activate(mutant, limit=0):
    """Makes mutant (0: none) the active one with a fresh hit count and limit (0: none), and runs the copies of the
    functions that hold it."""
    global _active, _limit, _count, _limit_reached, _exit_at_limit
    _limit = limit if limit > 0 else 0
    _exit_at_limit = False
    _count = 0
    _limit_reached = False
    while _swapped:
        function, own, _ = _swapped.pop()
        function.__code__ = own
    _active = mutant
    # -1: every function runs its copy with no mutant on, to time the copies (each switch then returns False).
    entries = {id(e): e for es in _functions.values() for e in es}.values() if mutant == -1 else _functions.get(mutant, ())
    for entry in entries:
        entry[0].__code__ = entry[2]
        _swapped.append(entry)
