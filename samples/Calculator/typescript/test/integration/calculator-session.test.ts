import { beforeEach, describe, expect, it } from 'vitest';
import { CalculatorError } from '../../src/calculator-error.js';
import { CalculatorSession, HISTORY_LIMIT } from '../../src/calculator-session.js';

describe('calculator session', () => {
  let session: CalculatorSession;

  beforeEach(() => {
    session = new CalculatorSession();
  });

  it('keeps the last answer', () => {
    expect(session.answer).toBe(0);
    session.evaluate('6 * 7');
    expect(session.answer).toBe(42);
    expect(session.evaluate('ans + 1')).toBe(43);
  });

  it('keeps variables', () => {
    expect(session.evaluate('x = 2 * 3')).toBe(6);
    expect(session.evaluate('x ^ 2')).toBe(36);
    expect(session.evaluate('x = x + 1')).toBe(7);
    expect(session.evaluate('x')).toBe(7);
  });

  it.each(['pi', 'e', 'ans'])('does not change the constant %s', (name) => {
    expect(() => session.evaluate(`${name} = 1`)).toThrow(new CalculatorError(`'${name}' cannot be changed`));
  });

  it('needs a name and a value to assign', () => {
    expect(() => session.evaluate('1 = 2')).toThrow(CalculatorError);
    expect(() => session.evaluate('x =')).toThrow(CalculatorError);
  });

  it('adds to, subtracts from, recalls and clears the memory', () => {
    session.evaluate('5');
    session.memoryAdd();
    session.memoryAdd();
    session.evaluate('3');
    session.memorySubtract();
    expect(session.memory).toBe(7);
    expect(session.memoryRecall()).toBe(7);
    expect(session.answer).toBe(7);
    session.memoryClear();
    expect(session.memory).toBe(0);
  });

  it('keeps a history', () => {
    session.evaluate(' 1 + 1 ');
    session.evaluate('y = 5');
    expect(session.history).toEqual([{ expression: '1 + 1', result: 2 }, { expression: 'y = 5', result: 5 }]);
    session.clearHistory();
    expect(session.history).toEqual([]);
  });

  it('drops the oldest line of the history', () => {
    for (let i = 1; i <= HISTORY_LIMIT; i++) {
      session.evaluate(`${i}`);
    }

    expect(session.history).toHaveLength(20);
    expect(session.history[0]!.result).toBe(1);
    session.evaluate('21');
    expect(session.history).toHaveLength(20);
    expect(session.history[0]!.result).toBe(2);
    expect(session.history[19]!.result).toBe(21);
  });
});
