package main

import (
	"bufio"
	"fmt"
	"go/ast"
	"go/parser"
	"go/token"
	"os"
	"path"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
)

// profileBlock is a line of a coverage profile: a run of statements that run together. Positions are lines and byte columns
// from 1; the end is not included.
type profileBlock struct {
	startLine, startColumn, endLine, endColumn int
	covered                                    bool
}

func (b profileBlock) holds(line, column int) bool {
	return (line > b.startLine || line == b.startLine && column >= b.startColumn) &&
		(line < b.endLine || line == b.endLine && column < b.endColumn)
}

// within tells whether b lies in other: go nests no blocks, but a function literal has blocks of its own inside its statement.
func (b profileBlock) within(other profileBlock) bool {
	return other.holds(b.startLine, b.startColumn) &&
		(b.endLine < other.endLine || b.endLine == other.endLine && b.endColumn <= other.endColumn)
}

var profileLine = regexp.MustCompile(`^(.+):(\d+)\.(\d+),(\d+)\.(\d+) \d+ (\d+)$`)
var moduleLine = regexp.MustCompile(`(?m)^\s*module\s+"?([^\s"]+)`)

// readProfile reads what "go test -coverprofile" writes, by file name. A block is in it once for every test binary.
func readProfile(name string) (map[string][]profileBlock, error) {
	file, err := os.Open(name)
	if err != nil {
		return nil, err
	}
	defer file.Close()
	found := map[string]map[profileBlock]bool{}
	scanner := bufio.NewScanner(file)
	for scanner.Scan() {
		m := profileLine.FindStringSubmatch(scanner.Text())
		if m == nil {
			continue
		}
		var n [5]int
		for i := range n {
			n[i], _ = strconv.Atoi(m[i+2])
		}
		if found[m[1]] == nil {
			found[m[1]] = map[profileBlock]bool{}
		}
		key := profileBlock{n[0], n[1], n[2], n[3], false}
		found[m[1]][key] = found[m[1]][key] || n[4] > 0
	}
	if err := scanner.Err(); err != nil {
		return nil, err
	}
	blocks := map[string][]profileBlock{}
	for name, keys := range found {
		for key, covered := range keys {
			key.covered = covered
			blocks[name] = append(blocks[name], key)
		}
	}
	return blocks, nil
}

type fileCoverage struct {
	Lines   [][2]int `json:"lines"`
	Methods [][2]any `json:"methods"`
	// Functions within one line: the statement around a function literal runs without it.
	Parts [][3]any `json:"parts"`
}

// coverage turns a coverage profile into lines and functions: a line counts when a statement is on it, and a function when it
// has a statement. Go's tools do not tell the ways a condition went.
func coverage(o options) (map[string]any, error) {
	manifest, err := os.ReadFile(filepath.Join(o.root, "go.mod"))
	if err != nil {
		return nil, err
	}
	module := moduleLine.FindSubmatch(manifest)
	if module == nil {
		return nil, fmt.Errorf("%s names no module", filepath.Join(o.root, "go.mod"))
	}
	include, exclude, err := globs(o.mutate)
	if err != nil {
		return nil, err
	}
	profile, err := readProfile(o.profile)
	if err != nil {
		return nil, err
	}
	files := map[string]fileCoverage{}
	for name, blocks := range profile {
		relative, ok := strings.CutPrefix(name, string(module[1])+"/")
		if !ok || !include(relative) || exclude(relative) {
			continue
		}
		source, err := os.ReadFile(filepath.Join(o.root, filepath.FromSlash(relative)))
		if err != nil {
			return nil, err
		}
		result, err := coverFile(path.Base(relative), source, blocks)
		if err != nil {
			return nil, err
		}
		files[relative] = result
	}
	return map[string]any{"branches": false, "files": files}, nil
}

func coverFile(name string, source []byte, blocks []profileBlock) (fileCoverage, error) {
	fset := token.NewFileSet()
	file, err := parser.ParseFile(fset, name, source, parser.SkipObjectResolution)
	if err != nil {
		return fileCoverage{}, err
	}
	at := func(pos token.Pos) token.Position { return fset.PositionFor(pos, false) }
	// The innermost block around a position; nil for one go does not count.
	around := func(pos token.Pos) *profileBlock {
		p := at(pos)
		var best *profileBlock
		for i := range blocks {
			if blocks[i].holds(p.Line, p.Column) && (best == nil || blocks[i].within(*best)) {
				best = &blocks[i]
			}
		}
		return best
	}
	lines := map[int]bool{}
	mark := func(from, to token.Pos) {
		if block := around(from); block != nil {
			for line := at(from).Line; line <= at(to-1).Line; line++ {
				lines[line] = lines[line] || block.covered
			}
		}
	}
	result := fileCoverage{Lines: [][2]int{}, Methods: [][2]any{}, Parts: [][3]any{}}
	function := func(name string, body *ast.BlockStmt) {
		if body == nil || len(body.List) == 0 {
			return
		}
		if block := around(body.List[0].Pos()); block != nil {
			start := at(body.Pos())
			name := fmt.Sprintf("%s:%d:%d", name, start.Line, start.Column)
			result.Methods = append(result.Methods, [2]any{name, number(block.covered)})
			if start.Line == at(body.End()).Line {
				result.Parts = append(result.Parts, [3]any{name, start.Line, number(block.covered)})
			}
		}
	}
	ast.Inspect(file, func(n ast.Node) bool {
		switch s := n.(type) {
		case *ast.FuncDecl:
			function(s.Name.Name, s.Body)
		case *ast.FuncLit:
			function("func", s.Body)
		// The lines of a compound statement are those of its head; its body has statements of its own.
		case *ast.IfStmt:
			mark(s.Pos(), s.Body.Pos())
		case *ast.ForStmt:
			mark(s.Pos(), s.Body.Pos())
		case *ast.RangeStmt:
			mark(s.Pos(), s.Body.Pos())
		case *ast.SwitchStmt:
			mark(s.Pos(), s.Body.Pos())
		case *ast.TypeSwitchStmt:
			mark(s.Pos(), s.Body.Pos())
		case *ast.SelectStmt:
			mark(s.Pos(), s.Body.Pos())
		case *ast.BlockStmt, *ast.CaseClause, *ast.CommClause, *ast.LabeledStmt, *ast.EmptyStmt:
		case ast.Stmt:
			if literal := firstLiteral(s); literal != nil {
				// What is in a function literal runs when it is called.
				mark(s.Pos(), literal.Body.Pos()+1)
			} else {
				mark(s.Pos(), s.End())
			}
		}
		return true
	})
	for line, covered := range lines {
		result.Lines = append(result.Lines, [2]int{line, number(covered)})
	}
	sort.Slice(result.Lines, func(i, j int) bool { return result.Lines[i][0] < result.Lines[j][0] })
	return result, nil
}

func firstLiteral(s ast.Stmt) (first *ast.FuncLit) {
	ast.Inspect(s, func(n ast.Node) bool {
		if literal, ok := n.(*ast.FuncLit); ok && first == nil {
			first = literal
		}
		return first == nil
	})
	return first
}

func number(covered bool) int {
	if covered {
		return 1
	}
	return 0
}
