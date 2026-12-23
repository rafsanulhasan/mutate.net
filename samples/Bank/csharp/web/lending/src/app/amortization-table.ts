import { Component, computed, input, signal } from '@angular/core';
import { byYear, Instalment, LoanYear, Totals } from './amortization';
import { MoneyPipe } from './money-pipe';

/** The schedule per year, with the months of every year on request. */
@Component({
  selector: 'lending-amortization-table',
  imports: [MoneyPipe],
  templateUrl: './amortization-table.html',
  styleUrl: './amortization-table.css',
})
export class AmortizationTable {
  readonly instalments = input.required<readonly Instalment[]>();
  readonly totals = input.required<Totals>();

  protected readonly years = computed<LoanYear[]>(() => byYear(this.instalments()));
  protected readonly showMonths = signal(false);

  protected toggleMonths(): void {
    this.showMonths.update((shown) => !shown);
  }
}
