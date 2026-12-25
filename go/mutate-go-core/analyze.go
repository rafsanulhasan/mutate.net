package main

import (
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"go/ast"
	"go/token"
	"go/types"
	"sort"
	"strings"
	"unicode"
)

type siteKind int

const (
	// exprSite: (func() T { if __mutateIs(1) { return mutant }; return original }())
	exprSite siteKind = iota
	// stmtSite: func() { if __mutateIs(1) { mutant } else { original } }()
	stmtSite
	// branchSite: if __mutateIs(1) { mutant } else { original }
	branchSite
	// insertSite: if __mutateIs(1) { mutant }; in front of a case's statements (start = end)
	insertSite
)

type site struct {
	kind       siteKind
	start, end int
	typ        string // the closure's result type, for an exprSite
}

type mutation struct {
	id          string
	site        int
	start, end  int
	code        string
	original    string
	replacement string
	key         string
	static      bool // runs once per process: a package-level variable's initializer or an init function
}

type fileAnalysis struct {
	path      string // relative to the module root, forward slashes
	pkgName   string
	source    []byte
	sites     []site
	mutations []mutation // sorted by start
}

// analyzer walks one type-checked file.
type analyzer struct {
	fset      *token.FileSet
	info      *types.Info
	pkg       *types.Package
	file      *ast.File
	out       *fileAnalysis
	enabled   func(string) bool
	qualifier types.Qualifier
	stack     []ast.Node
	unnamed   bool // set when the qualifier met a package the file does not import
}

func analyzeFile(fset *token.FileSet, info *types.Info, pkg *types.Package, file *ast.File, path string, source []byte, enabled func(string) bool) *fileAnalysis {
	a := &analyzer{fset: fset, info: info, pkg: pkg, file: file, enabled: enabled}
	a.out = &fileAnalysis{path: path, pkgName: file.Name.Name, source: source}
	a.qualifier = a.qualify()
	ast.Walk(a, file)
	sort.SliceStable(a.out.mutations, func(i, j int) bool { return a.out.mutations[i].start < a.out.mutations[j].start })
	return a.out
}

// qualify names another package's types the way this file imports it.
func (a *analyzer) qualify() types.Qualifier {
	names := map[string]string{}
	imported := map[string]*types.Package{}
	for _, p := range a.pkg.Imports() {
		imported[p.Path()] = p
	}
	for _, spec := range a.file.Imports {
		path := strings.Trim(spec.Path.Value, "\"`")
		switch {
		case spec.Name != nil && spec.Name.Name == ".":
			names[path] = ""
		case spec.Name != nil && spec.Name.Name != "_":
			names[path] = spec.Name.Name
		case spec.Name == nil && imported[path] != nil:
			names[path] = imported[path].Name()
		}
	}
	return func(p *types.Package) string {
		if p == a.pkg {
			return ""
		}
		if name, ok := names[p.Path()]; ok {
			return name
		}
		a.unnamed = true
		return p.Name()
	}
}

func (a *analyzer) offset(pos token.Pos) int { return a.fset.Position(pos).Offset }

func (a *analyzer) text(start, end int) string { return string(a.out.source[start:end]) }

func (a *analyzer) Visit(n ast.Node) ast.Visitor {
	if n == nil {
		a.stack = a.stack[:len(a.stack)-1]
		return nil
	}
	switch n := n.(type) {
	case *ast.GenDecl:
		if n.Tok == token.CONST || n.Tok == token.IMPORT || n.Tok == token.TYPE {
			return nil
		}
	case *ast.FuncDecl:
		if n.Body == nil {
			return nil
		}
	case *ast.BinaryExpr:
		a.binary(n)
	case *ast.UnaryExpr:
		a.unary(n)
	case *ast.CallExpr:
		a.call(n)
	case *ast.IncDecStmt:
		a.incDec(n)
	case *ast.AssignStmt:
		a.assign(n)
	case *ast.BranchStmt:
		a.branch(n)
	case *ast.CaseClause:
		a.messageCase(n)
	case *ast.ReturnStmt:
		a.commands(n)
	case *ast.ArrayType, *ast.MapType, *ast.ChanType, *ast.FuncType, *ast.StructType, *ast.InterfaceType:
		// Types hold no code to mutate (array lengths are constants).
		return nil
	}
	a.stack = append(a.stack, n)
	return a
}

func (a *analyzer) addSite(kind siteKind, start, end int, typ string) int {
	a.out.sites = append(a.out.sites, site{kind: kind, start: start, end: end, typ: typ})
	return len(a.out.sites) - 1
}

