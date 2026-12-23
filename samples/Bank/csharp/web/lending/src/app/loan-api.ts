import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, map, Observable, of } from 'rxjs';
import { LoanKind } from './loan-products';

export interface Customer {
  readonly id: string;
  readonly name: string;
  readonly country: string;
  readonly risk: string;
  readonly segment: string;
  readonly monthlyIncome: number;
}

export interface QuoteRequest {
  readonly kind: LoanKind;
  readonly customerId: string;
  readonly amount: number;
  readonly termMonths: number;
}

export interface LoanOffer {
  readonly amount: number;
  readonly termMonths: number;
  readonly rate: number;
  readonly monthlyPayment: number;
  readonly tier: string;
  readonly manualReview: boolean;
}

export interface Problem {
  readonly code: string;
  readonly message: string;
}

export type QuoteOutcome =
  | { readonly status: 'offered'; readonly offer: LoanOffer }
  | { readonly status: 'refused'; readonly problems: readonly Problem[] };

@Injectable({ providedIn: 'root' })
export class LoanApi {
  private readonly http = inject(HttpClient);

  customers(): Observable<Customer[]> {
    return this.http.get<Customer[]>('/api/customers');
  }

  /** Asks for an offer. A failed request is an outcome too, so the observable never fails. */
  quote({ kind, ...application }: QuoteRequest): Observable<QuoteOutcome> {
    return this.http
      .post<LoanOffer>(`/api/loans/${kind}/quote`, { ...application, currency: 'EUR' })
      .pipe(
        map((offer): QuoteOutcome => ({ status: 'offered', offer })),
        catchError((error: HttpErrorResponse) =>
          of<QuoteOutcome>({ status: 'refused', problems: problemsOf(error) }),
        ),
      );
  }
}

/** The API answers 404 and 422 with a list of problems; anything else gets a message of our own. */
function problemsOf(response: HttpErrorResponse): readonly Problem[] {
  if ((response.status === 404 || response.status === 422) && Array.isArray(response.error)) {
    return response.error as Problem[];
  }
  return response.status === 0
    ? [{ code: 'api.unreachable', message: 'The bank cannot be reached. Try again later.' }]
    : [
        {
          code: 'api.failed',
          message: `The bank could not make an offer (status ${response.status}).`,
        },
      ];
}
