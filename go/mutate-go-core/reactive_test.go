package main

import (
	"os"
	"path/filepath"
	"slices"
	"testing"
)

// A few of ro's functions, so the test needs no network.
const roStandIn = `package ro

type Observable[T any] interface{ Subscribe(func(T)) }

func Take[T any](count int64) func(Observable[T]) Observable[T]                     { return nil }
func Skip[T any](count int64) func(Observable[T]) Observable[T]                     { return nil }
func FilterI[T any](p func(T, int64) bool) func(Observable[T]) Observable[T]        { return nil }
func Zip2[A, B any](a Observable[A], b Observable[B]) Observable[A]                 { return nil }
func CombineLatest2[A, B any](a Observable[A], b Observable[B]) Observable[A]       { return nil }
func Min[T any]() func(Observable[T]) Observable[T]                                 { return nil }
func Max[T any](more int) func(Observable[T]) Observable[T]                         { return nil }
func Merge[T any](all ...Observable[T]) Observable[T]                               { return nil }
`

func TestReactiveOperators(t *testing.T) {
	root := t.TempDir()
	files := map[string]string{
		"go.mod":    "module example.com/m\n\ngo 1.24\n\nrequire github.com/samber/ro v0.4.1\n\nreplace github.com/samber/ro => ./ro\n",
		"ro/go.mod": "module github.com/samber/ro\n\ngo 1.24\n",
		"ro/ro.go":  roStandIn,
		"m.go": `package m

import "github.com/samber/ro"

type Ints = ro.Observable[int]

func F(a, b Ints) []any {
	return []any{
		ro.Take[int](2),
		ro.FilterI(func(x int, _ int64) bool { return ok }),
		ro.Zip2(a, b),
		ro.Min[int](),
		ro.Merge(a, b),
	}
}

func Take(n int) int { return n }

var ok, two = true, Take(2)
`,
	}
	for name, text := range files {
		path := filepath.Join(root, name)
		if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(path, []byte(text), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	result, err := instrument(options{root: root, out: t.TempDir(), goTool: "go", skip: map[int]bool{}})
	if err != nil {
		t.Fatal(err)
	}
	want := []string{
		"rx.take-to-skip ro.Skip[int](2)",
		"rx.remove-take func(source ro.Observable[int]) ro.Observable[int] { return source }",
		"rx.remove-filter func(source ro.Observable[int]) ro.Observable[int] { return source }",
		"rx.zip-to-combine-latest ro.CombineLatest2(a, b)",
	}
	if got := ids(result); !slices.Equal(got, want) {
		t.Fatalf("got %q", got)
	}
}
