<?php

declare(strict_types=1);

namespace Calculator;

/** A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history. */
final class Session
{
    /** The number of lines a session remembers. */
    public const HISTORY_LIMIT = 20;

    /** @var array<string, float> */
    private array $variables = ['pi' => M_PI, 'e' => M_E, 'ans' => 0.0];

    /** @var list<HistoryEntry> */
    private array $history = [];

    private float $memory = 0.0;

    /** The value under the memory key. */
    public function memory(): float
    {
        return $this->memory;
    }

    /** The last answer. */
    public function answer(): float
    {
        return $this->variables['ans'];
    }

    /**
     * The lines worked out so far, the oldest first.
     *
     * @return list<HistoryEntry>
     */
    public function history(): array
    {
        return $this->history;
    }

    /** Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x. */
    public function evaluate(string $expression): float
    {
        $tokens = Tokenizer::tokenize($expression);
        $name = $tokens[0]->text;
        $assigns = count($tokens) > 2 && $tokens[0]->kind === TokenKind::Name && $tokens[1]->text === '=';
        if ($assigns) {
            if (self::isReserved($name)) {
                throw new CalculatorException("'{$name}' cannot be changed");
            }

            $tokens = array_slice($tokens, 2);
        }

        $result = (new Parser($tokens, $this->variables))->evaluate();
        if ($assigns) {
            $this->variables[$name] = $result;
        }

        $this->variables['ans'] = $result;
        $this->remember(new HistoryEntry(trim($expression), $result));

        return $result;
    }

    /** Adds the last answer to the memory. */
    public function memoryAdd(): void
    {
        $this->memory += $this->answer();
    }

    /** Takes the last answer off the memory. */
    public function memorySubtract(): void
    {
        $this->memory -= $this->answer();
    }

    public function memoryClear(): void
    {
        $this->memory = 0.0;
    }

    /** Makes the memory the last answer. */
    public function memoryRecall(): float
    {
        return $this->variables['ans'] = $this->memory;
    }

    public function clearHistory(): void
    {
        $this->history = [];
    }

    private static function isReserved(string $name): bool
    {
        return $name === 'pi' || $name === 'e' || $name === 'ans';
    }

    private function remember(HistoryEntry $entry): void
    {
        $this->history[] = $entry;
        if (count($this->history) > self::HISTORY_LIMIT) {
            array_shift($this->history);
        }
    }
}
