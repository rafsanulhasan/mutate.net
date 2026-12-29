package main

import (
	"encoding/json"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
)

const coveredSource = `package m

import "errors"

var hook = func() int {
	return 1
}

type T struct{}

func (T) Empty() {}

func Sign(n int) (string, error) {
	if n < 0 {
		return "negative",
			errors.New("no")
	} else if n == 0 {
		return "zero", nil
	}
	switch {
	case n > 100:
		return "large", nil
	}
	defer func() {
		n++
	}()
	for i := 0; i < n; i++ {
		n--
	}
	return "positive", nil
}

func Unused(list []int) {
	for range list {
		continue
	}
}
`

func coverModule(t *testing.T, tests string, mutate ...string) map[string]fileCoverage {
	t.Helper()
	if _, err := exec.LookPath("go"); err != nil {
		t.Skip("go is not on the PATH")
	}
	root := t.TempDir()
	for name, text := range map[string]string{
		"go.mod": "module example.com/m\n\ngo 1.21\n", "m.go": coveredSource, "m_test.go": tests,
		"other/other.go": "package other\n\nfunc One() int { return 1 }\n",
	} {
		if err := os.MkdirAll(filepath.Dir(filepath.Join(root, name)), 0o755); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(filepath.Join(root, name), []byte(text), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	profile := filepath.Join(root, "cover.txt")
	cmd := exec.Command("go", "test", "-coverpkg=./...", "-coverprofile="+profile, "./...")
	cmd.Dir = root
	cmd.Env = append(os.Environ(), "GOWORK=off")
	if out, err := cmd.CombinedOutput(); err != nil {
		t.Fatalf("%v: %s", err, out)
	}
	result, err := coverage(options{root: root, profile: profile, mutate: mutate})
	if err != nil {
		t.Fatal(err)
	}
	if result["branches"] != false {
		t.Error("go cannot tell branches")
	}
	return result["files"].(map[string]fileCoverage)
}

func TestCoverageOfLinesAndFunctions(t *testing.T) {
	files := coverModule(t, "package m\n\nimport \"testing\"\n\nfunc TestSign(t *testing.T) { Sign(0); Sign(2) }\n")

	got, _ := json.Marshal(files["m.go"])
	want := `{"lines":[[6,0],[14,1],[15,0],[16,0],[17,1],[18,1],[20,1],[22,0],[24,1],[25,1],[27,1],[28,1],[30,1],[34,0],[35,0]],` +
		`"methods":[["func:5:23",0],["Sign:13:34",1],["func:24:15",1],["Unused:33:25",0]],"parts":[]}`
	if string(got) != want {
		t.Errorf("got  %s\nwant %s", got, want)
	}
	other, _ := json.Marshal(files["other/other.go"])
	if string(other) != `{"lines":[[3,0]],"methods":[["One:3:16",0]],"parts":[["One:3:16",3,0]]}` {
		t.Errorf("a package without tests: %s", other)
	}
}

func TestAFunctionLiteralWithinALineIsTold(t *testing.T) {
	source := "package m\n\nfunc Run() int {\n\tnever, once := func() int { return 1 }, func() int { return 2 }\n\t_ = never\n\treturn once()\n}\n"
	blocks := []profileBlock{{3, 16, 4, 28, true}, {4, 28, 4, 38, false}, {4, 40, 4, 40, true}, {4, 53, 4, 63, true}, {5, 2, 6, 15, true}}

	result, err := coverFile("m.go", []byte(source), blocks)

	got, _ := json.Marshal(result)
	want := `{"lines":[[4,1],[5,1],[6,1]],"methods":[["Run:3:16",1],["func:4:28",0],["func:4:53",1]],"parts":[["func:4:28",4,0],["func:4:53",4,1]]}`
	if err != nil || string(got) != want {
		t.Errorf("got  %s\nwant %s", got, want)
	}
}

func TestCoverageLeavesOutFilesThatAreNotMutated(t *testing.T) {
	files := coverModule(t, "package m\n", "!other/**")

	if len(files) != 1 || files["m.go"].Lines == nil {
		t.Errorf("only m.go was asked for: %v", files)
	}
}

func TestCoverageNeedsAModuleAndAProfile(t *testing.T) {
	root := t.TempDir()
	if _, err := coverage(options{root: root}); err == nil {
		t.Error("there is no go.mod")
	}
	manifest := filepath.Join(root, "go.mod")
	os.WriteFile(manifest, []byte("go 1.21\n"), 0o644)
	if _, err := coverage(options{root: root}); err == nil || !strings.Contains(err.Error(), "names no module") {
		t.Errorf("go.mod names no module: %v", err)
	}
	os.WriteFile(manifest, []byte("module m\n"), 0o644)
	if _, err := coverage(options{root: root, profile: filepath.Join(root, "none")}); err == nil {
		t.Error("there is no profile")
	}
	if _, err := coverage(options{root: root, mutate: []string{"["}}); err == nil {
		t.Error("there is still no profile")
	}
}
