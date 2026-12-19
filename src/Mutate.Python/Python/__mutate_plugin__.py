"""The pytest plugin of mutate.net. Written by mutate.net for each run; do not edit.

With MUTATE_COVERAGE set it writes each test's outcome and the mutants it reached to that file. With
MUTATE_WORKER=1 it collects the tests once, then runs requests from mutate.net, one JSON line each on standard
input ({"mutant": id, "tests": [node ids]}), and answers each with one line on standard output.
"""

import json
import os
import time

import pytest

import __mutate_runtime__ as _runtime

_MARK = "@@mutate "
_WORKER = os.environ.get("MUTATE_WORKER") == "1"
if _WORKER:
    # Copies taken before pytest captures the standard streams.
    _requests = os.fdopen(os.dup(0), "r", encoding="utf-8")
    _replies = os.fdopen(os.dup(1), "w", encoding="utf-8")

_outcomes = {}


def _reply(message):
    _replies.write(_MARK + json.dumps(message) + "\n")
    _replies.flush()


@pytest.hookimpl(hookwrapper=True)
def pytest_runtest_protocol(item, nextitem):
    _runtime._test = item.nodeid
    yield
    _runtime._test = None


def pytest_runtest_logreport(report):
    outcome = _outcomes.setdefault(report.nodeid, [True, 0.0])
    if report.failed:
        outcome[0] = False
    outcome[1] += report.duration


def pytest_sessionfinish(session):
    if _runtime._coverage is None or _WORKER:
        return
    tests = [
        {"id": nodeid, "passed": passed, "duration": duration, "hits": sorted(_runtime._hits.get(nodeid, ()))}
        for nodeid, (passed, duration) in _outcomes.items()
    ]
    with open(_runtime._coverage, "w", encoding="utf-8") as file:
        json.dump({"tests": tests, "static": sorted(_runtime._static)}, file)


@pytest.hookimpl(tryfirst=True)
def pytest_runtestloop(session):
    if not _WORKER:
        return None
    from _pytest.runner import runtestprotocol

    items = {item.nodeid: item for item in session.items}
    _reply({"ready": len(items)})
    for line in _requests:
        if not line.strip():
            continue
        request = json.loads(line)
        mutant = request["mutant"]
        _runtime._active = mutant
        os.environ["MUTATE_ACTIVE"] = str(mutant)
        killer = None
        started = time.perf_counter()
        try:
            for nodeid in request["tests"]:
                item = items.get(nodeid)
                if item is None:
                    continue
                if hasattr(item, "_initrequest"):
                    item._initrequest()
                reports = runtestprotocol(item, nextitem=None, log=False)
                if any(report.failed for report in reports):
                    killer = nodeid
                    break
        finally:
            _runtime._active = 0
            os.environ.pop("MUTATE_ACTIVE", None)
        _reply({"killed": killer is not None, "test": killer, "duration": time.perf_counter() - started})
    return True
