package main

import (
	"regexp"
	"strings"
	"unicode/utf8"
)

var defaultExclude = []string{"**/*_test.go", "**/testdata/**", "**/vendor/**", "**/.mutate/**"}

// globs turns --mutate patterns (a leading ! excludes) into matchers of module-relative, forward-slash paths.
func globs(patterns []string) (include, exclude func(string) bool, err error) {
	var in, out []*regexp.Regexp
	for _, p := range append(append([]string{}, defaultExclude...), negated(patterns)...) {
		r, err := globRegexp(p)
		if err != nil {
			return nil, nil, err
		}
		out = append(out, r)
	}
	for _, p := range patterns {
		if strings.HasPrefix(p, "!") {
			continue
		}
		r, err := globRegexp(p)
		if err != nil {
			return nil, nil, err
		}
		in = append(in, r)
	}
	any := func(list []*regexp.Regexp, s string) bool {
		for _, r := range list {
			if r.MatchString(s) {
				return true
			}
		}
		return false
	}
	include = func(s string) bool { return len(in) == 0 || any(in, s) }
	exclude = func(s string) bool { return any(out, s) }
	return include, exclude, nil
}

func negated(patterns []string) []string {
	var out []string
	for _, p := range patterns {
		if rest, ok := strings.CutPrefix(p, "!"); ok {
			out = append(out, rest)
		}
	}
	return out
}

// globRegexp: ** matches any number of folders, * anything but a slash, ? one character.
func globRegexp(glob string) (*regexp.Regexp, error) {
	var b strings.Builder
	b.WriteString("^")
	for i := 0; i < len(glob); i++ {
		switch c := glob[i]; c {
		case '*':
			if i+1 < len(glob) && glob[i+1] == '*' {
				i++
				if i+1 < len(glob) && glob[i+1] == '/' {
					i++
					b.WriteString("(?:.*/)?")
				} else {
					b.WriteString(".*")
				}
			} else {
				b.WriteString("[^/]*")
			}
		case '?':
			b.WriteString("[^/]")
		default:
			b.WriteString(regexp.QuoteMeta(string(c)))
		}
	}
	b.WriteString("$")
	return regexp.Compile(b.String())
}

// lineIndex converts byte offsets to 1-based lines and UTF-16 columns, and to UTF-16 offsets (what .NET counts).
type lineIndex struct {
	source      []byte
	starts      []int
	startsUTF16 []int
}

func newLineIndex(source []byte) *lineIndex {
	l := &lineIndex{source: source, starts: []int{0}}
	for i, c := range source {
		if c == '\n' {
			l.starts = append(l.starts, i+1)
		}
	}
	total, previous := 0, 0
	for _, s := range l.starts {
		total += utf16Len(source[previous:s])
		l.startsUTF16 = append(l.startsUTF16, total)
		previous = s
	}
	return l
}

func (l *lineIndex) line(offset int) int {
	lo, hi := 0, len(l.starts)
	for lo < hi {
		mid := (lo + hi) / 2
		if l.starts[mid] <= offset {
			lo = mid + 1
		} else {
			hi = mid
		}
	}
	return lo
}

func (l *lineIndex) position(offset int) (int, int) {
	line := l.line(offset)
	return line, utf16Len(l.source[l.starts[line-1]:offset]) + 1
}

func (l *lineIndex) utf16Offset(offset int) int {
	line := l.line(offset) - 1
	return l.startsUTF16[line] + utf16Len(l.source[l.starts[line]:offset])
}

func utf16Len(b []byte) int {
	n := 0
	for len(b) > 0 {
		r, size := utf8.DecodeRune(b)
		if r >= 0x10000 {
			n += 2
		} else {
			n++
		}
		b = b[size:]
	}
	return n
}
