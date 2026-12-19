"""Compiles the files mutate.net instrumented and prints the syntax errors as JSON. Written by mutate.net."""

import json
import sys

errors = []
for path in sys.argv[1:]:
    try:
        with open(path, encoding="utf-8") as file:
            compile(file.read(), path, "exec", dont_inherit=True)
    except SyntaxError as error:
        errors.append({"file": path, "line": error.lineno or 0, "column": error.offset or 0, "message": error.msg})
print(json.dumps(errors))
