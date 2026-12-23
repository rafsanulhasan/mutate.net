import { Pipe, PipeTransform } from '@angular/core';
import { termText } from './term-text';

/** Shows a number of months in years and months. */
@Pipe({ name: 'term' })
export class TermPipe implements PipeTransform {
  transform(months: number): string {
    return termText(months);
  }
}
