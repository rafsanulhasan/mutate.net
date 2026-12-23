"""The pytest plugin of mutate.net. Written by mutate.net for each run; do not edit.

With MUTATE_COVERAGE set it writes each test's outcome and the mutants it reached to that file. With
MUTATE_WORKER=1 it collects the tests once, then runs requests from mutate.net, one JSON line each on standard
input ({"mutant": id, "tests": [node ids], "hitLimit": n}), and answers each with one line on standard output
({"killed": bool, "test": node id, "hitLimit": true when the mutant passed its hit limit, ...}). A request with
"counts" also answers how often each test reached each mutant's switch.
"""

import json
import os
import sys
import time

import pytest

import __mutate_runtime__ as _runtime

_MARK = "@@mutate "
_WORKER = os.environ.get("MUTATE_WORKER") == "1"
if _WORKER:
    os.environ.pop("MUTATE_COUNT_IMPORT", None)
    # Copies taken before pytest captures the standard streams.
    _requests = os.fdopen(os.dup(0), "r", encoding="utf-8")
    _replies = os.fdopen(os.dup(1), "w", encoding="utf-8")

if _runtime._exit_at_limit:
    # A fresh process with a hit limit: the switch writes its marker here, past pytest's capture of fd 2.
    _runtime._stderr = os.dup(2)

_outcomes = {}


def _reply(message):
    _replies.write(_MARK + json.dumps(message) + "\n")
    _replies.flush()


def _statement_spans(path):
    """Maps each line to the lines of the innermost statement on it (for a compound statement, its header only)."""
    import ast

    try:
        with open(path, "rb") as file:
            tree = ast.parse(file.read())
    except (OSError, SyntaxError, ValueError):
        return {}
    spans = {}

    def visit(node):
        for child in ast.iter_child_nodes(node):
            if isinstance(child, ast.stmt):
                last = child.end_lineno or child.lineno
                body = [n for n in ast.iter_child_nodes(child) if isinstance(n, ast.stmt)]
                if body:
                    last = max(child.lineno, min(n.lineno for n in body) - 1)
                # Decorators run on their own lines, before the def.
                first = min([child.lineno] + [d.lineno for d in getattr(child, "decorator_list", ())])
                for line in range(first, last + 1):
                    spans[line] = (first, last)
            visit(child)

    visit(tree)
    return spans


class _Monitor:
    """Coverage through sys.monitoring (Python 3.12+), on the project's own, uninstrumented code.

    MUTATE_COVERAGE_MODE=monitoring runs the tests in a plain copy of the project. Each line of a mutated file fires
    one LINE event per test: the callback records it and disables that line until the next test restarts events, so
    the code runs at close to full speed. A mutant is reached when a line it spans ran. Lines that ran outside a test
    (on import) make their mutants static. MUTATE_MAP names {"files": {path: [[id, first, last], ...]}}, with paths
    relative to MUTATE_ROOT, the plain copy.
    """

    def __init__(self, path, root):
        with open(path, encoding="utf-8") as file:
            data = json.load(file)
        root = os.path.normcase(os.path.abspath(root))
        self.lines = {}
        for relative, mutants in data["files"].items():
            path = os.path.normcase(os.path.join(root, relative.replace("/", os.sep)))
            spans = _statement_spans(path)
            by_line = {}
            for mutant, first, last in mutants:
                # Widen to the enclosing statement: a multi-line literal or call reports its lines unevenly.
                for line in range(first, last + 1):
                    span = spans.get(line)
                    if span is not None:
                        first, last = min(first, span[0]), max(last, span[1])
                for line in range(first, last + 1):
                    by_line.setdefault(line, []).append(mutant)
            self.lines[path] = by_line
        self.files = {}  # co_filename -> line map or None
        self.test = None
        self.hits = {}
        self.static = set()
        monitoring = sys.monitoring
        self.tool = next(t for t in range(5, 0, -1) if monitoring.get_tool(t) is None)
        self.disable = monitoring.DISABLE
        monitoring.use_tool_id(self.tool, "mutate.net")
        monitoring.register_callback(self.tool, monitoring.events.LINE, self.line)
        monitoring.set_events(self.tool, monitoring.events.LINE)

    def line(self, code, number):
        name = code.co_filename
        by_line = self.files.get(name, False)
        if by_line is False:
            by_line = self.files[name] = self.lines.get(os.path.normcase(os.path.abspath(name)))
        if by_line is not None:
            mutants = by_line.get(number)
            if mutants:
                if self.test is None:
                    self.static.update(mutants)
                else:
                    self.hits.setdefault(self.test, set()).update(mutants)
        return self.disable

    def start(self, nodeid):
        self.test = nodeid
        sys.monitoring.restart_events()

    def stop(self):
        self.test = None
        sys.monitoring.restart_events()


