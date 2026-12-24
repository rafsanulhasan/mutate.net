<?php

declare(strict_types=1);

namespace Calculator\Tests\Integration;

use Calculator\HistoryEntry;
use Calculator\Session;
use Calculator\Tests\ExplainsMistakes;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class SessionTest extends TestCase
{
    use ExplainsMistakes;

    private Session $session;

    protected function setUp(): void
    {
        $this->session = new Session();
    }

    public function testKeepsTheLastAnswer(): void
    {
        self::assertSame(0.0, $this->session->answer());
        $this->session->evaluate('6 * 7');
        self::assertSame(42.0, $this->session->answer());
        self::assertSame(43.0, $this->session->evaluate('ans + 1'));
    }

    public function testKeepsVariables(): void
    {
        self::assertSame(6.0, $this->session->evaluate('x = 2 * 3'));
        self::assertSame(36.0, $this->session->evaluate('x ^ 2'));
        self::assertSame(7.0, $this->session->evaluate('x = x + 1'));
        self::assertSame(7.0, $this->session->evaluate('x'));
    }

    #[TestWith(['pi'])]
    #[TestWith(['e'])]
    #[TestWith(['ans'])]
    public function testConstantsCannotBeChanged(string $name): void
    {
        self::assertMistake(fn () => $this->session->evaluate("{$name} = 1"), "'{$name}' cannot be changed");
    }

    public function testAnAssignmentNeedsANameAndAValue(): void
    {
        self::assertMistake(fn () => $this->session->evaluate('1 = 2'));
        self::assertMistake(fn () => $this->session->evaluate('x ='));
    }

    public function testTheMemoryAddsSubtractsRecallsAndClears(): void
    {
        $this->session->evaluate('5');
        $this->session->memoryAdd();
        $this->session->memoryAdd();
        $this->session->evaluate('3');
        $this->session->memorySubtract();
        self::assertSame(7.0, $this->session->memory());
        self::assertSame(7.0, $this->session->memoryRecall());
        self::assertSame(7.0, $this->session->answer());
        $this->session->memoryClear();
        self::assertSame(0.0, $this->session->memory());
    }

    public function testKeepsAHistory(): void
    {
        $this->session->evaluate(' 1 + 1 ');
        $this->session->evaluate('y = 5');
        self::assertEquals([new HistoryEntry('1 + 1', 2.0), new HistoryEntry('y = 5', 5.0)], $this->session->history());
        $this->session->clearHistory();
        self::assertSame([], $this->session->history());
    }

    public function testTheHistoryDropsItsOldestLine(): void
    {
        foreach (range(1, Session::HISTORY_LIMIT) as $i) {
            $this->session->evaluate((string) $i);
        }

        self::assertCount(20, $this->session->history());
        self::assertSame(1.0, $this->session->history()[0]->result);

        $this->session->evaluate('21');
        $history = $this->session->history();
        self::assertCount(20, $history);
        self::assertSame(2.0, $history[0]->result);
        self::assertSame(21.0, $history[19]->result);
    }
}
