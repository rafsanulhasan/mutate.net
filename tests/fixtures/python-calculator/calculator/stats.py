"""Statistics over lists of numbers."""


def total(values):
    result = 0
    for value in values:
        result += value
    return result


def index_of(values, target):
    found = -1
    for i, value in enumerate(values):
        if value == target:
            found = i
            break
    return found


def label(value):
    match value:
        case 0:
            return "none"
        case 1:
            return "one"
        case _:
            return "many" if value > 1 else "invalid"


def tags(words):
    return sorted({word.lower() for word in words if word not in ("", None)}, key=lambda word: len(word))
