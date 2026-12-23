namespace Calculator;

/// <summary>
/// Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
/// then ^ (right to left), then !.
/// </summary>
public sealed class Parser(IReadOnlyList<Token> tokens, IReadOnlyDictionary<string, double> variables)
{
    private int _next;

    public double Evaluate()
    {
        double value = Sum();
        if (Current.Kind != TokenKind.End)
        {
            throw new CalculatorException($"unexpected '{Current.Text}' at {Current.Position}");
        }

        return value;
    }

    private Token Current => tokens[_next];

    private double Sum()
    {
        double value = Product();
        while (true)
        {
            if (Accept("+"))
            {
                value += Product();
            }
            else if (Accept("-"))
            {
                value -= Product();
            }
            else
            {
                return value;
            }
        }
    }

    private double Product()
    {
        double value = Signed();
        while (true)
        {
            if (Accept("*"))
            {
                value *= Signed();
            }
            else if (Accept("/"))
            {
                value = Arithmetic.Divide(value, Signed());
            }
            else if (Accept("%"))
            {
                value = Arithmetic.Modulo(value, Signed());
            }
            else
            {
                return value;
            }
        }
    }

    private double Signed()
    {
        if (Accept("-"))
        {
            return -Signed();
        }

        if (Accept("+"))
        {
            return Signed();
        }

        return Power();
    }

    private double Power()
    {
        double value = Postfix();
        return Accept("^") ? Arithmetic.Power(value, Signed()) : value;
    }

    private double Postfix()
    {
        double value = Primary();
        while (Accept("!"))
        {
            value = Arithmetic.Factorial(value);
        }

        return value;
    }

    private double Primary()
    {
        Token token = Current;
        if (token.Kind == TokenKind.Number)
        {
            _next++;
            return token.Value;
        }

        if (token.Kind == TokenKind.Name)
        {
            _next++;
            return Accept("(") ? Functions.Call(token.Text, Arguments()) : Variable(token.Text);
        }

        if (Accept("("))
        {
            double value = Sum();
            Expect(")");
            return value;
        }

        throw new CalculatorException(token.Kind == TokenKind.End
            ? "the expression is not complete"
            : $"unexpected '{token.Text}' at {token.Position}");
    }

    private List<double> Arguments()
    {
        var arguments = new List<double>();
        if (Accept(")"))
        {
            return arguments;
        }

        do
        {
            arguments.Add(Sum());
        }
        while (Accept(","));

        Expect(")");
        return arguments;
    }

    private double Variable(string name) => variables.TryGetValue(name, out double value)
        ? value
        : throw new CalculatorException($"unknown name '{name}'");

    private bool Accept(string symbol)
    {
        if (Current.Kind == TokenKind.Symbol && Current.Text == symbol)
        {
            _next++;
            return true;
        }

        return false;
    }

    private void Expect(string symbol)
    {
        if (!Accept(symbol))
        {
            throw new CalculatorException($"expected '{symbol}' at {Current.Position}");
        }
    }
}
