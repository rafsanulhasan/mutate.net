import assert from 'node:assert/strict';
import { it } from 'node:test';
import { describe as describeValue, LIMIT } from '../src/calc';

it('describes zero', () => assert.equal(describeValue(0), 'zero'));
it('has a limit of one hundred', () => assert.equal(LIMIT, 100));
