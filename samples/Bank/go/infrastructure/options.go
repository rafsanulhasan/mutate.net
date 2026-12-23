// Package infrastructure keeps the bank's data in memory.
package infrastructure

import "time"

// Options tell how the in-memory infrastructure behaves.
type Options struct {
	// Latency is a delay on every repository call, standing in for a database round trip.
	Latency time.Duration

	// FixedNow is the fixed "now" of the clock; zero uses the system clock.
	FixedNow time.Time
}
