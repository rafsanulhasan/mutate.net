import { MoneyPipe } from './money-pipe';
import { TermPipe } from './term-pipe';

describe('pipes', () => {
  it('money shows cents as euros', () => {
    expect(new MoneyPipe().transform(123456)).toBe('€1,234.56');
  });

  it('term shows months in words', () => {
    expect(new TermPipe().transform(18)).toBe('1 year 6 months');
  });
});
