<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\ProductRequest;
use Bank\Application\PersonalLoan\PersonalLoanValidator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class PersonalLoanValidatorTest extends TestCase
{
    public function testACompleteRequestIsValid(): void
    {
        $request = new ProductRequest(Uuid::uuid4()->toString(), 2_000_00, 36);
        self::assertTrue((new PersonalLoanValidator())->isValid($request));
    }

    #[TestWith([0, 36, 'EUR', 'amount.positive'])]
    #[TestWith([75_001_00, 36, 'EUR', 'amount.max'])]
    #[TestWith([100_00, 97, 'EUR', 'term.range'])]
    #[TestWith([100_00, 36, 'XYZ', 'currency.unsupported'])]
    public function testABrokenRuleIsReportedByCode(int $amount, int $term, string $currency, string $code): void
    {
        $request = new ProductRequest(Uuid::uuid4()->toString(), $amount, $term, $currency);
        self::assertSame([$code], self::codes($request));
    }

    public function testMissingCustomerAndLongPurposeAreBothReported(): void
    {
        $request = new ProductRequest(amount: 2_000_00, termMonths: 36, purpose: str_repeat('x', 201));
        self::assertSame(['customer.required', 'purpose.length'], self::codes($request));
    }

    /** @return list<string> */
    private static function codes(ProductRequest $request): array
    {
        return array_column((new PersonalLoanValidator())->validate($request), 'code');
    }
}
