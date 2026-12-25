import { expect, it } from 'vitest';
import { evaluate, selectHistory } from '../src/calculator';
import { ask, createStore } from '../src/store';

it('answers questions', async () => {
  const store = createStore();
  expect(await ask(store, ' 2 * pi ')).toBeCloseTo(2 * Math.PI, 12);
  expect(await ask(store, 'ans / 2 + e')).toBeCloseTo(Math.PI + Math.E, 12);
  expect(store.getState().calculator.history.map((h) => h.expression)).toEqual(['2 * pi', 'ans / 2 + e']);
  expect(store.getState().display.digits).toBe(10);
});

it('reports a mistake and keeps the answer', async () => {
  const store = createStore();
  await ask(store, '3');
  await expect(ask(store, '1 / 0')).rejects.toMatch(/./);
  expect(store.getState().calculator).toMatchObject({ answer: 3, isBusy: false });
  expect(store.getState().calculator.error).toBeTruthy();
});

it('takes one question at a time', () => {
  const store = createStore();
  store.dispatch(evaluate.pending('1', '1'));
  expect(store.dispatch(evaluate.pending('2', '2'))).toBeUndefined();
  expect(store.dispatch({ type: 'other' })).toEqual({ type: 'other' });
});

it('lists the history, newest first, and makes the list once', async () => {
  const store = createStore();
  await ask(store, '1 + 1');
  await ask(store, '2 + 2');
  const list = selectHistory(store.getState());
  expect(list).toEqual(['2 + 2 = 4', '1 + 1 = 2']);
  expect(selectHistory({ ...store.getState() })).toBe(list);
});
