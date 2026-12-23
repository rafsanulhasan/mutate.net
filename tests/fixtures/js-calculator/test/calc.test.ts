import { describe as group, expect, it } from 'vitest';
import { add, clamp, describe, divide, LIMIT, sum } from '../src/calc';

group('calc', () => {
  it('adds', () => expect(add(2, 3)).toBe(5));
  it('divides', () => expect(divide(6, 3)).toBe(2));
  it('throws on division by zero', () => expect(() => divide(1, 0)).toThrow('Division by zero'));
  it('keeps values in range', () => expect(clamp(5, 0, 10)).toBe(5));
  it('describes zero', () => expect(describe(0)).toBe('zero'));
  it('has a limit of one hundred', () => expect(LIMIT).toBe(100));
  it('sums', () => expect(sum([1, 2, 3])).toBe(6));
});
