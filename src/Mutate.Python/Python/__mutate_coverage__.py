"""A pytest plugin that measures the code coverage of a project's own code. Written by mutate.net for each run; do not edit.

It uses sys.monitoring (Python 3.12+), which costs little: each line and each way of a condition reports once. MUTATE_FILES names
a JSON list of the files to measure, relative to MUTATE_ROOT; MUTATE_RESULT is written at the end, in the JSON that
CodeCoverage.Parse reads. As in coverage.py, a statement over several lines counts as its first line, docstrings do not count,
and "# pragma: no cover" leaves out a statement with all that is in it, as "if TYPE_CHECKING:" and functions with only "..." are. Branches are the two ways of each if, elif, while,
for and case.
"""

import ast
import dis
import json
import os
import re
import sys

_PRAGMA = re.compile(rb"#\s*pragma[:\s]?\s*no\s*cover", re.IGNORECASE)


def _position(node):
    return (node.lineno, node.col_offset), (node.end_lineno, node.end_col_offset)


def _lambdas(statement):
    """The lambdas in a statement, not those in the statements within it."""
    waiting = [child for child in ast.iter_child_nodes(statement)]
    while waiting:
        node = waiting.pop()
        if isinstance(node, (ast.stmt, ast.excepthandler, ast.match_case)):
            continue
        if isinstance(node, ast.Lambda):
            yield node
        waiting.extend(ast.iter_child_nodes(node))


def _never_runs(node):
    """Code that is there for type checkers: "if TYPE_CHECKING:" and functions with only "..."."""
    if isinstance(node, ast.If):
        return getattr(node.test, "id", getattr(node.test, "attr", None)) == "TYPE_CHECKING"
    if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
        last = node.body[-1]
        only = len(node.body) == 1 or len(node.body) == 2 and ast.get_docstring(node) is not None
        return only and isinstance(last, ast.Expr) and isinstance(last.value, ast.Constant) and last.value.value is ...
    return False


class _Branch:
    """A condition: where it is, where the code it leads to is, and which ways it went."""

    def __init__(self, line, first, last, body, statement=None):
        self.line = line
        # Python 3.12 gives a jump of a for loop the position of the whole loop.
        self.whole = statement and _position(statement)
        self.start, self.end = _position(first)[0], _position(last)[1]
        self.body_start, self.body_end = _position(body[0])[0], _position(body[-1])[1]
        self.ways = {False: False, True: False}

    def holds(self, position):
        return position is not None and (self.start <= position[0] and position[1] <= self.end or position == self.whole)

    def in_body(self, position):
        return self.body_start <= position[0] <= self.body_end


