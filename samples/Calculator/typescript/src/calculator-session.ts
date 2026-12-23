import { CalculatorError } from './calculator-error.js';
import { Parser } from './parser.js';
import { tokenize } from './tokenizer.js';

/** One line of the history. */
export interface HistoryEntry {
  readonly expression: string;
  readonly result: number;
}

export const HISTORY_LIMIT = 20;

/** A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history. */
export class CalculatorSession {
  private readonly variables = new Map([['pi', Math.PI], ['e', Math.E], ['ans', 0]]);
  private readonly entries: HistoryEntry[] = [];
  private stored = 0;

  get memory(): number {
    return this.stored;
  }

  get answer(): number {
    return this.variables.get('ans')!;
  }

  get history(): readonly HistoryEntry[] {
    return this.entries;
  }

  /** Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x. */
  evaluate(expression: string): number {
    const tokens = tokenize(expression);
    const name = tokens[0]!;
    const assigns = tokens.length > 2 && name.kind === 'name' && tokens[1]!.text === '=';
    if (assigns && isReserved(name.text)) {
      throw new CalculatorError(`'${name.text}' cannot be changed`);
    }

    const result = new Parser(assigns ? tokens.slice(2) : tokens, this.variables).evaluate();
    if (assigns) {
      this.variables.set(name.text, result);
    }

    this.variables.set('ans', result);
    this.remember({ expression: expression.trim(), result });
    return result;
  }

  memoryAdd(): void {
    this.stored += this.answer;
  }

  memorySubtract(): void {
    this.stored -= this.answer;
  }

  memoryClear(): void {
    this.stored = 0;
  }

  /** Makes the memory the last answer. */
  memoryRecall(): number {
    this.variables.set('ans', this.stored);
    return this.stored;
  }

  clearHistory(): void {
    this.entries.length = 0;
  }

  private remember(entry: HistoryEntry): void {
    this.entries.push(entry);
    if (this.entries.length > HISTORY_LIMIT) {
      this.entries.shift();
    }
  }
}

function isReserved(name: string): boolean {
  return name === 'pi' || name === 'e' || name === 'ans';
}
