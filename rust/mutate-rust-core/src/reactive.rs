//! Mutators for streams: rxrust, and the `StreamExt` of futures and tokio-stream. Every operator there has a type of
//! its own, so `if ... { a.take(2) } else { a.skip(2) }` does not compile. These mutants change what an operator is
//! given instead, so that it lets everything through. The ids are those of the other languages' reactive libraries.

/// What an operator is given instead.
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Change {
    /// The body of its closure becomes this code.
    Body(&'static str),
    /// Its first argument becomes this code.
    Argument(&'static str),
    /// Its first argument becomes this code when it is a `vec![...]` or a number.
    Literal(&'static str),
}

/// Methods, their mutators and what these change.
const OPERATORS: &[(&str, &str, Change)] = &[
    ("filter", "rx.remove-filter", Change::Body("true")),
    ("take", "rx.remove-take", Change::Argument("usize::MAX")),
    ("skip", "rx.remove-skip", Change::Argument("0")),
    (
        "delay",
        "rx.remove-delay",
        Change::Argument("Default::default()"),
    ),
    (
        "delay_subscription",
        "rx.remove-delay",
        Change::Argument("Default::default()"),
    ),
    (
        "debounce",
        "rx.remove-debounce",
        Change::Argument("Default::default()"),
    ),
    (
        "throttle_time",
        "rx.remove-throttle",
        Change::Argument("Default::default()"),
    ),
    (
        "start_with",
        "rx.remove-start-with",
        Change::Literal("Vec::new()"),
    ),
    ("retry", "rx.remove-retry", Change::Literal("0")),
    ("tap", "rx.remove-tap", Change::Body("()")),
    ("inspect", "rx.remove-tap", Change::Body("()")),
    ("finalize", "rx.remove-finally", Change::Body("()")),
    ("on_error", "rx.drop-error-handler", Change::Body("()")),
    (
        "on_complete",
        "rx.drop-completed-handler",
        Change::Body("()"),
    ),
];

pub const ERROR_TO_COMPLETED: &str = "rx.error-to-completed";

pub const CATALOG: &[(&str, &str)] = &[
    ("rx.remove-filter", "filter(p) lets every value through"),
    ("rx.remove-take", "take(n) to take(usize::MAX)"),
    ("rx.remove-skip", "skip(n) to skip(0)"),
    ("rx.remove-delay", "delay(t) to a delay of zero (rxrust)"),
    (
        "rx.remove-debounce",
        "debounce(t) to a pause of zero (rxrust)",
    ),
    (
        "rx.remove-throttle",
        "throttle_time(t) to a time of zero (rxrust)",
    ),
    (
        "rx.remove-start-with",
        "start_with(vec![x]) to start_with(Vec::new()) (rxrust)",
    ),
    ("rx.remove-retry", "retry(n) to retry(0) (rxrust)"),
    ("rx.remove-tap", "tap(f) and inspect(f) do nothing"),
    ("rx.remove-finally", "finalize(f) does nothing (rxrust)"),
    ("rx.drop-error-handler", "on_error(f) does nothing (rxrust)"),
    (
        "rx.drop-completed-handler",
        "on_complete(f) does nothing (rxrust)",
    ),
    (
        ERROR_TO_COMPLETED,
        "observer.error(e) to observer.complete() (rxrust)",
    ),
];

/// True when a file uses one of the libraries. Without types, that is all that tells a stream from an iterator.
pub fn used(source: &str) -> bool {
    source.contains("rxrust::")
        || (source.contains("StreamExt")
            && ["futures", "tokio_stream"]
                .iter()
                .any(|name| source.contains(name)))
}

pub fn operator(method: &str) -> Option<(&'static str, Change)> {
    OPERATORS
        .iter()
        .find(|(name, _, _)| *name == method)
        .map(|(_, id, change)| (*id, *change))
}
