import { termText } from './term-text';

describe('termText', () => {
  for (const [months, text] of [
    [0, '0 months'],
    [1, '1 month'],
    [11, '11 months'],
    [12, '1 year'],
    [13, '1 year 1 month'],
    [30, '2 years 6 months'],
    [360, '30 years'],
  ] as const) {
    it(`says ${text} for ${months}`, () => {
      expect(termText(months)).toBe(text);
    });
  }
});
