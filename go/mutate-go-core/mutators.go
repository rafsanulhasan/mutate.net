package main

import (
	"fmt"
	"go/token"
	"strings"
)

// operandKind says which operand types an operator swap may be made for.
type operandKind int

const (
	anyOperand operandKind = iota
	numeric                // integers, floats and complex numbers
	integer                // integers only
	ordered                // integers, floats and strings
	boolean
)

type swap struct {
	to    token.Token
	id    string
	needs operandKind
}

// binarySwaps covers Gremlins' default set (arithmetic base, conditionals boundary and negation) plus its
// optional logical and bitwise inversions.
var binarySwaps = map[token.Token][]swap{
	token.ADD:     {{token.SUB, "arith.plus-to-minus", numeric}},
	token.SUB:     {{token.ADD, "arith.minus-to-plus", numeric}},
	token.MUL:     {{token.QUO, "arith.mul-to-div", numeric}},
	token.QUO:     {{token.MUL, "arith.div-to-mul", numeric}},
	token.REM:     {{token.MUL, "arith.mod-to-mul", integer}},
	token.LSS:     {{token.LEQ, "rel.lt-to-le", ordered}, {token.GEQ, "rel.lt-to-ge", ordered}},
	token.LEQ:     {{token.LSS, "rel.le-to-lt", ordered}, {token.GTR, "rel.le-to-gt", ordered}},
	token.GTR:     {{token.GEQ, "rel.gt-to-ge", ordered}, {token.LEQ, "rel.gt-to-le", ordered}},
	token.GEQ:     {{token.GTR, "rel.ge-to-gt", ordered}, {token.LSS, "rel.ge-to-lt", ordered}},
	token.EQL:     {{token.NEQ, "eq.eq-to-ne", anyOperand}},
	token.NEQ:     {{token.EQL, "eq.ne-to-eq", anyOperand}},
	token.LAND:    {{token.LOR, "logic.and-to-or", boolean}},
	token.LOR:     {{token.LAND, "logic.or-to-and", boolean}},
	token.AND:     {{token.OR, "bit.and-to-or", integer}},
	token.OR:      {{token.AND, "bit.or-to-and", integer}},
	token.XOR:     {{token.AND, "bit.xor-to-and", integer}},
	token.AND_NOT: {{token.AND, "bit.and-not-to-and", integer}},
	token.SHL:     {{token.SHR, "bit.shl-to-shr", integer}},
	token.SHR:     {{token.SHL, "bit.shr-to-shl", integer}},
}

var assignSwaps = map[token.Token][]swap{
	token.ADD_ASSIGN:     {{token.SUB_ASSIGN, "assign.add-to-sub", numeric}},
	token.SUB_ASSIGN:     {{token.ADD_ASSIGN, "assign.sub-to-add", numeric}},
	token.MUL_ASSIGN:     {{token.QUO_ASSIGN, "assign.mul-to-div", numeric}},
	token.QUO_ASSIGN:     {{token.MUL_ASSIGN, "assign.div-to-mul", numeric}},
	token.REM_ASSIGN:     {{token.MUL_ASSIGN, "assign.mod-to-mul", integer}},
	token.AND_ASSIGN:     {{token.OR_ASSIGN, "assign.and-to-or", integer}},
	token.OR_ASSIGN:      {{token.AND_ASSIGN, "assign.or-to-and", integer}},
	token.XOR_ASSIGN:     {{token.AND_ASSIGN, "assign.xor-to-and", integer}},
	token.SHL_ASSIGN:     {{token.SHR_ASSIGN, "assign.shl-to-shr", integer}},
	token.SHR_ASSIGN:     {{token.SHL_ASSIGN, "assign.shr-to-shl", integer}},
	token.AND_NOT_ASSIGN: {{token.AND_ASSIGN, "assign.and-not-to-and", integer}},
}

const (
	incToDec          = "update.inc-to-dec"
	decToInc          = "update.dec-to-inc"
	negateRemoval     = "unary.negate-removal"
	notRemoval        = "unary.not-removal"
	breakToContinue   = "loop.break-to-continue"
	selfAssignRemoval = "assign.to-plain"
	ignoreAction      = "store.reducer.ignore-action"
	dropCommand       = "store.effect.drop-command"
)

type descriptor struct{ id, description string }

func catalog() []descriptor {
	var all []descriptor
	add := func(table map[token.Token][]swap) {
		for from, swaps := range table {
			for _, s := range swaps {
				all = append(all, descriptor{s.id, fmt.Sprintf("%s to %s", from, s.to)})
			}
		}
	}
	add(binarySwaps)
	add(assignSwaps)
	all = append(all,
		descriptor{incToDec, "x++ to x--"},
		descriptor{decToInc, "x-- to x++"},
		descriptor{negateRemoval, "-x to x"},
		descriptor{notRemoval, "!x to x"},
		descriptor{breakToContinue, "break to continue in a loop"},
		descriptor{selfAssignRemoval, "x += y to x = y (any compound assignment)"},
		descriptor{ignoreAction, "a case of a Bubble Tea Update returns the model it was given"},
		descriptor{dropCommand, "a returned tea.Cmd to nil"},
	)
	all = append(all, operatorDescriptors()...)
	sortDescriptors(all)
	return all
}

func sortDescriptors(all []descriptor) {
	for i := 1; i < len(all); i++ {
		for j := i; j > 0 && all[j].id < all[j-1].id; j-- {
			all[j], all[j-1] = all[j-1], all[j]
		}
	}
}

// matches says whether pattern (an id, or a "group.*" prefix) names mutator id.
func matches(pattern, id string) bool {
	if group, ok := strings.CutSuffix(pattern, ".*"); ok {
		return strings.SplitN(id, ".", 2)[0] == group
	}
	return pattern == id
}
