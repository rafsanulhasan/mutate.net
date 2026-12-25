//! Mutators for reactive streams: RxJava and Reactor in Java, RxPHP in PHP. They combine, select or time values
//! differently, or leave an operator out. The ids name what an operator does, so they are the same for the reactive
//! libraries of the other languages.

use crate::language::Language;

/// Operators and what takes their place: id, description in Java and in PHP (empty: not there), (from, to).
#[allow(clippy::type_complexity)]
const SWAPS: &[(&str, &str, &str, &[(&str, &str)])] = &[
    (
        "rx.combine-latest-to-zip",
        "combineLatest(a, b, f) to zip(a, b, f)",
        "combineLatest([$b], f) to zip([$b], f)",
        &[("combineLatest", "zip")],
    ),
    (
        "rx.zip-to-combine-latest",
        "zip(a, b, f) to combineLatest(a, b, f)",
        "zip([$b], f) to combineLatest([$b], f)",
        &[("zip", "combineLatest")],
    ),
    (
        "rx.merge-to-concat",
        "merge(a, b) to concat(a, b), flatMap(f) to concatMap(f)",
        "merge($b) to concat($b), flatMap(f) to concatMap(f)",
        &[("merge", "concat"), ("mergeWith", "concatWith"), ("flatMap", "concatMap")],
    ),
    (
        "rx.concat-to-merge",
        "concat(a, b) to merge(a, b), concatMap(f) to flatMap(f)",
        "concat($b) to merge($b), concatMap(f) to flatMap(f)",
        &[("concat", "merge"), ("concatWith", "mergeWith"), ("concatMap", "flatMap")],
    ),
    (
        "rx.switch-to-merge",
        "switchMap(f) to flatMap(f): keep the older inner streams too",
        "flatMapLatest(f) to flatMap(f): keep the older inner streams too",
        &[("switchMap", "flatMap"), ("flatMapLatest", "flatMap")],
    ),
    (
        "rx.merge-to-switch",
        "flatMap(f) to switchMap(f): drop the older inner streams",
        "flatMap(f) to flatMapLatest(f): drop the older inner streams",
        &[("flatMap", "switchMap")],
    ),
    (
        "rx.race-to-merge",
        "ambWith(b) to mergeWith(b), Flux.firstWithSignal(a, b) to Flux.merge(a, b)",
        "",
        &[("ambWith", "mergeWith"), ("ambArray", "mergeArray"), ("firstWithSignal", "merge")],
    ),
    ("rx.take-to-skip", "take(n) to skip(n)", "take(n) to skip(n)", &[("take", "skip")]),
    ("rx.skip-to-take", "skip(n) to take(n)", "skip(n) to take(n)", &[("skip", "take")]),
    ("rx.take-while-to-skip-while", "takeWhile(p) to skipWhile(p)", "takeWhile(p) to skipWhile(p)", &[("takeWhile", "skipWhile")]),
    ("rx.skip-while-to-take-while", "skipWhile(p) to takeWhile(p)", "skipWhile(p) to takeWhile(p)", &[("skipWhile", "takeWhile")]),
    (
        "rx.take-until-to-skip-until",
        "takeUntil(other) to skipUntil(other)",
        "takeUntil($other) to skipUntil($other)",
        &[("takeUntil", "skipUntil"), ("takeUntilOther", "skipUntilOther")],
    ),
    (
        "rx.skip-until-to-take-until",
        "skipUntil(other) to takeUntil(other)",
        "skipUntil($other) to takeUntil($other)",
        &[("skipUntil", "takeUntil"), ("skipUntilOther", "takeUntilOther")],
    ),
    ("rx.take-last-to-skip-last", "takeLast(n) to skipLast(n)", "takeLast(n) to skipLast(n)", &[("takeLast", "skipLast")]),
    ("rx.skip-last-to-take-last", "skipLast(n) to takeLast(n)", "skipLast(n) to takeLast(n)", &[("skipLast", "takeLast")]),
    (
        "rx.debounce-to-throttle",
        "debounce(t, unit) to throttleLast(t, unit): send while values keep coming (RxJava)",
        "",
        &[("debounce", "throttleLast"), ("throttleWithTimeout", "throttleLast")],
    ),
    (
        "rx.throttle-to-debounce",
        "throttleFirst(t, unit), throttleLast(t, unit) and sample(t, unit) to debounce(t, unit): send only after a pause (RxJava)",
        "",
        &[("throttleFirst", "debounce"), ("throttleLast", "debounce"), ("throttleLatest", "debounce"), ("sample", "debounce")],
    ),
    (
        "rx.first-to-last",
        "first(x) to last(x), blockFirst() to blockLast()",
        "",
        &[
            ("first", "last"),
            ("firstElement", "lastElement"),
            ("firstOrError", "lastOrError"),
            ("blockingFirst", "blockingLast"),
            ("blockFirst", "blockLast"),
        ],
    ),
    (
        "rx.last-to-first",
        "last(x) to first(x), blockLast() to blockFirst()",
        "",
        &[
            ("last", "first"),
            ("lastElement", "firstElement"),
            ("lastOrError", "firstOrError"),
            ("blockingLast", "blockingFirst"),
            ("blockLast", "blockFirst"),
        ],
    ),
    ("rx.any-to-all", "any(p) to all(p)", "", &[("any", "all")]),
    ("rx.all-to-any", "all(p) to any(p)", "", &[("all", "any")]),
    ("rx.scan-to-reduce", "", "scan(f) to reduce(f): only the last result", &[("scan", "reduce")]),
    ("rx.reduce-to-scan", "", "reduce(f) to scan(f): every result on the way", &[("reduce", "scan")]),
    (
        "rx.replay-to-publish",
        "replay() to publish(), cache() to share(): late subscribers miss the earlier values",
        "shareReplay(n) to share(): late subscribers miss the earlier values",
        &[("replay", "publish"), ("cache", "share"), ("shareReplay", "share")],
    ),
];

