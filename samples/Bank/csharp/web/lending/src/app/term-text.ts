/** A number of months in words, such as "2 years 6 months". */
export function termText(months: number): string {
  const years = Math.floor(months / 12);
  const rest = months % 12;
  const parts: string[] = [];
  if (years > 0) {
    parts.push(count(years, 'year'));
  }
  if (rest > 0 || years === 0) {
    parts.push(count(rest, 'month'));
  }
  return parts.join(' ');
}

function count(value: number, unit: string): string {
  return value === 1 ? `1 ${unit}` : `${value} ${unit}s`;
}
