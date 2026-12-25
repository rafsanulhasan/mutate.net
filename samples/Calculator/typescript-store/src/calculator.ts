import { createAsyncThunk, createSelector, createSlice } from '@reduxjs/toolkit';
import type { PayloadAction } from '@reduxjs/toolkit';
import { CalculatorError } from '../../typescript/src/calculator-error';
import { Parser } from '../../typescript/src/parser';
import { tokenize } from '../../typescript/src/tokenizer';

export const HISTORY_LIMIT = 20;

/** One line of the history. */
export interface HistoryEntry {
  expression: string;
  result: number;
}

/** What a calculator shows: the last answer, the memory key, the history and the last error. */
export interface CalculatorState {
  answer: number;
  memory: number;
  history: HistoryEntry[];
  error: string | null;
  /** True from the question to its answer. */
  isBusy: boolean;
}

export const initialState: CalculatorState = { answer: 0, memory: 0, history: [], error: null, isBusy: false };

/** Works an expression out. */
export const evaluate = createAsyncThunk<HistoryEntry, string, { state: { calculator: CalculatorState }; rejectValue: string }>(
  'calculator/evaluate',
  async (expression, { getState, rejectWithValue }) => {
    const variables = new Map([['pi', Math.PI], ['e', Math.E], ['ans', getState().calculator.answer]]);
    try {
      return { expression: expression.trim(), result: new Parser(tokenize(expression), variables).evaluate() };
    } catch (e) {
      if (e instanceof CalculatorError) {
        return rejectWithValue(e.message);
      }

      throw e;
    }
  },
);

const slice = createSlice({
  name: 'calculator',
  initialState,
  reducers: {
    memoryAdded(state) {
      state.memory += state.answer;
    },
    memoryCleared: (state) => ({ ...state, memory: 0 }),
    memoryRecalled(state) {
      state.answer = state.memory;
    },
    historyCleared: (state) => ({ ...state, history: [] }),
    answerEntered(state, action: PayloadAction<number>) {
      state.answer = action.payload;
    },
  },
  extraReducers: (builder) =>
    builder
      .addCase(evaluate.pending, (state) => ({ ...state, error: null, isBusy: true }))
      .addCase(evaluate.fulfilled, (state, { payload }) => {
        state.isBusy = false;
        state.answer = payload.result;
        state.history.push(payload);
        if (state.history.length > HISTORY_LIMIT) {
          state.history.shift();
        }
      })
      .addCase(evaluate.rejected, (state, { payload }) => ({ ...state, error: payload ?? 'something went wrong', isBusy: false })),
});

export const { memoryAdded, memoryCleared, memoryRecalled, historyCleared, answerEntered } = slice.actions;
export const calculatorReducer = slice.reducer;

/** The history as text, the newest line first. */
export const selectHistory = createSelector([(state: { calculator: CalculatorState }) => state.calculator.history], (history) =>
  history.map((h) => `${h.expression} = ${h.result}`).reverse(),
);
