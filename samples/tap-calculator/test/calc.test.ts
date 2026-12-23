import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { add, clamp, divide, sum } from '../src/calc';

describe('calc', () => {
  it('adds', () => assert.equal(add(2, 3), 5));
  it('divides', () => assert.equal(divide(6, 3), 2));
  it('throws on division by zero', () => assert.throws(() => divide(1, 0), /Division by zero/));
  it('keeps values in range', () => assert.equal(clamp(5, 0, 10), 5));
  it('sums', () => assert.equal(sum([1, 2, 3]), 6));
});
