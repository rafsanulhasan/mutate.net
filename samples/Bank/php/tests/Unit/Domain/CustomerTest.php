<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Domain;

use Bank\Domain\BankException;
use Bank\Domain\Customer;
use Bank\Domain\Date;
use Bank\Domain\Iban;
use Bank\Domain\Segment;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class CustomerTest extends TestCase
{
    #[DataProvider('births')]
    public function testAgeCountsFullYears(Date $born, int $age): void
    {
        $today = Date::of(2026, 6, 15);
        $customer = new Customer(Uuid::uuid4()->toString(), 'A', $born, 'NL');
        self::assertSame($age, $customer->ageOn($today));
        self::assertSame($age >= 18, $customer->isAdultOn($today));
    }

    /** @return iterable<array{Date, int}> */
    public static function births(): iterable
    {
        yield [Date::of(2000, 6, 15), 26];
        yield [Date::of(2000, 6, 16), 25];
        yield [Date::of(2008, 6, 15), 18];
        yield [Date::of(2008, 6, 16), 17];
    }

    public function testBusinessCustomersAreLabelled(): void
    {
        $customer = new Customer(Uuid::uuid4()->toString(), 'Acme', Date::of(2000, 1, 1), 'NL', segment: Segment::Business);
        self::assertSame('Acme (business)', $customer->displayName());
    }

    #[TestWith(['NL', 'ABNA', 417164300])]
    #[TestWith(['DE', 'DEUT', 123456789])]
    public function testIbanRoundTrip(string $country, string $bank, int $number): void
    {
        $iban = Iban::create($country, $bank, $number);
        self::assertStringStartsWith($country, $iban);
        self::assertTrue(Iban::isValid($iban));

        $wrong = str_ends_with($iban, '0') ? '1' : '0';
        self::assertFalse(Iban::isValid(substr($iban, 0, -1) . $wrong));
    }

    #[TestWith([''])]
    #[TestWith(['NL12'])]
    #[TestWith(['NL91 ABNA 0417 1643 0!'])]
    public function testInvalidIbans(string $iban): void
    {
        self::assertFalse(Iban::isValid($iban));
    }

    public function testRefusalsCarryErrors(): void
    {
        $refusal = BankException::notFound('thing');
        self::assertTrue($refusal->hasCode('thing.notFound'));
        self::assertFalse($refusal->hasCode('other.notFound'));
        self::assertSame('thing was not found.', $refusal->getMessage());
    }
}
