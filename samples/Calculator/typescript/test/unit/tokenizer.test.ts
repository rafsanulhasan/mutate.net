import { describe, expect, it } from 'vitest';
import { CalculatorError } from '../../src/calculator-error.js';
import { tokenize } from '../../src/tokenizer.js';

const texts = (text: string) => tokenize(text).map((t) => t.text);

describe('tokenizer', () => {
  it.each([
    ['7', 7],
    ['12.5', 12.5],
    ['.5', 0.5],
    ['2e3', 2000],
    ['25e-1', 2.5],
    ['1e+2', 100],
    ['90', 90],
  ])('reads the number %s', (text, value) => {
    expect(tokenize(text)).toEqual([
      { kind: 'number', text, value, position: 0 },
      { kind: 'end', text: '', value: 0, position: text.length },
    ]);
  });

  it('splits names, numbers and symbols', () => {
    const tokens = tokenize('x_1 +\t2*Zz(a9)');
    expect(tokens.map((t) => t.text)).toEqual(['x_1', '+', '2', '*', 'Zz', '(', 'a9', ')', '']);
    expect(tokens.map((t) => t.position)).toEqual([0, 4, 6, 7, 8, 10, 11, 13, 14]);
    expect(tokens[0]!.kind).toBe('name');
    expect(tokens[1]!.kind).toBe('symbol');
  });

  it('reads an e without digits as a name', () => {
    expect(texts('2e')).toEqual(['2', 'e', '']);
    expect(texts('2e+')).toEqual(['2', 'e', '+', '']);
  });

  it.each([
    ['1.2.3', "'1.2.3' is not a number"],
    ['.', "'.' is not a number"],
    ['1 # 2', "unexpected '#' at 2"],
  ])('rejects %s', (text, message) => {
    expect(() => tokenize(text)).toThrow(new CalculatorError(message));
  });
});
