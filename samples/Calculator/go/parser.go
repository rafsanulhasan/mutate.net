package calculator

// Parser works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
// then ^ (right to left), then !.
type Parser struct {
	tokens    []Token
	variables map[string]float64
	next      int
}

// NewParser makes a parser over tokens that end with an end token.
func NewParser(tokens []Token, variables map[string]float64) *Parser {
	return &Parser{tokens: tokens, variables: variables}
}

// Evaluate works out the whole expression.
func (p *Parser) Evaluate() (float64, error) {
	value, err := p.sum()
	if err != nil {
		return 0, err
	}

	if token := p.current(); token.Kind != TokenEnd {
		return 0, errorf("unexpected '%s' at %d", token.Text, token.Position)
	}

	return value, nil
}

func (p *Parser) current() Token {
	return p.tokens[p.next]
}

func (p *Parser) sum() (float64, error) {
	value, err := p.product()
	for err == nil {
		var right float64
		switch {
		case p.accept("+"):
			right, err = p.product()
			value += right
		case p.accept("-"):
			right, err = p.product()
			value -= right
		default:
			return value, nil
		}
	}

	return 0, err
}

func (p *Parser) product() (float64, error) {
	value, err := p.signed()
	for err == nil {
		var right float64
		switch {
		case p.accept("*"):
			right, err = p.signed()
			value *= right
		case p.accept("/"):
			if right, err = p.signed(); err == nil {
				value, err = Divide(value, right)
			}
		case p.accept("%"):
			if right, err = p.signed(); err == nil {
				value, err = Modulo(value, right)
			}
		default:
			return value, nil
		}
	}

	return 0, err
}

func (p *Parser) signed() (float64, error) {
	if p.accept("-") {
		value, err := p.signed()
		return -value, err
	}

	if p.accept("+") {
		return p.signed()
	}

	return p.power()
}

func (p *Parser) power() (float64, error) {
	value, err := p.postfix()
	if err != nil || !p.accept("^") {
		return value, err
	}

	exponent, err := p.signed()
	if err != nil {
		return 0, err
	}

	return Power(value, exponent)
}

func (p *Parser) postfix() (float64, error) {
	value, err := p.primary()
	for err == nil && p.accept("!") {
		value, err = Factorial(value)
	}

	return value, err
}

func (p *Parser) primary() (float64, error) {
	token := p.current()
	if token.Kind == TokenNumber {
		p.next++
		return token.Value, nil
	}

	if token.Kind == TokenName {
		p.next++
		if !p.accept("(") {
			return p.variable(token.Text)
		}

		arguments, err := p.arguments()
		if err != nil {
			return 0, err
		}

		return Call(token.Text, arguments)
	}

	if p.accept("(") {
		value, err := p.sum()
		if err != nil {
			return 0, err
		}

		return value, p.expect(")")
	}

	if token.Kind == TokenEnd {
		return 0, errorf("the expression is not complete")
	}

	return 0, errorf("unexpected '%s' at %d", token.Text, token.Position)
}

func (p *Parser) arguments() ([]float64, error) {
	if p.accept(")") {
		return nil, nil
	}

	var arguments []float64
	for {
		value, err := p.sum()
		if err != nil {
			return nil, err
		}

		arguments = append(arguments, value)
		if !p.accept(",") {
			return arguments, p.expect(")")
		}
	}
}

func (p *Parser) variable(name string) (float64, error) {
	value, ok := p.variables[name]
	if !ok {
		return 0, errorf("unknown name '%s'", name)
	}

	return value, nil
}

func (p *Parser) accept(symbol string) bool {
	if token := p.current(); token.Kind == TokenSymbol && token.Text == symbol {
		p.next++
		return true
	}

	return false
}

func (p *Parser) expect(symbol string) error {
	if !p.accept(symbol) {
		return errorf("expected '%s' at %d", symbol, p.current().Position)
	}

	return nil
}
