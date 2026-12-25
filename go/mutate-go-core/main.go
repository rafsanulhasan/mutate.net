// mutate-go-core finds and numbers the mutants of a Go module and writes them all into its sources behind a
// runtime switch (mutant schemata). The .NET tool builds each package's test binary once and runs it per mutant.
//
//	mutate-go-core instrument --root <module dir> [--out <dir>] [--go <go>] [--mutate <glob>]...
//	    [--exclude-mutator <id>]... [--skip <id,id,...>]
//	    JSON on stdout: { files, mutants, errors, placed: { <file>: [[id, start, end], ...] }, packages }.
//	    With --out, the instrumented files (and a switch file per mutated package) are written there.
//	mutate-go-core coverage --root <module dir> --profile <file> [--mutate <glob>]...
//	    The lines and functions of a coverage profile of "go test", in the JSON of CodeCoverage.Parse.
//	mutate-go-core list-mutators
package main

import (
	"bytes"
	"encoding/json"
	"fmt"
	"go/ast"
	"go/importer"
	"go/parser"
	"go/token"
	"go/types"
	"io"
	"os"
	"os/exec"
	"path"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
)

type options struct {
	root, out, goTool, profile string
	mutate, exclude            []string
	skip                       map[int]bool
}

func parseArgs(args []string) (options, error) {
	o := options{goTool: "go", skip: map[int]bool{}}
	for i := 0; i < len(args); i++ {
		arg := args[i]
		value := func() (string, error) {
			i++
			if i >= len(args) {
				return "", fmt.Errorf("%s needs a value", arg)
			}
			return args[i], nil
		}
		v := ""
		var err error
		switch arg {
		case "--root", "--out", "--go", "--profile", "--mutate", "--exclude-mutator", "--skip":
			if v, err = value(); err != nil {
				return o, err
			}
		default:
			return o, fmt.Errorf("unknown option %s", arg)
		}
		switch arg {
		case "--root":
			o.root = v
		case "--out":
			o.out = v
		case "--go":
			o.goTool = v
		case "--profile":
			o.profile = v
		case "--mutate":
			o.mutate = append(o.mutate, v)
		case "--exclude-mutator":
			o.exclude = append(o.exclude, v)
		case "--skip":
			for _, s := range strings.Split(v, ",") {
				if s = strings.TrimSpace(s); s == "" {
					continue
				}
				id, err := strconv.Atoi(s)
				if err != nil {
					return o, fmt.Errorf("--skip: %q is not a mutant id", s)
				}
				o.skip[id] = true
			}
		}
	}
	return o, nil
}

type listedPackage struct {
	ImportPath   string
	Name         string
	Dir          string
	GoFiles      []string
	CgoFiles     []string
	TestGoFiles  []string
	XTestGoFiles []string
	Export       string
	DepOnly      bool
	ImportMap    map[string]string
	Error        *struct{ Err string }
}

type location struct {
	StartLine   int `json:"startLine"`
	StartColumn int `json:"startColumn"`
	EndLine     int `json:"endLine"`
	EndColumn   int `json:"endColumn"`
	SpanStart   int `json:"spanStart"`
	SpanLength  int `json:"spanLength"`
}

type mutantJSON struct {
	ID              int      `json:"id"`
	Key             string   `json:"key"`
	MutatorID       string   `json:"mutatorId"`
	Description     string   `json:"description"`
	FilePath        string   `json:"filePath"`
	Location        location `json:"location"`
	OriginalText    string   `json:"originalText"`
	ReplacementText string   `json:"replacementText"`
	Status          string   `json:"status"`
	// Static: the mutant's code runs once per process, while the package initializes.
	Static bool `json:"static,omitempty"`
}

type packageJSON struct {
	ImportPath string `json:"importPath"`
	Dir        string `json:"dir"`
	HasTests   bool   `json:"hasTests"`
}

func listPackages(o options) ([]listedPackage, error) {
	cmd := exec.Command(o.goTool, "list", "-e", "-deps", "-export",
		"-json=ImportPath,Name,Dir,GoFiles,CgoFiles,TestGoFiles,XTestGoFiles,Export,DepOnly,ImportMap,Error", "./...")
	cmd.Dir = o.root
	cmd.Env = append(os.Environ(), "GOWORK=off")
	var stderr bytes.Buffer
	cmd.Stderr = &stderr
	out, err := cmd.Output()
	if err != nil && len(out) == 0 {
		return nil, fmt.Errorf("go list failed: %v %s", err, strings.TrimSpace(stderr.String()))
	}
	var packages []listedPackage
	decoder := json.NewDecoder(bytes.NewReader(out))
	for {
		var p listedPackage
		if err := decoder.Decode(&p); err == io.EOF {
			break
		} else if err != nil {
			return nil, err
		}
		packages = append(packages, p)
	}
	return packages, nil
}

