use std::time::Duration;

use chrono::{DateTime, Utc};

/// How the in-memory infrastructure behaves.
#[derive(Debug, Clone, Copy, Default)]
pub struct InfrastructureOptions {
    /// A delay on every repository call, standing in for a database round trip.
    pub latency: Duration,
    /// The fixed "now" of the clock; `None` uses the system clock.
    pub fixed_now: Option<DateTime<Utc>>,
}
