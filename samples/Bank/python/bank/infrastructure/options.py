"""How the in-memory infrastructure behaves."""

from dataclasses import dataclass
from datetime import datetime, timedelta


@dataclass(frozen=True)
class InfrastructureOptions:
    # A delay on every repository call, standing in for a database round trip.
    latency: timedelta = timedelta(0)

    # The fixed "now" of the clock; None uses the system clock.
    fixed_now: datetime | None = None
