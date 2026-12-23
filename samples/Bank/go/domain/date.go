package domain

import "time"

const secondsPerDay = 24 * 60 * 60

// Date is a day without a time, counted from 1 January 1970, so days compare and subtract as numbers.
type Date int

// MaxDate is the last day of year 9999.
const MaxDate Date = 2_932_896

// NewDate makes a date from its parts.
func NewDate(year int, month time.Month, day int) Date {
	return DateOf(time.Date(year, month, day, 0, 0, 0, 0, time.UTC))
}

// DateOf is the day of a moment, in UTC.
func DateOf(moment time.Time) Date {
	midnight := moment.UTC().Truncate(24 * time.Hour)
	return Date(midnight.Unix() / secondsPerDay)
}

// Time is the start of the day, in UTC.
func (d Date) Time() time.Time {
	return time.Unix(int64(d)*secondsPerDay, 0).UTC()
}

// Year is the year of the date.
func (d Date) Year() int { return d.Time().Year() }

// Month is the month of the date.
func (d Date) Month() time.Month { return d.Time().Month() }

// Day is the day of the month.
func (d Date) Day() int { return d.Time().Day() }

// AddMonths moves by months; a day the month does not have becomes its last day.
func (d Date) AddMonths(months int) Date {
	year, month, day := d.Time().Date()
	first := time.Date(year, month+time.Month(months), 1, 0, 0, 0, 0, time.UTC)
	last := first.AddDate(0, 1, -1)
	return NewDate(first.Year(), first.Month(), min(day, last.Day()))
}

// AddYears moves by years; 29 February becomes the 28th in a year without it.
func (d Date) AddYears(years int) Date {
	return d.AddMonths(12 * years)
}

// String writes 2026-06-15.
func (d Date) String() string {
	return d.Time().Format(time.DateOnly)
}
