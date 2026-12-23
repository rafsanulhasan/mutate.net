import assert from 'node:assert/strict';
import { Then, When } from '@cucumber/cucumber';
import { add, clamp, describe, divide, LIMIT, sum } from '../../src/calc';

interface World {
  result?: number;
  text?: string;
  error?: Error;
}

When('I add {int} and {int}', function (this: World, a: number, b: number) {
  this.result = add(a, b);
});

When('I divide {int} by {int}', function (this: World, a: number, b: number) {
  try {
    this.result = divide(a, b);
  } catch (error) {
    this.error = error as Error;
  }
});

When('I clamp {int} between {int} and {int}', function (this: World, value: number, min: number, max: number) {
  this.result = clamp(value, min, max);
});

When('I describe {int}', function (this: World, value: number) {
  this.text = describe(value);
});

When('I take the limit', function (this: World) {
  this.result = LIMIT;
});

When('I sum {int}, {int} and {int}', function (this: World, a: number, b: number, c: number) {
  this.result = sum([a, b, c]);
});

Then('the result is {int}', function (this: World, expected: number) {
  assert.equal(this.result, expected);
});

Then('the text is {string}', function (this: World, expected: string) {
  assert.equal(this.text, expected);
});

Then('it fails with {string}', function (this: World, message: string) {
  assert.equal(this.error?.message, message);
});
