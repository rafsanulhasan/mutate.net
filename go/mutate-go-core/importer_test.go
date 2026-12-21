package main

import (
	"go/token"
	"os"
	"os/exec"
	"path/filepath"
	"testing"
)

// The source importer stands in when the installed Go writes export data this engine cannot read: it must
// resolve the module's own packages and the standard library from what go list found.
func TestSourceImporterChecksModulePackagesFromSource(t *testing.T) {
	if _, err := exec.LookPath("go"); err != nil {
		t.Skip("go is not on the PATH")
	}
	root := t.TempDir()
	files := map[string]string{
		"go.mod":       "module example.com/m\n\ngo 1.21\n",
		"util/util.go": "package util\n\nimport \"strings\"\n\nfunc Upper(s string) string { return strings.ToUpper(s) }\n",
		"m.go":         "package m\n\nimport \"example.com/m/util\"\n\nfunc Shout(s string) string { return util.Upper(s) + \"!\" }\n",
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
	packages, err := listPackages(options{root: root, goTool: "go"})
	if err != nil {
		t.Fatal(err)
	}
	importer := newImporter(token.NewFileSet(), nil, packages)
	importer.fallBack = true

	pkg, err := importer.Import("example.com/m/util")
	if err != nil {
		t.Fatal(err)
	}
	upper := pkg.Scope().Lookup("Upper")
	if upper == nil || upper.Type().String() != "func(s string) string" {
		t.Fatalf("Upper was not type-checked: %v", upper)
	}
}
