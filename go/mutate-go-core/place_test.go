package main

import (
	"fmt"
	"go/ast"
	"go/importer"
	"go/parser"
	"go/token"
	"go/types"
	"testing"
)

// The switch file goes into every mutated package, so it must compile at the oldest go version a module can
// declare: no 0o octal literals or other go1.13+ syntax.
func TestSwitchFileCompilesForGo111(t *testing.T) {
	fset := token.NewFileSet()
	file, err := parser.ParseFile(fset, "zz_mutate_switch.go", fmt.Sprintf(switchFile, "m"), 0)
	if err != nil {
		t.Fatal(err)
	}
	config := types.Config{GoVersion: "go1.11", Importer: importer.ForCompiler(fset, "source", nil)}
	if _, err := config.Check("example.com/m", fset, []*ast.File{file}, nil); err != nil {
		t.Fatal(err)
	}
}