class _File:
    def __init__(self, path):
        self.first = {}  # line -> first line of the statement it belongs to
        self.lines = {}  # first line of a statement with code -> it ran
        self.methods = {}  # (first line, name) of a function -> it ran
        self.lambdas = {}  # (start, end) of the body of a lambda -> it ran
        self.inline = set()  # the functions and lambdas within one line, which runs without them
        self.branches = []
        with open(path, "rb") as file:
            source = file.read()
        self.excluded = {i for i, text in enumerate(source.splitlines(), 1) if _PRAGMA.search(text)}
        self.visit(ast.parse(source).body)
        self.find_code(compile(source, path, "exec", dont_inherit=True))

    def visit(self, body, docstring=True):
        for index, node in enumerate(body):
            if index == 0 and docstring and isinstance(node, ast.Expr) and isinstance(node.value, ast.Constant) and isinstance(node.value.value, str):
                continue
            blocks = [b for b in (getattr(node, name, None) for name in ("body", "orelse", "finalbody")) if b]
            handlers = list(getattr(node, "handlers", ())) + list(getattr(node, "cases", ()))
            nested = [b[0].lineno for b in blocks] + [getattr(h, "lineno", None) or h.pattern.lineno for h in handlers]
            last = max(node.lineno, min(nested) - 1) if nested else node.end_lineno
            if not self.excluded.isdisjoint(range(node.lineno, last + 1)) or _never_runs(node):
                continue
            for line in range(node.lineno, last + 1):
                self.first.setdefault(line, node.lineno)
            # A decorator runs on its own, before the def.
            for decorator in getattr(node, "decorator_list", ()):
                for line in range(decorator.lineno, decorator.end_lineno + 1):
                    self.first[line] = decorator.lineno
            function = isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef))
            if function:
                first = min([node.lineno] + [d.lineno for d in node.decorator_list])
                self.methods[first, node.name] = False
                if first == node.end_lineno:
                    self.inline.add((first, node.name))
            for function_within in _lambdas(node):
                body = _position(function_within.body)
                self.lambdas[body] = False
                if function_within.lineno == function_within.end_lineno:
                    self.inline.add(body)
            if isinstance(node, (ast.If, ast.While)) and not isinstance(node.test, ast.Constant) and getattr(node.test, "id", None) != "__debug__":
                self.branches.append(_Branch(node.lineno, node.test, node.test, node.body))
            elif isinstance(node, ast.For):
                self.branches.append(_Branch(node.lineno, node.target, node.iter, node.body, node))
            for handler in handlers:
                self.visit_handler(handler)
            for block in blocks:
                self.visit(block, docstring=block is blocks[0] and (function or isinstance(node, ast.ClassDef)))

    def visit_handler(self, handler):
        """An except clause, or a case."""
        case = isinstance(handler, ast.match_case)
        line = handler.pattern.lineno if case else handler.lineno
        last = max(line, handler.body[0].lineno - 1)
        if not self.excluded.isdisjoint(range(line, last + 1)):
            return
        for number in range(line, last + 1):
            self.first.setdefault(number, line)
        if case:
            always = isinstance(handler.pattern, ast.MatchAs) and handler.pattern.pattern is None and handler.guard is None
            if not always:
                self.branches.append(_Branch(line, handler.pattern, handler.guard or handler.pattern, handler.body))
        self.visit(handler.body, docstring=False)

    def find_code(self, code):
        for _, _, line in code.co_lines():
            if line in self.first:
                self.lines.setdefault(self.first[line], False)
        for constant in code.co_consts:
            # Python 3.14 puts the types of variables into a function of its own.
            if hasattr(constant, "co_lines") and constant.co_name != "__annotate__":
                self.find_code(constant)

    def lambda_ran(self, code):
        """Its code has places within its body; the innermost body with all of them is the one."""
        places = [((line, column), (end, last)) for line, end, column, last in code.co_positions() if None not in (line, end, column, last)]
        # The start of a function has the place of its first line only.
        places = [p for p in places if p[0] < p[1]]
        around = [b for b in self.lambdas if places and all(b[0] <= p[0] and p[1] <= b[1] for p in places)]
        if around:
            self.lambdas[max(around)] = True

    def result(self):
        lambdas = [(f"lambda:{line}:{column}", line, body in self.inline, ran) for body, ran in sorted(self.lambdas.items()) for line, column in body[:1]]
        return {
            "lines": [[line, int(ran)] for line, ran in sorted(self.lines.items())],
            "branches": [
                [f"{b.line}:{b.start[1]}:{int(way)}", b.line, int(ran)]
                for b in self.branches
                if b.line in self.lines
                for way, ran in b.ways.items()
            ],
            "methods": [[f"{name}:{line}", int(ran)] for (line, name), ran in sorted(self.methods.items())] + [[name, int(ran)] for name, _, _, ran in lambdas],
            "parts": [[f"{name}:{line}", line, int(ran)] for (line, name), ran in sorted(self.methods.items()) if (line, name) in self.inline]
            + [[name, line, int(ran)] for name, line, inline, ran in lambdas if inline],
        }


