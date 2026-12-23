namespace Bank.Infrastructure

open System

/// How the in-memory infrastructure behaves.
type InfrastructureOptions =
    {
        /// A delay on every repository call, standing in for a database round trip.
        Latency: TimeSpan
        /// The fixed "now" of the clock; None uses the system clock.
        FixedNow: DateTimeOffset option
    }

    static member Default =
        {
            Latency = TimeSpan.Zero
            FixedNow = None
        }
