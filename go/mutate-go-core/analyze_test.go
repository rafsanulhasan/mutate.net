package main

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
)

// module writes a one-package module and instruments it.
func module(t *testing.T, source string, skip ...int) (map[string]any, string) {
	t.Helper()
	if _, err := exec.LookPath("go"); err != nil {
		t.Skip("go is not on the PATH")
	}
	root, out := t.TempDir(), t.TempDir()
	write := func(dir, name, text string) {
		if err := os.WriteFile(filepath.Join(dir, name), []byte(text), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	write(root, "go.mod", "module example.com/m\n\ngo 1.24\n")
	write(root, "m.go", source)
	o := options{root: root, out: out, goTool: "go", skip: map[int]bool{}}
	for _, id := range skip {
		o.skip[id] = true
	}
	result, err := instrument(o)
	if err != nil {
		t.Fatal(err)
	}
	code, err := os.ReadFile(filepath.Join(out, "m.go"))
	if err != nil && !os.IsNotExist(err) {
		t.Fatal(err)
	}
	return result, string(code)
}

func ids(result map[string]any) []string {
	var all []string
	for _, m := range result["mutants"].([]mutantJSON) {
		all = append(all, m.MutatorID+" "+m.ReplacementText)
	}
	return all
}

func TestSwapsByOperandType(t *testing.T) {
	result, _ := module(t, "package m\n\nfunc F(a, b int, s string) (int, string) { return a % b, s + \"x\" }\n")
	got := strings.Join(ids(result), ";")
	if got != "arith.mod-to-mul a * b" {
		t.Fatalf("got %q", got)
	}
}

func TestLeavesConstantsAlone(t *testing.T) {
	result, _ := module(t, "package m\n\nconst N = 1 + 2\n\nvar arr [N * 2]int\n\nfunc F() int { return N * 3 }\n")
	if got := ids(result); len(got) != 0 {
		t.Fatalf("got %q", got)
	}
}

func TestPlacesClosures(t *testing.T) {
	_, code := module(t, "package m\n\nfunc F(a, b int) bool { return a+b > 0 }\n", 1)
	want := "func F(a, b int) bool { return (func() bool { if __mutateIs(2) { return a+b <= 0 }; return (func() int { if __mutateIs(3) { return a-b }; return a+b }()) > 0 }()) }"
	if !strings.Contains(code, want) {
		t.Fatalf("got %s", code)
	}
}

func TestStatementsAndLoops(t *testing.T) {
	source := "package m\n\nfunc F(xs []int) int {\n\tn := 0\n\tfor i := 0; i < len(xs); i++ {\n\t\tn += xs[i]\n\t\tif n > 9 {\n\t\t\tbreak\n\t\t}\n\t}\n\tswitch n {\n\tcase 1:\n\t\tbreak\n\t}\n\treturn n\n}\n"
	result, code := module(t, source)
	got := strings.Join(ids(result), ";")
	for _, want := range []string{"update.inc-to-dec i--", "assign.add-to-sub n -= xs[i]", "loop.break-to-continue continue"} {
		if !strings.Contains(got, want) {
			t.Fatalf("%q missing from %q", want, got)
		}
	}
	if strings.Count(got, "loop.break-to-continue") != 1 {
		t.Fatalf("a break that leaves a switch was mutated: %q", got)
	}
	if strings.Count(code, "\n") != strings.Count(source, "\n") {
		t.Fatalf("lines moved:\n%s", code)
	}
}

func TestKeysIgnoreOtherFunctions(t *testing.T) {
	a, _ := module(t, "package m\n\nfunc F(a int) int { return a + 1 }\n")
	b, _ := module(t, "package m\n\nfunc G() {}\n\nfunc F(a int) int {\n\treturn a + 1\n}\n")
	if a["mutants"].([]mutantJSON)[0].Key != b["mutants"].([]mutantJSON)[0].Key {
		t.Fatal("keys differ")
	}
}

func TestMarksPackageInitializationStatic(t *testing.T) {
	source := `package m

var base = 2

var Limit = base * 50

var later = func(a int) int { return a + 1 }

var now = func() int { return base - 4 }()

func init() {
	Limit = Limit * 5
	handler = func() int { return Limit / 6 }
}

var handler func() int

func F(a int) int {
	var local = a * 7
	return local
}
`
	result, _ := module(t, source)
	got := map[string]bool{}
	for _, m := range result["mutants"].([]mutantJSON) {
		got[m.OriginalText] = m.Static
	}
	want := map[string]bool{"base * 50": true, "a + 1": false, "base - 4": true, "Limit * 5": true, "Limit / 6": false, "a * 7": false}
	for text, static := range want {
		s, ok := got[text]
		if !ok {
			t.Fatalf("no mutant on %q in %v", text, got)
		}
		if s != static {
			t.Errorf("%q: static %v, want %v", text, s, static)
		}
	}
}