/// Operators that keep the type of the stream, so the stream can do without them.
const REMOVALS: &[(&str, &str, &[&str])] = &[
    ("rx.remove-filter", "remove filter(p)", &["filter", "where"]),
    ("rx.remove-distinct", "remove distinct() and distinctUntilChanged()", &["distinct", "distinctUntilChanged"]),
    ("rx.remove-debounce", "remove debounce(t)", &["debounce", "throttleWithTimeout", "sampleTimeout"]),
    (
        "rx.remove-throttle",
        "remove throttleFirst(t), throttleLast(t) and sample(t)",
        &["throttle", "throttleFirst", "throttleLast", "throttleLatest", "sample", "sampleFirst"],
    ),
    (
        "rx.remove-delay",
        "remove delay(t) and delayElements(t)",
        &["delay", "delayElement", "delayElements", "delaySequence", "delaySubscription"],
    ),
    ("rx.remove-start-with", "remove startWith(x)", &["startWith", "startWithItem", "startWithArray", "startWithIterable"]),
    ("rx.remove-append", "remove concatWith(b)", &["concatWith", "concatWithValues"]),
    ("rx.remove-default-if-empty", "remove defaultIfEmpty(x)", &["defaultIfEmpty", "switchIfEmpty"]),
    (
        "rx.remove-catch",
        "remove onErrorReturn(f) and onErrorResume(f)",
        &["catch", "onErrorReturn", "onErrorReturnItem", "onErrorResume", "onErrorResumeNext", "onErrorResumeWith", "onErrorComplete"],
    ),
    ("rx.remove-retry", "remove retry(n)", &["retry", "retryWhen"]),
    ("rx.remove-repeat", "remove repeat(n)", &["repeat", "repeatWhen"]),
    ("rx.remove-timeout", "remove timeout(t)", &["timeout"]),
    (
        "rx.remove-tap",
        "remove doOnNext(f), doOnError(f) and the like",
        &["do", "doOnNext", "doOnError", "doOnComplete", "doOnCompleted", "doOnSuccess", "doOnSubscribe", "doOnEach", "doOnTerminate"],
    ),
    ("rx.remove-finally", "remove doFinally(f)", &["finally", "doFinally", "doAfterTerminate"]),
    ("rx.remove-take", "remove take(n)", &["take"]),
    ("rx.remove-take-until", "remove takeUntil(other)", &["takeUntil", "takeUntilOther"]),
    ("rx.remove-share", "remove share(): every subscriber starts the source again", &["share", "shareReplay", "cache"]),
];

