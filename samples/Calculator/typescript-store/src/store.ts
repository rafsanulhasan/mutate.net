import { configureStore } from '@reduxjs/toolkit';
import type { Middleware, Reducer } from '@reduxjs/toolkit';
import { calculatorReducer, evaluate } from './calculator';
import type { CalculatorState } from './calculator';
import { displayReducer } from './display';
import type { DisplayState } from './display';

/** Drops a question that is asked while the one before it has no answer. */
export const oneQuestionAtATime: Middleware<object, { calculator: CalculatorState }> = (store) => (next) => (action) => {
  if (evaluate.pending.match(action) && store.getState().calculator.isBusy) {
    return undefined;
  }

  return next(action);
};

export function createStore() {
  return configureStore({
    reducer: {
      calculator: calculatorReducer,
      display: displayReducer as Reducer<DisplayState>,
    },
    middleware: (defaults) => defaults().concat(oneQuestionAtATime),
  });
}

/** Asks and gives the answer, or throws what went wrong. */
export async function ask(store: ReturnType<typeof createStore>, expression: string): Promise<number> {
  const { result } = await store.dispatch(evaluate(expression)).unwrap();
  return result;
}
