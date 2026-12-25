import { describe, expect, it } from 'vitest';
import { calculatorReducer, evaluate, HISTORY_LIMIT, historyCleared, memoryAdded, memoryCleared, memoryRecalled, answerEntered } from '../src/calculator';
import type { CalculatorState } from '../src/calculator';
import { displayReducer, initialDisplay } from '../src/display';

const state: CalculatorState = { answer: 4, memory: 10, history: [{ expression: '2 + 2', result: 4 }], error: 'earlier', isBusy: true };

describe('the calculator reducer', () => {
  it('starts empty', () => {
    expect(calculatorReducer(undefined, { type: 'none' })).toEqual({ answer: 0, memory: 0, history: [], error: null, isBusy: false });
  });

  it('is busy after a question, without the old error', () => {
    expect(calculatorReducer({ ...state, isBusy: false }, evaluate.pending('1', '1'))).toEqual({ ...state, error: null });
  });

  it('shows and remembers an answer', () => {
    const answer = { expression: '3 * 3', result: 9 };
    expect(calculatorReducer(state, evaluate.fulfilled(answer, '1', '3 * 3'))).toEqual({
      ...state, answer: 9, isBusy: false, history: [...state.history, answer],
    });
  });

  it('drops the oldest line of a full history', () => {
    const history = Array.from({ length: HISTORY_LIMIT }, (_, i) => ({ expression: `${i}`, result: i }));
    const answer = { expression: '20', result: 20 };
    expect(calculatorReducer({ ...state, history }, evaluate.fulfilled(answer, '1', '20')).history).toEqual([...history.slice(1), answer]);
  });

  it('shows a failure', () => {
    expect(calculatorReducer(state, evaluate.rejected(null, '1', '1', 'no'))).toEqual({ ...state, error: 'no', isBusy: false });
    expect(calculatorReducer(state, evaluate.rejected(new Error('x'), '1', '1')).error).toBe('something went wrong');
  });

  it('adds to, clears and recalls the memory', () => {
    expect(calculatorReducer(state, memoryAdded())).toEqual({ ...state, memory: 14 });
    expect(calculatorReducer(state, memoryCleared())).toEqual({ ...state, memory: 0 });
    expect(calculatorReducer(state, memoryRecalled())).toEqual({ ...state, answer: 10 });
  });

  it('clears the history', () => {
    expect(calculatorReducer(state, historyCleared())).toEqual({ ...state, history: [] });
  });

  it('takes an answer from outside', () => {
    expect(calculatorReducer(state, answerEntered(7))).toEqual({ ...state, answer: 7 });
  });
});

describe('the display reducer', () => {
  it('changes one setting and leaves the old state alone', () => {
    const before = Object.freeze({ digits: 3, grouped: false });
    expect(displayReducer(before, { type: 'display/digits', digits: 5 })).toEqual({ digits: 5, grouped: false });
    expect(displayReducer(before, { type: 'display/grouping' })).toEqual({ digits: 3, grouped: true });
    expect(displayReducer(before, { type: 'unknown' })).toBe(before);
    expect(displayReducer(undefined, { type: 'unknown' })).toEqual({ digits: 10, grouped: false });
    expect(initialDisplay.digits).toBe(10);
  });
});