pub const DROP_ERROR_HANDLER: &str = "rx.drop-error-handler";
pub const DROP_COMPLETED_HANDLER: &str = "rx.drop-completed-handler";
pub const ERROR_TO_COMPLETED: &str = "rx.error-to-completed";

/// The mutators of a language with their descriptions; none for C and C++.
pub fn catalog(language: Language) -> Vec<(&'static str, String)> {
    let php = language == Language::Php;
    if !php && language != Language::Java {
        return Vec::new();
    }

    let swaps = SWAPS.iter().map(|(id, java, other, _)| (*id, if php { other.replace("$b", "$other") } else { java.to_string() }));
    let mut all: Vec<_> = swaps.filter(|(_, text)| !text.is_empty()).collect();
    all.extend(REMOVALS.iter().filter(|(id, _, _)| !php || *id != "rx.remove-append").map(|(id, text, _)| {
        let text = match (php, *id) {
            (true, "rx.remove-throttle") => "remove throttle(t)",
            (true, "rx.remove-delay") => "remove delay(t)",
            (true, "rx.remove-catch") => "remove catch(f)",
            (true, "rx.remove-tap") => "remove do(f)",
            (true, "rx.remove-finally") => "remove finally(f)",
            (true, "rx.remove-debounce") => "remove debounce(t)",
            _ => text,
        };
        (*id, text.to_string())
    }));
    all.extend([
        (DROP_ERROR_HANDLER, "subscribe(next, error) to subscribe(next)".to_string()),
        (DROP_COMPLETED_HANDLER, "subscribe(next, error, complete) to subscribe(next, error)".to_string()),
        (ERROR_TO_COMPLETED, "observer.onError(e) to observer.onComplete()".to_string()),
    ]);
    if php {
        all.iter_mut()
            .filter(|(id, _)| *id == ERROR_TO_COMPLETED)
            .for_each(|m| m.1 = "$observer->onError($e) to $observer->onCompleted()".to_string());
    }

    all
}

/// True when a file uses one of the libraries. Without types, that is all that tells their operators from others.
pub fn used(language: Language, source: &str) -> bool {
    match language {
        Language::Java => source.lines().any(|line| {
            let import = line.trim_start().strip_prefix("import ").map(|name| name.trim_start().trim_start_matches("static ").trim_start());
            import.is_some_and(|name| ["io.reactivex.", "reactor.core."].iter().any(|package| name.starts_with(package)))
        }),
        Language::Php => source.contains("use Rx\\") || source.contains("\\Rx\\"),
        _ => false,
    }
}

pub fn swaps(language: Language, name: &str) -> impl Iterator<Item = (&'static str, &'static str)> {
    let php = language == Language::Php;
    SWAPS.iter().filter(move |(_, java, other, _)| !(if php { other } else { java }).is_empty()).flat_map(move |(id, _, _, names)| {
        names
            .iter()
            .filter(move |(from, _)| *from == name)
            .map(move |(_, to)| (*id, if php && *to == "switchMap" { "flatMapLatest" } else { *to }))
    })
}

pub fn removal(language: Language, name: &str) -> Option<&'static str> {
    let found = REMOVALS.iter().find(|(_, _, names)| names.contains(&name)).map(|(id, _, _)| *id);
    // `where` is a word of query builders in Java, and RxPHP has no concatWith.
    found.filter(|id| if language == Language::Java { name != "where" } else { *id != "rx.remove-append" })
}
