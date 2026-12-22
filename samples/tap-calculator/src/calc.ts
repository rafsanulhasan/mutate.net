export function add(a: number, b: number): number {
  return a + b;
}

export function divide(a: number, b: number): number {
  if (b === 0) {
    throw new Error('Division by zero');
  }

  return a / b;
}

export const isEven = (value: number): boolean => value % 2 === 0;

export function clamp(value: number, min: number, max: number): number {
  if (value < min) {
    return min;
  }

  return value > max ? max : value;
}

export function describe(value: number): string {
  if (value < 0) return 'negative';
  if (value === 0) return 'zero';
  return `positive ${value}`;
}

export const largest = (values: number[]): number => Math.max(...values);

// Runs once, when the module is first imported.
export const LIMIT = 2 * 50;

export function sum(values: number[]): number {
  let total = 0;
  for (let i = 0; i < values.length; i++) {
    total += values[i];
  }

  return total;
}
