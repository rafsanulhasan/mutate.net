package main

import (
	"go/ast"
	"go/types"
	"strings"
)

// Mutators for reactive streams, RxGo and samber/ro: operators that combine, select or time values differently, and
// operators that are left out. The ids name what an operator does, so they are the same for the reactive libraries
// of the other languages.

// reactivePackages are the libraries whose methods and functions are operators.
var reactivePackages = map[string]bool{
	"github.com/reactivex/rxgo/v2": true,
	"github.com/samber/ro":         true,
}

type operatorSwap struct {
	id, description string
	names           [][2]string // from, to
}

// operatorSwaps name an operator and what takes its place. A swap is made only where the library has both with the
// same parameters and results, so RxGo's Scan and Reduce, which return different types, have none.
var operatorSwaps = []operatorSwap{
	{"rx.combine-latest-to-zip", "CombineLatest2(a, b) to Zip2(a, b) (ro)", [][2]string{{"CombineLatest", "Zip"}, {"CombineLatestWith", "ZipWith"}, {"CombineLatestAll", "ZipAll"}}},
	{"rx.zip-to-combine-latest", "Zip2(a, b) to CombineLatest2(a, b) (ro)", [][2]string{{"Zip", "CombineLatest"}, {"ZipWith", "CombineLatestWith"}, {"ZipAll", "CombineLatestAll"}}},
	{"rx.merge-to-concat", "Merge(a, b) to Concat(a, b)", [][2]string{{"Merge", "Concat"}, {"MergeWith", "ConcatWith"}, {"MergeAll", "ConcatAll"}}},
	{"rx.concat-to-merge", "Concat(a, b) to Merge(a, b)", [][2]string{{"Concat", "Merge"}, {"ConcatWith", "MergeWith"}, {"ConcatAll", "MergeAll"}}},
	{"rx.race-to-merge", "Amb(a, b) and Race(a, b) to Merge(a, b)", [][2]string{{"Amb", "Merge"}, {"Race", "Merge"}, {"RaceWith", "MergeWith"}}},
	{"rx.take-to-skip", "Take(n) to Skip(n)", [][2]string{{"Take", "Skip"}}},
	{"rx.skip-to-take", "Skip(n) to Take(n)", [][2]string{{"Skip", "Take"}}},
	{"rx.take-while-to-skip-while", "TakeWhile(p) to SkipWhile(p)", [][2]string{{"TakeWhile", "SkipWhile"}}},
	{"rx.skip-while-to-take-while", "SkipWhile(p) to TakeWhile(p)", [][2]string{{"SkipWhile", "TakeWhile"}}},
	{"rx.take-until-to-skip-until", "TakeUntil(other) to SkipUntil(other) (ro)", [][2]string{{"TakeUntil", "SkipUntil"}}},
	{"rx.skip-until-to-take-until", "SkipUntil(other) to TakeUntil(other) (ro)", [][2]string{{"SkipUntil", "TakeUntil"}}},
	{"rx.take-last-to-skip-last", "TakeLast(n) to SkipLast(n)", [][2]string{{"TakeLast", "SkipLast"}}},
	{"rx.skip-last-to-take-last", "SkipLast(n) to TakeLast(n)", [][2]string{{"SkipLast", "TakeLast"}}},
	{"rx.first-to-last", "First() to Last()", [][2]string{{"First", "Last"}, {"Head", "Tail"}, {"FirstOrDefault", "LastOrDefault"}}},
	{"rx.last-to-first", "Last() to First()", [][2]string{{"Last", "First"}, {"Tail", "Head"}, {"LastOrDefault", "FirstOrDefault"}}},
	{"rx.min-to-max", "Min() to Max()", [][2]string{{"Min", "Max"}}},
	{"rx.max-to-min", "Max() to Min()", [][2]string{{"Max", "Min"}}},
	{"rx.scan-to-reduce", "Scan(f, seed) to Reduce(f, seed): only the last result (ro)", [][2]string{{"Scan", "Reduce"}}},
	{"rx.reduce-to-scan", "Reduce(f, seed) to Scan(f, seed): every result on the way (ro)", [][2]string{{"Reduce", "Scan"}}},
}

type operatorRemoval struct {
	id, description string
	names           []string
}

