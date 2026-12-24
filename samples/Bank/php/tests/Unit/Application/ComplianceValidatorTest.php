<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\ProductRequest;
use Bank\Application\Compliance\ComplianceValidator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class ComplianceValidatorTest extends TestCase
{
    public function testACompleteRequestIsValid(): void
    {
        $request = new ProductRequest(Uuid::uuid4()->toString(), 500_00, 0);
        self::assertTrue((new ComplianceValidator())->isValid($request));
    }

    #[TestWith([0, 0, 'EUR', 'amount.positive'])]
    #[TestWith([10_000_001_00, 0, 'EUR', 'amount.max'])]
    #[TestWith([100_00, 1, 'EUR', 'term.range'])]
    #[TestWith([100_00, 0, 'XYZ', 'currency.unsupported'])]
    public function testABrokenRuleIsReportedByCode(int $amount, int $term, string $currency, string $code): void
    {
        $request = new ProductRequest(Uuid::uuid4()->toString(), $amount, $term, $currency);
        self::assertSame([$code], self::codes($request));
    }

    public function testMissingCustomerAndLongPurposeAreBothReported(): void
    {
        $request = new ProductRequest(amount: 500_00, termMonths: 0, purpose: str_repeat('x', 201));
        self::assertSame(['customer.required', 'purpose.length'], self::codes($request));
    }

    /** @return list<string> */
    private static function codes(ProductRequest $request): array
    {
        return array_column((new ComplianceValidator())->validate($request), 'code');
    }
}
