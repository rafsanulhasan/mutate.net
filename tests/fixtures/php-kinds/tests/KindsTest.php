<?php

declare(strict_types=1);

namespace Kinds\Tests;

use InvalidArgumentException;
use Kinds\Kinds;
use Kinds\Settings;
use Kinds\Square;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use RuntimeException;

final class KindsTest extends TestCase
{
    public function testLogic(): void
    {
        self::assertSame('1,0,1,1', (new Kinds())->logic(true, false, 11));
        self::assertSame('1,1,0,1', (new Kinds())->logic(true, true, 5));
        self::assertSame('1,0,0,0', (new Kinds())->logic(false, true, 11));
    }

    public function testCompares(): void
    {
        self::assertTrue((new Kinds())->loose('1'));
        self::assertFalse((new Kinds())->loose(2));
        self::assertTrue((new Kinds())->isShape(new Square()));
    }

    public function testJoins(): void
    {
        self::assertSame('a-noneempty', (new Kinds())->join('a'));
        self::assertSame('a-bb', (new Kinds())->join('a', 'b'));
        self::assertSame(['all' => [0, 1, 2, 9], 'copy' => [1, 2], 'sum' => 3.0], (new Kinds())->lists([1, 2]));
    }

    public static function sizes(): iterable
    {
        yield [-1, 'odd'];
        yield [1000, 'odd'];
        yield [500, 'large'];
        yield [50, 'middle'];
        yield [5, 'small'];
    }

    #[DataProvider('sizes')]
    public function testSizes(int $value, string $expected): void
    {
        self::assertSame($expected, (new Kinds())->size($value));
    }

    public function testDays(): void
    {
        self::assertSame(['weekend', 'weekend', 'work'], array_map((new Kinds())->day(...), ['sat', 'sun', 'mon']));
    }

    public function testCatches(): void
    {
        $kinds = new Kinds();
        self::assertSame('wrong: argument', $kinds->guarded('argument'));
        self::assertSame('wrong: logic', $kinds->guarded('logic'));
        self::assertSame('broken', $kinds->guarded('runtime'));
        self::assertSame('fine', $kinds->guarded('nothing'));
        self::assertSame(['argument', 'logic', 'runtime', 'nothing'], $kinds->log);
    }

    public function testAlwaysRunsTheEnd(): void
    {
        $kinds = new Kinds();
        try {
            $kinds->always('runtime');
            self::fail();
        } catch (RuntimeException) {
            self::assertSame(['after runtime'], $kinds->log);
        }
    }

    public function testNeedsAValue(): void
    {
        self::assertSame('x', (new Kinds())->needed('x'));
        $this->expectException(InvalidArgumentException::class);
        (new Kinds())->needed(null);
    }

    public function testShapes(): void
    {
        $square = new Square('inner');
        self::assertSame('[INNER]', (new Kinds())->innerName(new Square('outer', $square)));
        self::assertNull((new Kinds())->innerName(null));
        self::assertSame('a a [SHAPE]', (new Square())->describe());
        self::assertSame('alonehidden', $square->both());
        self::assertSame(['x!', 'y!'], $square->handed());
        self::assertCount(4, $square);
        self::assertGreaterThan(1, Square::made());
    }

    public function testCopies(): void
    {
        $settings = new Settings();
        self::assertSame('copy', (new Kinds())->renamed($settings)->name);
        self::assertSame('first', $settings->name);
        self::assertSame('name: xxxfirstplainfirst', (new Kinds())->text($settings));
    }

    public function testWalks(): void
    {
        self::assertSame(['k0' => 0, 'k1' => 1, 'k3' => 3], iterator_to_array((new Kinds())->pairs(4)));
        self::assertSame([11, 21, 22, 23], (new Kinds())->grid());
    }

    public function testMatchesText(): void
    {
        self::assertSame('Abc', (new Kinds())->code('Abc'));
        self::assertNull((new Kinds())->code('Abc1'));
        self::assertTrue((new Kinds())->has('a.b', 'xa.bx'));
        self::assertSame(1.3, (new Kinds())->rounded(1.26));
        self::assertSame([3, 1], (new Kinds())->tidy([3, 0, 1, 3]));
    }
}
