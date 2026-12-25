package main

import (
	"go/ast"
	"go/token"
	"go/types"
	"strings"
)

// Mutators for Bubble Tea, whose Update(msg) (model, command) is a reducer with effects.

// teaType says whether t is a type that Bubble Tea (v1 or v2) declares, and gives its name.
func teaType(t types.Type) (string, bool) {
	var name *types.TypeName
	switch t := t.(type) {
	case *types.Named:
		name = t.Obj()
	case *types.Alias:
		name = t.Obj()
	default:
		return "", false
	}
	if name.Pkg() == nil {
		return "", false
	}
	path := name.Pkg().Path()
	if i := strings.Index(path, "/vendor/"); i >= 0 {
		path = path[i+len("/vendor/"):]
	}
	switch strings.TrimSuffix(path, "/v2") {
	case "github.com/charmbracelet/bubbletea", "charm.land/bubbletea":
		return name.Name(), true
	}
	return "", false
}

func isCommand(t types.Type) bool {
	name, ok := teaType(t)
	return ok && name == "Cmd"
}

func isMessage(t types.Type) bool {
	name, ok := teaType(t)
	return ok && strings.HasSuffix(name, "Msg")
}

// enclosing is the function around the node being visited and its signature. The declaration is nil in a function
// literal.
func (a *analyzer) enclosing() (*ast.FuncDecl, *types.Signature) {
	for i := len(a.stack) - 1; i >= 0; i-- {
		switch f := a.stack[i].(type) {
		case *ast.FuncLit:
			s, _ := a.info.TypeOf(f).(*types.Signature)
			return nil, s
		case *ast.FuncDecl:
			if o, ok := a.info.Defs[f.Name].(*types.Func); ok {
				return f, o.Type().(*types.Signature)
			}
			return f, nil
		}
	}
	return nil, nil
}

// commands turns each command of a return statement into nil.
func (a *analyzer) commands(st *ast.ReturnStmt) {
	if !a.enabled(dropCommand) {
		return
	}
	_, s := a.enclosing()
	if s == nil || s.Results().Len() != len(st.Results) {
		return
	}
	for i, e := range st.Results {
		result := s.Results().At(i).Type()
		if !isCommand(result) || a.info.Types[e].IsNil() {
			continue
		}
		a.unnamed = false
		typ := types.TypeString(result, a.qualifier)
		if a.unnamed {
			continue
		}
		start, end := a.offset(e.Pos()), a.offset(e.End())
		a.add(dropCommand, a.addSite(exprSite, start, end, typ), start, end, "nil", "nil")
	}
}

// messageCase makes a case of a switch over the message return the model unchanged.
func (a *analyzer) messageCase(clause *ast.CaseClause) {
	if !a.enabled(ignoreAction) || len(clause.Body) == 0 || len(a.stack) < 2 {
		return
	}
	f, s := a.enclosing()
	if f == nil || s == nil || s.Results().Len() != 2 || !isCommand(s.Results().At(1).Type()) {
		return
	}
	message, model := messageAndModel(s)
	if message == nil || model == nil || !a.switchesOn(a.stack[len(a.stack)-2], message) {
		return
	}
	start, end := a.offset(clause.Body[0].Pos()), a.offset(clause.Body[len(clause.Body)-1].End())
	at := a.offset(clause.Colon) + 1
	if len(clause.Body) == 1 {
		switch only := clause.Body[0].(type) {
		case *ast.SwitchStmt, *ast.TypeSwitchStmt:
			// Its own cases get the mutant.
			return
		case *ast.ReturnStmt:
			// Nothing but the command changes: that is store.effect.drop-command, or no change at all.
			if len(only.Results) == 2 && a.names(only.Results[0], model) {
				return
			}
		}
	}
	inner := a.pkg.Scope().Innermost(clause.Colon)
	if start <= at || inner == nil {
		return
	}
	// The model's name must still mean the model here.
	if _, found := inner.LookupParent(model.Name(), clause.Colon); found != types.Object(model) {
		return
	}
	code := "return " + model.Name() + ", nil"
	a.add(ignoreAction, a.addSite(insertSite, at, at, ""), start, end, code, code)
}

// messageAndModel finds the message a function gets and the model it gives back: the receiver, or a parameter.
func messageAndModel(s *types.Signature) (message, model *types.Var) {
	usable := func(v *types.Var) bool {
		return v != nil && v.Name() != "" && v.Name() != "_" && types.AssignableTo(v.Type(), s.Results().At(0).Type())
	}
	if usable(s.Recv()) {
		model = s.Recv()
	}
	for i := 0; i < s.Params().Len(); i++ {
		p := s.Params().At(i)
		if isMessage(p.Type()) {
			if message == nil {
				message = p
			}
		} else if model == nil && usable(p) {
			model = p
		}
	}
	return message, model
}

func (a *analyzer) names(e ast.Expr, v *types.Var) bool {
	id, ok := e.(*ast.Ident)
	return ok && a.info.Uses[id] == types.Object(v)
}

// switchesOn: the switch looks at the message in its tag or in one of its cases, also under the name that a type
// switch around it gives the message.
func (a *analyzer) switchesOn(node ast.Node, message *types.Var) bool {
	looked := []ast.Node{}
	var body *ast.BlockStmt
	switch s := node.(type) {
	case *ast.TypeSwitchStmt:
		looked = append(looked, s.Assign)
		body = s.Body
	case *ast.SwitchStmt:
		if s.Init != nil {
			looked = append(looked, s.Init)
		}
		if s.Tag != nil {
			looked = append(looked, s.Tag)
		}
		body = s.Body
	default:
		return false
	}
	for _, clause := range body.List {
		for _, e := range clause.(*ast.CaseClause).List {
			looked = append(looked, e)
		}
	}
	renamed := map[token.Pos]bool{}
	for _, n := range a.stack {
		if s, ok := n.(*ast.TypeSwitchStmt); ok {
			if assign, ok := s.Assign.(*ast.AssignStmt); ok && a.mentions(assign.Rhs[0], message, renamed) {
				renamed[assign.Lhs[0].Pos()] = true
			}
		}
	}
	for _, n := range looked {
		if a.mentions(n, message, renamed) {
			return true
		}
	}
	return false
}

func (a *analyzer) mentions(n ast.Node, message *types.Var, renamed map[token.Pos]bool) bool {
	found := false
	ast.Inspect(n, func(n ast.Node) bool {
		if id, ok := n.(*ast.Ident); ok {
			if used := a.info.Uses[id]; used != nil && (used == types.Object(message) || renamed[used.Pos()]) {
				found = true
			}
		}
		return !found
	})
	return found
}
