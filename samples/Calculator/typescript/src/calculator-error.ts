/** An expression or operation the calculator cannot work out; the message is meant for its user. */
export class CalculatorError extends Error {
  override name = 'CalculatorError';
}
