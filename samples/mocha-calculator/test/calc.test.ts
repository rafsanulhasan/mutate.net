import assert from 'node:assert/strict';
import { add, clamp, describe as describeValue, divide, LIMIT, sum } from '../src/calc';

describe('calc', () => {
  it('adds', () => assert.equal(add(2, 3), 5));
  it('divides', () => assert.equal(divide(6, 3), 2));
  it('throws on division by zero', () => assert.throws(() => divide(1, 0), /Division by zero/));
  it('keeps values in range', () => assert.equal(clamp(5, 0, 10), 5));
  it('describes zero', () => assert.equal(describeValue(0), 'zero'));
  it('has a limit of one hundred', () => assert.equal(LIMIT, 100));
  it('sums', () => assert.equal(sum([1, 2, 3]), 6));
});