class _Monitor:
    def __init__(self, files):
        self.files = files  # normalized path -> _File
        self.known = {}  # co_filename -> _File or None
        self.instructions = {}  # code -> {offset: instruction}
        monitoring = sys.monitoring
        self.disable = monitoring.DISABLE
        tool = next(t for t in range(5, 0, -1) if monitoring.get_tool(t) is None)
        monitoring.use_tool_id(tool, "mutate.net coverage")
        events = monitoring.events
        monitoring.register_callback(tool, events.LINE, self.line)
        monitoring.register_callback(tool, events.PY_START, self.start)
        if hasattr(events, "BRANCH_LEFT"):
            # Python 3.14: each way is switched off on its own.
            monitoring.register_callback(tool, events.BRANCH_LEFT, self.way)
            monitoring.register_callback(tool, events.BRANCH_RIGHT, self.way)
            monitoring.set_events(tool, events.LINE | events.PY_START | events.BRANCH_LEFT | events.BRANCH_RIGHT)
        else:
            self.seen = {}  # (id of code, offset) -> code, destinations
            monitoring.register_callback(tool, events.BRANCH, self.branch)
            monitoring.set_events(tool, events.LINE | events.PY_START | events.BRANCH)

    def file(self, code):
        name = code.co_filename
        if name not in self.known:
            self.known[name] = self.files.get(_normalize(name))
        return self.known[name]

    def line(self, code, number):
        file = self.file(code)
        if file is not None:
            first = file.first.get(number)
            if first in file.lines:
                file.lines[first] = True
        return self.disable

    def start(self, code, offset):
        """A function within one line has no event for the line."""
        file = self.file(code)
        if file is not None:
            method = code.co_firstlineno, code.co_name
            if method in file.methods:
                file.methods[method] = True
            elif code.co_name == "<lambda>":
                file.lambda_ran(code)
        return self.disable

    def branch(self, code, offset, destination):
        """Before Python 3.14 both ways of a jump are switched off together: only once both were seen."""
        # Equal functions of two files have equal code objects, so they are told by identity.
        _, seen = self.seen.setdefault((id(code), offset), (code, set()))
        if destination not in seen:
            seen.add(destination)
            if not self.condition(code, offset, destination) or len(seen) > 1:
                return self.disable
        return None

    def way(self, code, offset, destination):
        self.condition(code, offset, destination)
        return self.disable

    def condition(self, code, offset, destination):
        """Finds the condition a jump is part of, and marks the way it went; False when it is of none."""
        file = self.file(code)
        if file is None or code.co_name[0] == "<" and code.co_name != "<module>":
            return False
        instructions = self.instructions.get(code)
        if instructions is None:
            instructions = self.instructions[code] = {i.offset: i for i in dis.get_instructions(code)}
        source = _span(instructions[offset])
        for branch in file.branches:
            if branch.holds(source):
                way = self.leads_to(branch, instructions, destination)
                if way is not None:
                    branch.ways[way] = True
                return True
        return False

    @staticmethod
    def leads_to(branch, instructions, offset):
        """True for the body, False for what is after it, None for another part of the same condition."""
        order = sorted(o for o in instructions if o >= offset)
        for at in order:
            instruction = instructions[at]
            position = _span(instruction)
            if position is not None and not branch.holds(position):
                return branch.in_body(position)
            name = instruction.opname
            if name.startswith("RETURN"):
                return False
            if name.startswith(("POP_JUMP", "FOR_ITER")):
                return None
            if name.startswith("JUMP"):
                target = instructions.get(instruction.argval)
                position = _span(target) if target is not None else None
                return None if branch.holds(position) else position is not None and branch.in_body(position)
        return False


def _span(instruction):
    p = instruction.positions
    if p is None or p.lineno is None or p.col_offset is None:
        return None
    return (p.lineno, p.col_offset), (p.end_lineno, p.end_col_offset)


def _normalize(path):
    return os.path.normcase(os.path.realpath(path))


_root = os.environ["MUTATE_ROOT"]
with open(os.environ["MUTATE_FILES"], encoding="utf-8") as _list:
    _files = {name: _File(os.path.join(_root, name)) for name in json.load(_list)}
_Monitor({_normalize(os.path.join(_root, name)): file for name, file in _files.items()})


def pytest_unconfigure():
    with open(os.environ["MUTATE_RESULT"], "w", encoding="utf-8") as result:
        json.dump({"files": {name: file.result() for name, file in _files.items()}}, result)
