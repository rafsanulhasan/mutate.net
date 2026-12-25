// One small stream per RxJS mutant. test/rxjs.test.mjs mutates this file and runs every mutant with checks.mjs.
import {
  audit, auditTime, catchError, combineLatest, combineLatestWith, concat, concatAll, concatMap, concatWith, debounce,
  debounceTime, defaultIfEmpty, defer, delay, distinct, distinctUntilChanged, distinctUntilKeyChanged, endWith, exhaustAll,
  exhaustMap, filter, finalize, first, last, map, max, merge, mergeAll, mergeMap, mergeWith, min, race, raceWith, reduce,
  repeat, retry, sample, sampleTime, scan, share, shareReplay, skip, skipLast, skipUntil, skipWhile, startWith, Subject,
  switchAll, switchMap, take, takeLast, takeUntil, takeWhile, tap, throttle, throttleTime, timeout, timer, zip, zipWith,
} from 'rxjs';
import * as Rx from 'rxjs';
import { take as takeSome } from 'rxjs/operators';

/** `on` makes a stream from marbles, and `log` notes what happens outside the values. */
export const streams = {
  combineLatest: (on) => combineLatest([on('a-b-c|'), on('-d---e|')]),
  combineLatestWith: (on) => on('a-b-c|').pipe(combineLatestWith(on('-d---e|'))),
  combineLatestOfObject: (on) => combineLatest({ left: on('a-b|'), right: on('-c|') }),
  zip: (on) => zip([on('a-b-c|'), on('-d---e|')]),
  zipWith: (on) => on('a-b-c|').pipe(zipWith(on('-d---e|'))),
  merge: (on) => merge(on('a-b-|'), on('-c-d|')),
  mergeWith: (on) => on('a-b-|').pipe(mergeWith(on('-c-d|'))),
  mergeMap: (on) => on('ab|').pipe(mergeMap((x) => on('1-2|').pipe(map((y) => x + y)))),
  mergeAll: (on) => on('ab|').pipe(map((x) => on('1-2|').pipe(map((y) => x + y))), mergeAll()),
  concat: (on) => concat(on('a-b-|'), on('-c-d|')),
  concatWith: (on) => on('a-b-|').pipe(concatWith(on('-c-d|'))),
  concatMap: (on) => on('ab|').pipe(concatMap((x) => on('1-2|').pipe(map((y) => x + y)))),
  concatAll: (on) => on('ab|').pipe(map((x) => on('1-2|').pipe(map((y) => x + y))), concatAll()),
  switchMap: (on) => on('ab|').pipe(switchMap((x) => on('1-2|').pipe(map((y) => x + y)))),
  switchAll: (on) => on('ab|').pipe(map((x) => on('1-2|').pipe(map((y) => x + y))), switchAll()),
  exhaustMap: (on) => on('ab|').pipe(exhaustMap((x) => on('1-2|').pipe(map((y) => x + y)))),
  exhaustAll: (on) => on('ab|').pipe(map((x) => on('1-2|').pipe(map((y) => x + y))), exhaustAll()),
  race: (on) => race(on('-a-b|'), on('--c-d|')),
  raceWith: (on) => on('-a-b|').pipe(raceWith(on('--c-d|'))),
  take: (on) => on('abc|').pipe(take(1)),
  skip: (on) => on('abc|').pipe(skip(1)),
  takeWhile: (on) => on('abc|').pipe(takeWhile((x) => x < 'b')),
  takeWhileWithLast: (on) => on('abc|').pipe(takeWhile((x) => x < 'b', true)),
  skipWhile: (on) => on('abc|').pipe(skipWhile((x) => x < 'b')),
  takeUntil: (on) => on('a-b-c|').pipe(takeUntil(on('---x|'))),
  skipUntil: (on) => on('a-b-c|').pipe(skipUntil(on('---x|'))),
  takeLast: (on) => on('abc|').pipe(takeLast(1)),
  skipLast: (on) => on('abc|').pipe(skipLast(1)),
  debounceTime: (on) => on('abc---d|').pipe(debounceTime(2)),
  debounce: (on) => on('abc---d|').pipe(debounce(() => timer(2))),
  throttleTime: (on) => on('abc---d|').pipe(throttleTime(2)),
  throttle: (on) => on('abc---d|').pipe(throttle(() => timer(2))),
  auditTime: (on) => on('abc---d|').pipe(auditTime(2)),
  audit: (on) => on('abc---d|').pipe(audit(() => timer(2))),
  sampleTime: (on) => on('abc---d|').pipe(sampleTime(2)),
  sample: (on) => on('abc---d|').pipe(sample(on('--x--x|'))),
  first: (on) => on('abc|').pipe(first()),
  last: (on) => on('abc|').pipe(last()),
  min: (on) => on('132|').pipe(map(Number), min()),
  max: (on) => on('132|').pipe(map(Number), max()),
  scan: (on) => on('123|').pipe(scan((sum, x) => sum + x, '')),
  reduce: (on) => on('123|').pipe(reduce((sum, x) => sum + x, '')),
  filter: (on) => on('abc|').pipe(filter((x) => x !== 'b')),
  distinct: (on) => on('aba|').pipe(distinct()),
  distinctUntilChanged: (on) => on('aab|').pipe(distinctUntilChanged()),
  distinctUntilKeyChanged: (on) => on('aab|').pipe(map((name) => ({ name })), distinctUntilKeyChanged('name')),
  delay: (on) => on('ab|').pipe(delay(3)),
  startWith: (on) => on('ab|').pipe(startWith('z')),
  endWith: (on) => on('ab|').pipe(endWith('z')),
  defaultIfEmpty: (on) => on('--|').pipe(defaultIfEmpty('none')),
  catchError: (on) => on('a#').pipe(catchError(() => on('z|'))),
  retry: (on) => on('a#').pipe(retry(2)),
  repeat: (on) => on('a|').pipe(repeat(2)),
  timeout: (on) => on('a-----b|').pipe(timeout(3)),
  tap: (on, log) => on('ab|').pipe(tap((x) => log('saw ' + x))),
  finalize: (on, log) => on('ab|').pipe(finalize(() => log('done'))),
  share: (on, log) => {
    const shared = defer(() => {
      log('started');
      return on('ab|');
    }).pipe(share());
    return merge(shared, shared);
  },
  shareReplay: (on) => {
    const shared = on('ab|').pipe(shareReplay(1));
    return concat(shared, shared);
  },
  wholeModule: (on) => on('abc|').pipe(Rx.skip(1), Rx.filter((x) => x !== 'b')),
  otherName: (on) => on('abc|').pipe(takeSome(2)),
  observer: (on, log) => {
    on('a#').subscribe({ next: (x) => log(x), error: (e) => log('failed: ' + e) });
    on('b|').subscribe({ next: (x) => log(x), complete() { log('completed'); } });
    return on('|');
  },
  handlers: (on, log) => {
    on('a#').subscribe((x) => log(x), (e) => log('failed: ' + e));
    for (const marbles of ['b#', 'c|']) {
      on(marbles).subscribe((x) => log(x), (e) => log('failed: ' + e), () => log('completed'));
    }
    return on('|');
  },
  subjectError: (on, log) => {
    const subject = new Subject();
    subject.subscribe({ error: (e) => log('failed: ' + e) });
    subject.error('broken');
    return on('|');
  },
};