func instrument(o options) (map[string]any, error) {
	root, err := filepath.Abs(o.root)
	if err != nil {
		return nil, err
	}
	o.root = root
	include, exclude, err := globs(o.mutate)
	if err != nil {
		return nil, err
	}
	packages, err := listPackages(o)
	if err != nil {
		return nil, err
	}
	exports := map[string]string{}
	for _, p := range packages {
		if p.Export != "" {
			exports[p.ImportPath] = p.Export
		}
	}
	enabled := func(id string) bool {
		for _, pattern := range o.exclude {
			if matches(pattern, id) {
				return false
			}
		}
		return true
	}

	var errors []string
	var files []*fileAnalysis
	var packageList []packageJSON
	switches := map[string]string{} // package dir (relative) -> package name
	fset := token.NewFileSet()
	lookup := func(importPath string) (io.ReadCloser, error) {
		file, ok := exports[importPath]
		if !ok {
			return nil, fmt.Errorf("no export data for %s", importPath)
		}
		return os.Open(file)
	}
	imports := newImporter(fset, lookup, packages)
	for _, p := range packages {
		if p.DepOnly {
			continue
		}
		dir, _ := filepath.Rel(root, p.Dir)
		dir = filepath.ToSlash(dir)
		if p.Error != nil {
			errors = append(errors, fmt.Sprintf("%s: %s", p.ImportPath, p.Error.Err))
			continue
		}
		packageList = append(packageList, packageJSON{p.ImportPath, dir, len(p.TestGoFiles)+len(p.XTestGoFiles) > 0})
		var selected []string
		for _, name := range p.GoFiles {
			relative := path.Join(dir, name)
			if include(relative) && !exclude(relative) {
				selected = append(selected, name)
			}
		}
		if len(selected) == 0 {
			continue
		}
		if len(p.CgoFiles) > 0 {
			errors = append(errors, fmt.Sprintf("%s: packages that use cgo are not supported yet", p.ImportPath))
			continue
		}
		var parsed []*ast.File
		sources := map[*ast.File][]byte{}
		for _, name := range p.GoFiles {
			source, err := os.ReadFile(filepath.Join(p.Dir, name))
			if err != nil {
				return nil, err
			}
			f, err := parser.ParseFile(fset, filepath.Join(p.Dir, name), source, parser.ParseComments)
			if err != nil {
				return nil, err
			}
			parsed = append(parsed, f)
			sources[f] = source
		}
		info := &types.Info{Types: map[ast.Expr]types.TypeAndValue{}, Defs: map[*ast.Ident]types.Object{}, Uses: map[*ast.Ident]types.Object{}}
		config := types.Config{Importer: imports, Error: func(error) {}}
		pkg, _ := config.Check(p.ImportPath, fset, parsed, info)
		for i, f := range parsed {
			name := p.GoFiles[i]
			if !contains(selected, name) || generated(f) {
				continue
			}
			analysis := analyzeFile(fset, info, pkg, f, path.Join(dir, name), sources[f], enabled)
			if len(analysis.mutations) > 0 {
				files = append(files, analysis)
				switches[dir] = p.Name
			}
		}
	}
	sort.Slice(files, func(i, j int) bool { return files[i].path < files[j].path })

	descriptions := map[string]string{}
	for _, d := range catalog() {
		descriptions[d.id] = d.description
	}
	var mutants []mutantJSON
	placedByFile := map[string][][3]int{}
	var fileNames []string
	for _, f := range files {
		first := len(mutants) + 1
		lines := newLineIndex(f.source)
		for _, m := range f.mutations {
			startLine, startColumn := lines.position(m.start)
			endLine, endColumn := lines.position(m.end)
			spanStart := lines.utf16Offset(m.start)
			mutants = append(mutants, mutantJSON{
				ID: len(mutants) + 1, Key: m.key, MutatorID: m.id, Description: descriptions[m.id], FilePath: f.path,
				Location:     location{startLine, startColumn, endLine, endColumn, spanStart, lines.utf16Offset(m.end) - spanStart},
				OriginalText: m.original, ReplacementText: m.replacement, Status: "Pending", Static: m.static,
			})
		}
		code, placed := place(f, func(i int) int { return first + i }, o.skip)
		ranges := make([][3]int, 0, len(placed))
		for _, p := range placed {
			ranges = append(ranges, [3]int{p.id, p.start, p.end})
		}
		placedByFile[f.path] = ranges
		fileNames = append(fileNames, f.path)
		if o.out != "" {
			if err := os.WriteFile(filepath.Join(o.out, filepath.FromSlash(f.path)), []byte(code), 0o644); err != nil {
				return nil, err
			}
		}
	}
	if o.out != "" {
		for dir, name := range switches {
			target := filepath.Join(o.out, filepath.FromSlash(dir), "zz_mutate_switch.go")
			if err := os.WriteFile(target, []byte(fmt.Sprintf(switchFile, name)), 0o644); err != nil {
				return nil, err
			}
		}
	}
	if mutants == nil {
		mutants = []mutantJSON{}
	}
	if errors == nil {
		errors = []string{}
	}
	return map[string]any{"files": fileNames, "mutants": mutants, "errors": errors, "placed": placedByFile, "packages": packageList}, nil
}