// operatorRemovals are operators that keep the type of the stream, so the stream can do without them.
var operatorRemovals = []operatorRemoval{
	{"rx.remove-filter", "remove Filter(p)", []string{"Filter"}},
	{"rx.remove-distinct", "remove Distinct() and DistinctUntilChanged()", []string{"Distinct", "DistinctBy", "DistinctUntilChanged"}},
	{"rx.remove-debounce", "remove Debounce(t) (RxGo)", []string{"Debounce"}},
	{"rx.remove-throttle", "remove Sample(t) and ThrottleTime(t)", []string{"Sample", "SampleTime", "SampleWhen", "ThrottleTime", "ThrottleWhen"}},
	{"rx.remove-delay", "remove Delay(t) (ro)", []string{"Delay", "DelayEach"}},
	{"rx.remove-start-with", "remove StartWith(x)", []string{"StartWith"}},
	{"rx.remove-append", "remove EndWith(x) (ro)", []string{"EndWith"}},
	{"rx.remove-default-if-empty", "remove DefaultIfEmpty(x)", []string{"DefaultIfEmpty"}},
	{"rx.remove-catch", "remove OnErrorReturn(f) and Catch(f)", []string{"Catch", "OnErrorResumeNext", "OnErrorResumeNextWith", "OnErrorReturn", "OnErrorReturnItem"}},
	{"rx.remove-retry", "remove Retry(n)", []string{"BackOffRetry", "Retry", "RetryWithConfig"}},
	{"rx.remove-repeat", "remove Repeat(n)", []string{"Repeat", "RepeatWith"}},
	{"rx.remove-timeout", "remove Timeout(t) (ro)", []string{"Timeout"}},
	{"rx.remove-tap", "remove Tap(f) (ro)", []string{"Do", "DoOnComplete", "DoOnError", "DoOnNext", "DoOnSubscribe", "Tap", "TapOnComplete", "TapOnError", "TapOnNext", "TapOnSubscribe"}},
	{"rx.remove-finally", "remove TapOnFinalize(f) (ro)", []string{"DoOnFinalize", "TapOnFinalize"}},
	{"rx.remove-take", "remove Take(n)", []string{"Take"}},
	{"rx.remove-take-until", "remove TakeUntil(other)", []string{"TakeUntil"}},
	{"rx.remove-share", "remove Share(): every subscriber starts the source again (ro)", []string{"Share", "ShareReplay", "ShareReplayWithConfig", "ShareWithConfig"}},
}

func operatorDescriptors() []descriptor {
	var all []descriptor
	for _, s := range operatorSwaps {
		all = append(all, descriptor{s.id, s.description})
	}
	for _, r := range operatorRemovals {
		all = append(all, descriptor{r.id, r.description})
	}
	return all
}

// operatorBase splits the name of one of ro's variants (FilterIWithContext, Zip3) into the operator and the rest.
func operatorBase(name string) (base, variant string) {
	for _, suffix := range []string{"IWithContext", "WithContext", "I"} {
		if base, ok := strings.CutSuffix(name, suffix); ok {
			return base, suffix
		}
	}
	base = strings.TrimRight(name, "0123456789")
	return base, name[len(base):]
}

// call mutates a call of an operator: a method of RxGo's Observable, or a function of either library.
func (a *analyzer) call(e *ast.CallExpr) {
	function := ast.Unparen(e.Fun)
	switch f := function.(type) {
	case *ast.IndexExpr: // ro.Take[int](3)
		function = f.X
	case *ast.IndexListExpr:
		function = f.X
	}
	selector, ok := function.(*ast.SelectorExpr)
	if !ok {
		return
	}
	object, ok := a.info.Uses[selector.Sel].(*types.Func)
	if !ok || object.Pkg() == nil || !reactivePackages[object.Pkg().Path()] {
		return
	}
	typ := a.resultType(e)
	if typ == "" {
		return
	}
	start, end := a.offset(e.Pos()), a.offset(e.End())
	nameStart, nameEnd := a.offset(selector.Sel.Pos()), a.offset(selector.Sel.End())
	s := -1
	mutate := func(id, code string) {
		if !a.enabled(id) {
			return
		}
		if s < 0 {
			s = a.addSite(exprSite, start, end, typ)
		}
		a.add(id, s, start, end, code, code)
	}

	base, variant := operatorBase(object.Name())
	for _, swap := range operatorSwaps {
		for _, names := range swap.names {
			if names[0] == base && a.hasTwin(object, selector, names[1]+variant) {
				mutate(swap.id, a.text(start, nameStart)+names[1]+variant+a.text(nameEnd, end))
			}
		}
	}

	without := a.withoutOperator(object, e, selector)
	if without == "" {
		return
	}
	for _, removal := range operatorRemovals {
		for _, name := range removal.names {
			if name == object.Name() || name == base && strings.HasSuffix(variant, "WithContext") || name == base && variant == "I" {
				mutate(removal.id, without)
				return
			}
		}
	}
}

// hasTwin says whether the library has name beside function, with the same parameters and results.
func (a *analyzer) hasTwin(function *types.Func, selector *ast.SelectorExpr, name string) bool {
	var twin types.Object
	if function.Signature().Recv() == nil {
		twin = function.Pkg().Scope().Lookup(name)
	} else if receiver := a.info.TypeOf(selector.X); receiver != nil {
		twin, _, _ = types.LookupFieldOrMethod(receiver, true, function.Pkg(), name)
	}
	if twin, ok := twin.(*types.Func); ok {
		return types.Identical(function.Type(), twin.Type())
	}
	return false
}

// withoutOperator is what is left without the operator: the stream a method was called on, or a function that gives
// the stream back. Empty when the operator changes the type of the stream.
func (a *analyzer) withoutOperator(function *types.Func, e *ast.CallExpr, selector *ast.SelectorExpr) string {
	result := a.info.TypeOf(e)
	if function.Signature().Recv() != nil {
		if receiver := a.info.TypeOf(selector.X); receiver == nil || !types.Identical(receiver, result) {
			return ""
		}
		return a.text(a.offset(selector.X.Pos()), a.offset(selector.X.End()))
	}
	operator, ok := result.(*types.Signature)
	if !ok || operator.Params().Len() != 1 || operator.Results().Len() != 1 ||
		!types.Identical(operator.Params().At(0).Type(), operator.Results().At(0).Type()) {
		return ""
	}
	a.unnamed = false
	stream := types.TypeString(operator.Results().At(0).Type(), a.qualifier)
	if a.unnamed {
		return ""
	}
	return "func(source " + stream + ") " + stream + " { return source }"
}
