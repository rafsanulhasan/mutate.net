package calculator

// TokenKind tells the pieces of an expression apart.
type TokenKind int

// The kinds of tokens.
const (
	TokenNumber TokenKind = iota
	TokenName
	TokenSymbol
	TokenEnd
)

// Token is one piece of an expression, and where it starts.
type Token struct {
	Kind     TokenKind
	Text     string
	Value    float64
	Position int
}