// generated reports a file marked "Code generated ... DO NOT EDIT.".
func generated(f *ast.File) bool {
	for _, group := range f.Comments {
		if group.Pos() > f.Package {
			break
		}
		for _, c := range group.List {
			if strings.HasPrefix(c.Text, "// Code generated ") && strings.HasSuffix(c.Text, " DO NOT EDIT.") {
				return true
			}
		}
	}
	return false
}

func contains(list []string, s string) bool {
	for _, v := range list {
		if v == s {
			return true
		}
	}
	return false
}

func run(args []string) error {
	if len(args) == 0 {
		return fmt.Errorf("usage: mutate-go-core instrument|coverage|list-mutators --root <dir> [--out <dir>]")
	}
	switch args[0] {
	case "instrument", "coverage":
		o, err := parseArgs(args[1:])
		if err != nil {
			return err
		}
		if o.root == "" {
			return fmt.Errorf("--root is required")
		}
		work := instrument
		if args[0] == "coverage" {
			work = coverage
		}
		result, err := work(o)
		if err != nil {
			return err
		}
		return json.NewEncoder(os.Stdout).Encode(result)
	case "list-mutators":
		for _, d := range catalog() {
			fmt.Printf("%s\t%s\n", d.id, d.description)
		}
		return nil
	}
	return fmt.Errorf("unknown command %s; use instrument, coverage or list-mutators", args[0])
}

func main() {
	if err := run(os.Args[1:]); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(2)
	}
}

// fallbackImporter reads compiled export data and, when the installed Go writes a format newer than this
// engine was built to read, type-checks the imported packages from their sources (which go list already
// found) instead. Slower, but it works with any Go version, so the engine need not match the user's Go.
type fallbackImporter struct {
	gc       types.Importer
	source   *sourceImporter
	fallBack bool
}

func newImporter(fset *token.FileSet, lookup importer.Lookup, packages []listedPackage) *fallbackImporter {
	listed := map[string]*listedPackage{}
	for i := range packages {
		listed[packages[i].ImportPath] = &packages[i]
	}
	return &fallbackImporter{
		gc:     importer.ForCompiler(fset, "gc", lookup),
		source: &sourceImporter{fset: fset, listed: listed, checked: map[string]*types.Package{}},
	}
}

func (f *fallbackImporter) Import(importPath string) (*types.Package, error) {
	if !f.fallBack {
		pkg, err := importGC(f.gc, importPath)
		if err == nil {
			return pkg, nil
		}
		if !strings.Contains(err.Error(), "export data version") {
			return nil, err
		}
		f.fallBack = true
	}
	return f.source.Import(importPath)
}

func importGC(gc types.Importer, importPath string) (pkg *types.Package, err error) {
	defer func() {
		if r := recover(); r != nil {
			err = fmt.Errorf("%v", r)
		}
	}()
	return gc.Import(importPath)
}

// sourceImporter type-checks packages from the files go list reported, dependencies first, ignoring type
// errors (cgo files are left out), and keeps each one for the next importer.
type sourceImporter struct {
	fset    *token.FileSet
	listed  map[string]*listedPackage
	checked map[string]*types.Package
}

func (s *sourceImporter) Import(importPath string) (*types.Package, error) {
	if importPath == "unsafe" {
		return types.Unsafe, nil
	}
	if pkg, ok := s.checked[importPath]; ok {
		return pkg, nil
	}
	p, ok := s.listed[importPath]
	if !ok {
		return nil, fmt.Errorf("package %s was not listed", importPath)
	}
	var files []*ast.File
	for _, name := range p.GoFiles {
		f, err := parser.ParseFile(s.fset, filepath.Join(p.Dir, name), nil, parser.SkipObjectResolution)
		if err != nil {
			return nil, err
		}
		files = append(files, f)
	}
	config := types.Config{
		Importer:         importerFunc(func(path string) (*types.Package, error) { return s.Import(mapped(p, path)) }),
		Error:            func(error) {},
		IgnoreFuncBodies: true,
		FakeImportC:      true,
	}
	pkg, _ := config.Check(importPath, s.fset, files, nil)
	s.checked[importPath] = pkg
	return pkg, nil
}

func mapped(p *listedPackage, importPath string) string {
	if actual, ok := p.ImportMap[importPath]; ok {
		return actual
	}
	return importPath
}

type importerFunc func(string) (*types.Package, error)

func (f importerFunc) Import(importPath string) (*types.Package, error) { return f(importPath) }
