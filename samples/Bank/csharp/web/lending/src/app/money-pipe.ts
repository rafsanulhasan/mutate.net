import { Pipe, PipeTransform } from '@angular/core';
import { Cents, formatCents } from './money';

/** Shows an amount in cents as euros: 123456 becomes €1,234.56. */
@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(cents: Cents): string {
    return formatCents(cents);
  }
}
