<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\ProductContract;
use Bank\Application\ForeignExchange\ForeignExchangeMapper;
use Bank\Application\ForeignExchange\ForeignExchangeService;
use Bank\Domain\Date;
use Bank\Domain\ProductTier;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class ForeignExchangeMapperTest extends TestCase
{
    private Date $today;

    protected function setUp(): void
    {
        $this->today = Date::of(2026, 6, 15);
    }

    #[TestWith([0, 'open-ended'])]
    #[TestWith([30, '2 years 6 months'])]
    public function testTermIsWrittenOut(int $term, string $expected): void
    {
        self::assertSame($expected, ForeignExchangeMapper::toView(self::contract($term, $this->today), $this->today)->term);
    }

    public function testViewShowsReferenceAmountAndStatus(): void
    {
        $view = ForeignExchangeMapper::toView(self::contract(12, $this->today->addMonths(-13)), $this->today);
        self::assertSame('FOR15-01234567', $view->reference);
        self::assertSame('1,234.50', $view->amount);
        self::assertSame('silver', $view->tier);
        self::assertSame('ended', $view->status);
        self::assertSame('pending', ForeignExchangeMapper::toView(self::contract(12, $this->today->addDays(1)), $this->today)->status);

        $views = ForeignExchangeMapper::toViews([self::contract(0, $this->today), self::contract(0, $this->today, 2_000_00)], $this->today);
        self::assertSame(['2,000.00', '1,234.50'], array_column($views, 'amount'));
    }

    private static function contract(int $term, Date $start, int $amount = 1_234_50): ProductContract
    {
        return new ProductContract(
            id: '01234567-89ab-cdef-0123-456789abcdef',
            customerId: Uuid::uuid4()->toString(),
            accountId: Uuid::uuid4()->toString(),
            product: ForeignExchangeService::PRODUCT_CODE,
            amount: $amount,
            termMonths: $term,
            rate: 42_500,
            tier: ProductTier::Silver,
            startsOn: $start,
        );
    }
}
