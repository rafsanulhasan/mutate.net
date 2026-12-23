import { PercentPipe } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { amortize, Instalment, Totals, totalsOf } from './amortization';
import { AmortizationTable } from './amortization-table';
import { LoanOffer } from './loan-api';
import { Cents, toCents } from './money';
import { MoneyPipe } from './money-pipe';
import { TermPipe } from './term-pipe';

@Component({
  selector: 'lending-offer-details',
  imports: [AmortizationTable, MoneyPipe, PercentPipe, TermPipe],
  templateUrl: './offer-details.html',
  styleUrl: './offer-details.css',
})
export class OfferDetails {
  readonly offer = input.required<LoanOffer>();

  protected readonly amount = computed<Cents>(() => toCents(this.offer().amount));
  protected readonly payment = computed<Cents>(() => toCents(this.offer().monthlyPayment));
  protected readonly instalments = computed<Instalment[]>(() =>
    amortize({
      amount: this.amount(),
      payment: this.payment(),
      rate: this.offer().rate,
      termMonths: this.offer().termMonths,
    }),
  );
  protected readonly totals = computed<Totals>(() => totalsOf(this.instalments()));
}