func (a *analyzer) add(id string, s, start, end int, code, replacement string) {
	m := mutation{id: id, site: s, start: start, end: end, code: code, original: a.text(start, end), replacement: replacement}
	m.key = a.key(id, start, end, code)
	m.static = a.static()
	a.out.mutations = append(a.out.mutations, m)
}

// static: the node being visited runs once per process, while the package initializes: in a package-level var
// declaration's initializer or in an init function, and not in a function literal that runs later (one called on
// the spot, func() T { ... }(), still runs then).
func (a *analyzer) static() bool {
	for i := len(a.stack) - 1; i >= 0; i-- {
		switch n := a.stack[i].(type) {
		case *ast.FuncLit:
			if i == 0 {
				return false
			}
			call, ok := a.stack[i-1].(*ast.CallExpr)
			if !ok || call.Fun != ast.Expr(n) {
				return false
			}
		case *ast.FuncDecl:
			return n.Recv == nil && n.Name.Name == "init"
		case *ast.GenDecl:
			// Package level only: a var statement in a function runs with the function.
			_, top := a.stack[max(i-1, 0)].(*ast.File)
			return n.Tok == token.VAR && i > 0 && top
		}
	}
	return false
}

// key: the file, the enclosing function's name and text (whitespace ignored), the mutator, the mutant's position
// in the function (non-whitespace bytes before it) and its code. Edits elsewhere leave it unchanged.
func (a *analyzer) key(id string, start, end int, code string) string {
	memberName, memberStart, memberEnd := "", 0, len(a.out.source)
	for i := len(a.stack) - 1; i >= 0; i-- {
		if f, ok := a.stack[i].(*ast.FuncDecl); ok {
			memberName = f.Name.Name
			if f.Recv != nil && len(f.Recv.List) > 0 {
				memberName = types.ExprString(f.Recv.List[0].Type) + "." + memberName
			}
			memberStart, memberEnd = a.offset(f.Pos()), a.offset(f.End())
			break
		}
	}
	solid := func(s string) string {
		return strings.Map(func(r rune) rune {
			if unicode.IsSpace(r) {
				return -1
			}
			return r
		}, s)
	}
	content := strings.Join(strings.Fields(a.text(memberStart, memberEnd)), " ")
	position := fmt.Sprint(len(solid(a.text(memberStart, max(start, memberStart)))))
	length := fmt.Sprint(len(solid(a.text(start, end))))
	h := sha256.New()
	for _, part := range []string{a.out.path, memberName, content, id, position, length, code} {
		fmt.Fprintf(h, "%d:%s", len(part), part)
	}
	return hex.EncodeToString(h.Sum(nil))[:32]
}

// kindOf says what an operand's type allows.
func kindOf(t types.Type) (isNumeric, isInteger, isOrdered, isBool bool) {
	if t == nil {
		return
	}
	b, ok := t.Underlying().(*types.Basic)
	if !ok {
		return
	}
	info := b.Info()
	return info&types.IsNumeric != 0, info&types.IsInteger != 0, info&types.IsOrdered != 0, info&types.IsBoolean != 0
}

func allowed(needs operandKind, t types.Type) bool {
	isNumeric, isInteger, isOrdered, isBool := kindOf(t)
	switch needs {
	case numeric:
		return isNumeric
	case integer:
		return isInteger
	case ordered:
		return isOrdered
	case boolean:
		return isBool
	}
	return true
}

// resultType is the type a closure returning e must declare, or "" when it cannot be written here.
func (a *analyzer) resultType(e ast.Expr) string {
	tv, ok := a.info.Types[e]
	if !ok || tv.Type == nil {
		return ""
	}
	if b, ok := tv.Type.(*types.Basic); ok && b.Info()&types.IsUntyped != 0 {
		if b.Info()&types.IsBoolean != 0 {
			return "bool"
		}
		return ""
	}
	if _, ok := tv.Type.(*types.TypeParam); ok {
		return types.TypeString(tv.Type, a.qualifier)
	}
	a.unnamed = false
	name := types.TypeString(tv.Type, a.qualifier)
	if a.unnamed {
		return ""
	}
	return name
}

// inConstant: the node being visited sits in a larger constant expression, or in a switch case or index that
// the compiler checks for duplicate or out-of-range constants.
func (a *analyzer) inConstant() bool {
	if len(a.stack) == 0 {
		return false
	}
	switch parent := a.stack[len(a.stack)-1].(type) {
	case *ast.BinaryExpr, *ast.UnaryExpr, *ast.ParenExpr:
		return a.constant(parent.(ast.Expr))
	case *ast.CaseClause, *ast.IndexExpr, *ast.SliceExpr, *ast.KeyValueExpr:
		return true
	}
	return false
}

