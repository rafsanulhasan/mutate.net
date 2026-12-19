from calculator import index_of, label, total


def test_total():
    assert total([1, 2, 3]) == 6


def test_index_of():
    assert index_of([4, 5, 6], 5) == 1
    assert index_of([4, 5, 6], 7) == -1


def test_label():
    assert label(0) == "none"
    assert label(1) == "one"
    assert label(5) == "many"
