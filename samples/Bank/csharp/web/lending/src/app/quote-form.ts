import { Component, inject, input, output, signal } from '@angular/core';
import { outputFromObservable, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidatorFn,
} from '@angular/forms';
import { map } from 'rxjs';
import { Customer, QuoteRequest } from './loan-api';
import { amountProblem, LOAN_PRODUCTS, LoanKind, productOf, termProblem } from './loan-products';
import { MoneyPipe } from './money-pipe';

interface QuoteControls {
  readonly customerId: FormControl<string>;
  readonly kind: FormControl<LoanKind>;
  readonly amount: FormControl<number | null>;
  readonly termMonths: FormControl<number | null>;
}

@Component({
  selector: 'lending-quote-form',
  imports: [ReactiveFormsModule, MoneyPipe],
  templateUrl: './quote-form.html',
})
export class QuoteForm {
  private readonly builder = inject(NonNullableFormBuilder);

  readonly customers = input.required<readonly Customer[]>();
  readonly busy = input.required<boolean>();
  readonly quote = output<QuoteRequest>();

  protected readonly products = LOAN_PRODUCTS;
  protected readonly product = signal(productOf('mortgage'));
  protected readonly form: FormGroup<QuoteControls> = this.builder.group({
    customerId: ['', check((id: string) => (id === '' ? 'Pick a customer.' : null))],
    kind: this.builder.control<LoanKind>('mortgage'),
    amount: this.builder.control<number | null>(
      null,
      check((amount: number | null) => amountProblem(amount, this.product())),
    ),
    termMonths: this.builder.control<number | null>(
      null,
      check((months: number | null) => termProblem(months, this.product())),
    ),
  });

  /** The user changed something, so an earlier answer no longer belongs to what the form shows. */
  readonly edited = outputFromObservable(this.form.valueChanges.pipe(map(() => undefined)));

  constructor() {
    const { kind, amount, termMonths } = this.form.controls;
    kind.valueChanges.pipe(takeUntilDestroyed()).subscribe((value) => {
      this.product.set(productOf(value));
      amount.updateValueAndValidity();
      termMonths.updateValueAndValidity();
    });
  }

  protected problemOf(control: AbstractControl): string | null {
    return control.touched ? (control.errors?.['problem'] ?? null) : null;
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    const { amount, termMonths, ...rest } = this.form.getRawValue();
    if (this.form.valid && amount !== null && termMonths !== null) {
      this.quote.emit({ ...rest, amount, termMonths });
    }
  }
}

function check<T>(problemWith: (value: T) => string | null): ValidatorFn {
  return (control) => {
    const problem = problemWith(control.value);
    return problem === null ? null : { problem };
  };
}
