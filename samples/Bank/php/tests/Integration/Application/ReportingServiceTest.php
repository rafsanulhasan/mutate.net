<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Domain\RiskRating;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\TestCase;

final class ReportingServiceTest extends TestCase
{
    public function testReportingShowsExposurePerProductAndRisk(): void
    {
        $fixture = BankFixture::endToEnd();
        $customer = $fixture->customerWithEveryProduct();
        $reporting = $fixture->bank->reporting;

        $exposure = $reporting->exposure();
        self::assertCount(12, $exposure);
        foreach ($exposure as $line) {
            self::assertGreaterThan(0, $line->amount);
            self::assertGreaterThan(0, $line->contracts);
        }

        self::assertGreaterThan(0, $reporting->exposureByRisk()[RiskRating::Low->name]);

        $top = $reporting->topCustomers(3);
        self::assertCount(3, $top);
        self::assertGreaterThanOrEqual($top[1]->amount, $top[0]->amount);
        self::assertContains($customer->id, array_column($reporting->topCustomers(1000), 'customerId'));
    }
}
