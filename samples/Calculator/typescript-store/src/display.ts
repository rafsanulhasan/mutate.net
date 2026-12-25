/** How numbers are shown, in a plain reducer without a library. */
export interface DisplayState {
  digits: number;
  grouped: boolean;
}

export type DisplayAction = { type: 'display/digits'; digits: number } | { type: 'display/grouping' };

export const initialDisplay: DisplayState = { digits: 10, grouped: false };

export function displayReducer(state: DisplayState = initialDisplay, action: DisplayAction | { type: 'unknown' }): DisplayState {
  switch (action.type) {
    case 'display/digits':
      return { ...state, digits: action.digits };
    case 'display/grouping':
      return { ...state, grouped: !state.grouped };
    default:
      return state;
  }
}
