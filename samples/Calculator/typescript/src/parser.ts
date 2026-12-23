import { divide, factorial, modulo, power } from './arithmetic.js';
import { CalculatorError } from './calculator-error.js';
import { call } from './functions.js';
import type { Token } from './tokenizer.js';

/**
 * Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
 * then ^ (right to left), then !.
 */
export class Parser {
  private next = 0;

  constructor(
    private readonly tokens: readonly Token[],
    private readonly variables: ReadonlyMap<string, number>,
  ) {}

  evaluate(): number {
    const value = this.sum();
    if (this.current.kind !== 'end') {
      throw new CalculatorError(`unexpected '${this.current.text}' at ${this.current.position}`);
    }

    return value;
  }

  private get current(): Token {
    return this.tokens[this.next]!;
  }

  private sum(): number {
    let value = this.product();
    for (;;) {
      if (this.accept('+')) {
        value += this.product();
      } else if (this.accept('-')) {
        value -= this.product();
      } else {
        return value;
      }
    }
  }

  private product(): number {
    let value = this.signed();
    for (;;) {
      if (this.accept('*')) {
        value *= this.signed();
      } else if (this.accept('/')) {
        value = divide(value, this.signed());
      } else if (this.accept('%')) {
        value = modulo(value, this.signed());
      } else {
        return value;
      }
    }
  }

  private signed(): number {
    if (this.accept('-')) {
      return -this.signed();
    }

    if (this.accept('+')) {
      return this.signed();
    }

    return this.power();
  }

  private power(): number {
    const value = this.postfix();
    return this.accept('^') ? power(value, this.signed()) : value;
  }

  private postfix(): number {
    let value = this.primary();
    while (this.accept('!')) {
      value = factorial(value);
    }

    return value;
  }

  private primary(): number {
    const token = this.current;
    if (token.kind === 'number') {
      this.next++;
      return token.value;
    }

    if (token.kind === 'name') {
      this.next++;
      return this.accept('(') ? call(token.text, this.arguments()) : this.variable(token.text);
    }

    if (this.accept('(')) {
      const value = this.sum();
      this.expect(')');
      return value;
    }

    throw new CalculatorError(
      token.kind === 'end' ? 'the expression is not complete' : `unexpected '${token.text}' at ${token.position}`,
    );
  }

  private arguments(): number[] {
    const values: number[] = [];
    if (this.accept(')')) {
      return values;
    }

    do {
      values.push(this.sum());
    } while (this.accept(','));

    this.expect(')');
    return values;
  }

  private variable(name: string): number {
    const value = this.variables.get(name);
    if (value === undefined) {
      throw new CalculatorError(`unknown name '${name}'`);
    }

    return value;
  }

  private accept(symbol: string): boolean {
    if (this.current.kind === 'symbol' && this.current.text === symbol) {
      this.next++;
      return true;
    }

    return false;
  }

  private expect(symbol: string): void {
    if (!this.accept(symbol)) {
      throw new CalculatorError(`expected '${symbol}' at ${this.current.position}`);
    }
  }
}
