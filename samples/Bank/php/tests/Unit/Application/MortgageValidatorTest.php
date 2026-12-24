<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\ProductRequest;
use Bank\Application\Mortgage\MortgageValidator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class MortgageValidatorTest extends TestCase
{
    public function testACompleteRequestIsValid(): void
    {
        $request = new ProductRequest(Uuid::uuid4()->toString(), 2_000_00, 60);
        self::assertTrue((new MortgageValidator())->isValid($request));
    }

    #[TestWith([0, 60, 'EUR', 'amount.positive'])]
    #[TestWith([1_500_001_00, 60, 'EUR', 'amount.max'])]
    #[TestWith([100_00, 361, 'EUR', 'term.range'])]
    #[TestWith([100_00, 60, 'XYZ', 'currency.unsupported'])]
    public function testABrokenRuleIsReportedByCode(int $amount, int $term, string $currency, string $code): void
    {
        $request = new ProductRequest(Uuid::uuid4()->toString(), $amount, $term, $currency);
        self::assertSame([$code], self::codes($request));
    }

    public function testMissingCustomerAndLongPurposeAreBothReported(): void
    {
        $request = new ProductRequest(amount: 2_000_00, termMonths: 60, purpose: str_repeat('x', 201));
        self::assertSame(['customer.required', 'purpose.length'], self::codes($request));
    }

    /** @return list<string> */
    private static function codes(ProductRequest $request): array
    {
        return array_column((new MortgageValidator())->validate($request), 'code');
    }
}