_monitor = None
if os.environ.get("MUTATE_COVERAGE_MODE") == "monitoring" and os.environ.get("MUTATE_COVERAGE"):
    _monitor = _Monitor(os.environ["MUTATE_MAP"], os.environ["MUTATE_ROOT"])


@pytest.hookimpl(hookwrapper=True)
def pytest_runtest_protocol(item, nextitem):
    _runtime._test = item.nodeid
    if _monitor is not None:
        _monitor.start(item.nodeid)
    yield
    if _monitor is not None:
        _monitor.stop()
    _runtime._test = None


def pytest_runtest_logreport(report):
    outcome = _outcomes.setdefault(report.nodeid, [True, 0.0])
    if report.failed:
        outcome[0] = False
    outcome[1] += report.duration


def pytest_sessionfinish(session):
    if _runtime._coverage is None or _WORKER:
        return
    tests = []
    if _monitor is not None:
        # Lines, not switches: no counts (workers count the switches when they load and time the instrumented code).
        for nodeid, (passed, duration) in _outcomes.items():
            tests.append({"id": nodeid, "passed": passed, "duration": duration, "hits": sorted(_monitor.hits.get(nodeid, ()))})
        data = {"tests": tests, "static": sorted(_monitor.static)}
    else:
        for nodeid, (passed, duration) in _outcomes.items():
            hits = sorted(_runtime._hits.get(nodeid, {}).items())
            tests.append({"id": nodeid, "passed": passed, "duration": duration, "hits": [h[0] for h in hits], "counts": [h[1] for h in hits]})
        static = sorted(_runtime._static.items())
        data = {"tests": tests, "static": [s[0] for s in static], "staticCounts": [s[1] for s in static]}
    with open(_runtime._coverage, "w", encoding="utf-8") as file:
        json.dump(data, file)


@pytest.hookimpl(tryfirst=True)
def pytest_runtestloop(session):
    if not _WORKER:
        return None
    from _pytest.runner import runtestprotocol

    items = {item.nodeid: item for item in session.items}
    ready = {"ready": len(items)}
    if _runtime._counts is not None:
        # MUTATE_COUNT_IMPORT: what the switches counted while the tests were collected.
        ready["counts"] = {str(k): v for k, v in _runtime._counts.items()}
        _runtime._counts = None
        _runtime._activate(0)
    _reply(ready)
    for line in _requests:
        if not line.strip():
            continue
        request = json.loads(line)
        mutant = request["mutant"]
        _runtime._activate(mutant, request.get("hitLimit") or 0)
        os.environ["MUTATE_ACTIVE"] = str(mutant)
        killer = None
        limited = False
        times = {} if request.get("times") else None
        counts = {} if request.get("counts") else None
        started = time.perf_counter()
        try:
            for nodeid in request["tests"]:
                item = items.get(nodeid)
                if item is None:
                    continue
                if hasattr(item, "_initrequest"):
                    item._initrequest()
                if counts is not None:
                    _runtime._counts = {}
                begun = time.perf_counter()
                reports = runtestprotocol(item, nextitem=None, log=False)
                if times is not None:
                    times[nodeid] = time.perf_counter() - begun
                if counts is not None:
                    counts[nodeid] = {str(k): v for k, v in _runtime._counts.items()}
                    _runtime._counts = None
                if _runtime._limit_reached:
                    limited = True
                    break
                if any(report.failed for report in reports):
                    killer = nodeid
                    break
        finally:
            _runtime._counts = None
            _runtime._activate(0)
            os.environ.pop("MUTATE_ACTIVE", None)
        reply = {"killed": killer is not None, "test": killer, "hitLimit": limited, "duration": time.perf_counter() - started}
        if times is not None:
            reply["times"] = times
        if counts is not None:
            reply["counts"] = counts
        _reply(reply)
    return True
