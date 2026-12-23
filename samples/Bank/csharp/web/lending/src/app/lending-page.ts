import { Component, inject, ResourceRef, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { LoanApi, QuoteOutcome, QuoteRequest } from './loan-api';
import { OfferDetails } from './offer-details';
import { QuoteForm } from './quote-form';

@Component({
  selector: 'lending-page',
  imports: [OfferDetails, QuoteForm],
  templateUrl: './lending-page.html',
})
export class LendingPage {
  private readonly api = inject(LoanApi);

  protected readonly customers = rxResource({ stream: () => this.api.customers() });

  /** The application the page has, or awaits, an answer to. Changing it cancels a pending request. */
  protected readonly request = signal<QuoteRequest | undefined>(undefined);
  protected readonly answer: ResourceRef<QuoteOutcome | undefined> = rxResource({
    params: () => this.request(),
    stream: ({ params }) => this.api.quote(params),
  });
}