func (a *analyzer) constant(e ast.Expr) bool {
	tv, ok := a.info.Types[e]
	return ok && tv.Value != nil
}

func (a *analyzer) operandType(x, y ast.Expr) types.Type {
	if t := a.info.TypeOf(x); t != nil {
		if b, ok := t.(*types.Basic); !ok || b.Info()&types.IsUntyped == 0 {
			return t
		}
	}
	return a.info.TypeOf(y)
}

func (a *analyzer) binary(e *ast.BinaryExpr) {
	swaps := binarySwaps[e.Op]
	if len(swaps) == 0 || a.constant(e) {
		return
	}
	typ := a.resultType(e)
	if typ == "" {
		return
	}
	operand := a.operandType(e.X, e.Y)
	start, end := a.offset(e.Pos()), a.offset(e.End())
	opStart := a.offset(e.OpPos)
	opEnd := opStart + len(e.Op.String())
	s := -1
	for _, sw := range swaps {
		if !a.enabled(sw.id) || !allowed(sw.needs, operand) {
			continue
		}
		if e.Op == token.ADD && isString(operand) {
			continue
		}
		if s < 0 {
			s = a.addSite(exprSite, start, end, typ)
		}
		code := a.text(start, opStart) + sw.to.String() + a.text(opEnd, end)
		a.add(sw.id, s, start, end, code, code)
	}
}

func isString(t types.Type) bool {
	if t == nil {
		return false
	}
	b, ok := t.Underlying().(*types.Basic)
	return ok && b.Info()&types.IsString != 0
}

func (a *analyzer) unary(e *ast.UnaryExpr) {
	var id string
	switch e.Op {
	case token.SUB:
		id = negateRemoval
	case token.NOT:
		id = notRemoval
	default:
		return
	}
	if !a.enabled(id) {
		return
	}
	// A negative constant (index := -1) is mutated where it stands on its own, not inside a constant expression.
	if a.constant(e) && (e.Op != token.SUB || a.inConstant()) {
		return
	}
	typ := a.resultType(e)
	if typ == "" {
		return
	}
	start, end := a.offset(e.Pos()), a.offset(e.End())
	code := a.text(a.offset(e.X.Pos()), a.offset(e.X.End()))
	a.add(id, a.addSite(exprSite, start, end, typ), start, end, code, code)
}

func (a *analyzer) incDec(st *ast.IncDecStmt) {
	id, to := incToDec, "--"
	if st.Tok == token.DEC {
		id, to = decToInc, "++"
	}
	if !a.enabled(id) {
		return
	}
	start, end := a.offset(st.Pos()), a.offset(st.End())
	code := a.text(start, a.offset(st.TokPos)) + to
	a.add(id, a.addSite(stmtSite, start, end, ""), start, end, code, code)
}

func (a *analyzer) assign(st *ast.AssignStmt) {
	swaps := assignSwaps[st.Tok]
	if len(swaps) == 0 || len(st.Lhs) != 1 {
		return
	}
	operand := a.info.TypeOf(st.Lhs[0])
	start, end := a.offset(st.Pos()), a.offset(st.End())
	tokStart := a.offset(st.TokPos)
	tokEnd := tokStart + len(st.Tok.String())
	s := -1
	for _, sw := range swaps {
		if !a.enabled(sw.id) || !allowed(sw.needs, operand) || (st.Tok == token.ADD_ASSIGN && isString(operand)) {
			continue
		}
		if s < 0 {
			s = a.addSite(stmtSite, start, end, "")
		}
		code := a.text(start, tokStart) + sw.to.String() + a.text(tokEnd, end)
		a.add(sw.id, s, start, end, code, code)
	}
	if a.enabled(selfAssignRemoval) {
		if s < 0 {
			s = a.addSite(stmtSite, start, end, "")
		}
		code := a.text(start, tokStart) + "=" + a.text(tokEnd, end)
		a.add(selfAssignRemoval, s, start, end, code, code)
	}
}

// branch turns a break that leaves a loop into a continue.
func (a *analyzer) branch(st *ast.BranchStmt) {
	if st.Tok != token.BREAK || st.Label != nil || !a.enabled(breakToContinue) {
		return
	}
	for i := len(a.stack) - 1; i >= 0; i-- {
		switch a.stack[i].(type) {
		case *ast.ForStmt, *ast.RangeStmt:
			start, end := a.offset(st.Pos()), a.offset(st.End())
			a.add(breakToContinue, a.addSite(branchSite, start, end, ""), start, end, "continue", "continue")
			return
		case *ast.SwitchStmt, *ast.TypeSwitchStmt, *ast.SelectStmt, *ast.FuncLit, *ast.FuncDecl:
			return
		}
	}
}
