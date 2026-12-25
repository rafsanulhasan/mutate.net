//! Mutators for stores: Redux, Redux Toolkit, Reselect, React's useReducer, NgRx, redux-observable and redux-saga.
//! They know the libraries by what a file imports, and plain reducers by their shape: `(state, action) => next state`.
//! js/src/store.mjs finds the same mutants; js/test/shared/store-mutants.json is the list both are tested with.

use std::collections::{HashMap, HashSet};

use oxc_ast::AstKind;
use oxc_ast::ast::*;
use oxc_span::{GetSpan, Span};

use crate::analyze::Collector;

const IGNORE_ACTION: &str = "store.reducer.ignore-action";
const DROP_UPDATE: &str = "store.reducer.drop-update";
const DROP_SPREAD: &str = "store.reducer.drop-state-spread";
const MUTATE_STATE: &str = "store.reducer.mutate-state";
const DROP_CASE: &str = "store.reducer.drop-case";
const DROP_SLICE: &str = "store.reducer.drop-slice";
const OTHER_OPERATION: &str = "store.entity.other-operation";
const EFFECT_IGNORES: &str = "store.effect.ignore-action";
const SKIP_EFFECT: &str = "store.effect.skip";
const REJECT_TO_FULFILL: &str = "store.effect.reject-to-fulfill";
const DROP_UNWRAP: &str = "store.dispatch.drop-unwrap";
const BLOCK_ACTION: &str = "store.middleware.block-action";
const NO_MEMO: &str = "store.selector.no-memo";

pub const CATALOG: &[(&str, &str)] = &[
    (IGNORE_ACTION, "a reducer returns the state it was given"),
    (DROP_UPDATE, "{ ...state, a: 1, b: 2 } to { ...state, b: 2 }"),
    (DROP_SPREAD, "{ ...state, a: 1 } to { a: 1 }"),
    (MUTATE_STATE, "{ ...state, a: 1 } to Object.assign(state, { a: 1 }), which changes the old state"),
    (DROP_CASE, "remove addCase, addMatcher or addDefaultCase, or an action of an on(...)"),
    (DROP_SLICE, "remove a reducer from combineReducers, configureStore or provideStore"),
    (OTHER_OPERATION, "an entity adapter adds instead of upserting or setting, or the other way round"),
    (EFFECT_IGNORES, "an effect does not react to an action: ofType(a, b) to ofType(b)"),
    (SKIP_EFFECT, "a saga does not run an effect: yield put(action) to yield undefined"),
    (REJECT_TO_FULFILL, "a failed thunk succeeds: rejectWithValue(error) to error"),
    (DROP_UNWRAP, "dispatch(thunk()).unwrap() to dispatch(thunk())"),
    (BLOCK_ACTION, "middleware does not pass an action on: next(action) to undefined"),
    (NO_MEMO, "a createSelector that builds an object or array builds a new one on every call"),
];

const CASE_METHODS: &[&str] = &["addCase", "addAsyncThunk", "addMatcher", "addDefaultCase"];

/// Not take and delay: a saga that waits for them in a loop would never stop without them.
const SAGA_EFFECTS: &[&str] = &[
    "put",
    "putResolve",
    "call",
    "apply",
    "cps",
    "fork",
    "spawn",
    "cancel",
    "all",
    "takeEvery",
    "takeLatest",
    "takeLeading",
    "debounce",
    "throttle",
];

/// First parameters of functions that take an action second and are no reducers.
const NOT_STATES: &[&str] = &["dispatch", "next", "store", "api", "context", "ctx"];

/// Methods that give a new array or object on every call.
const BUILDING_METHODS: &[&str] = &[
    "filter",
    "map",
    "flatMap",
    "slice",
    "concat",
    "sort",
    "toSorted",
    "reverse",
    "toReversed",
    "entries",
    "fromEntries",
    "keys",
    "values",
    "assign",
];

fn entity_swap(name: &str) -> Option<&'static str> {
    Some(match name {
        "addOne" => "upsertOne",
        "upsertOne" | "setOne" => "addOne",
        "addMany" => "upsertMany",
        "upsertMany" | "setMany" => "addMany",
        "setAll" => "setMany",
        _ => return None,
    })
}

fn is_or_below(module: &str, name: &str) -> bool {
    module.strip_prefix(name).is_some_and(|rest| rest.is_empty() || rest.starts_with('/'))
}

fn toolkit(module: &str) -> bool {
    is_or_below(module, "@reduxjs/toolkit")
}

fn redux(module: &str) -> bool {
    module == "redux" || toolkit(module)
}

fn ngrx_store(module: &str) -> bool {
    module == "@ngrx/store"
}

fn of_type(module: &str) -> bool {
    module == "@ngrx/effects" || module == "redux-observable"
}

fn selectors(module: &str) -> bool {
    module == "reselect" || toolkit(module) || ngrx_store(module)
}

fn entities(module: &str) -> bool {
    module == "@ngrx/entity" || toolkit(module)
}

fn saga(module: &str) -> bool {
    module == "redux-saga/effects" || is_or_below(module, "typed-redux-saga")
}

/// What a file imports and declares that has to do with stores.
#[derive(Default)]
pub(crate) struct StoreFile {
    /// Local name to module and imported name.
    imports: HashMap<String, (String, String)>,
    toolkit: bool,
    /// Reducers get a draft that may be changed.
    drafts: bool,
    /// The names that hold entity adapters.
    adapters: HashSet<String>,
}

impl StoreFile {
    pub(crate) fn of(program: &Program) -> Self {
        let mut file = Self::default();
        for statement in &program.body {
            let Statement::ImportDeclaration(import) = statement else { continue };
            for specifier in import.specifiers.iter().flatten() {
                let imported = match specifier {
                    ImportDeclarationSpecifier::ImportSpecifier(s) => s.imported.name().to_string(),
                    ImportDeclarationSpecifier::ImportDefaultSpecifier(_) => "default".to_string(),
                    ImportDeclarationSpecifier::ImportNamespaceSpecifier(_) => "*".to_string(),
                };
                file.imports.insert(specifier.local().name.to_string(), (import.source.value.as_str().unwrap_or_default().to_string(), imported));
            }
        }

        file.toolkit = file.imports.values().any(|(module, _)| toolkit(module));
        file.drafts = file.toolkit || file.imports.values().any(|(module, _)| module == "immer");
        for statement in &program.body {
            let declaration = match statement {
                Statement::VariableDeclaration(d) => &**d,
                Statement::ExportDeclaration(e) => match &e.declaration {
                    Declaration::VariableDeclaration(d) => &**d,
                    _ => continue,
                },
                _ => continue,
            };
            for d in &declaration.declarations {
                if let (Some(name), Some(Expression::CallExpression(call))) = (d.id.get_identifier_name(), &d.init)
                    && file.is_call_of(&call, "createEntityAdapter", entities)
                {
                    file.adapters.insert(name.to_string());
                }
            }
        }

        file
    }

    /// True for a call of the function `name` that the file imports from one of `modules`.
    fn is_call_of(&self, call: &CallExpression, name: &str, modules: fn(&str) -> bool) -> bool {
        matches!(&call.callee, Expression::Identifier(id)
            if self.imports.get(id.name.as_str()).is_some_and(|(module, imported)| imported == name && modules(module)))
    }

    fn adapter_operation(&self, member: &StaticMemberExpression) -> Option<&'static str> {
        match &member.object {
            Expression::Identifier(id) if !member.optional && self.adapters.contains(id.name.as_str()) => entity_swap(&member.property.name),
            _ => None,
        }
    }
}

/// The name of a method call: `addCase` in `builder.addCase(...)`.
fn method_name<'b>(call: &'b CallExpression) -> Option<&'b str> {
    match &call.callee {
        Expression::StaticMemberExpression(m) if !call.optional && !m.optional => Some(m.property.name.as_str()),
        _ => None,
    }
}

/// The name of a property or method of an object literal.
fn property_name(kind: Option<&AstKind>) -> Option<String> {
    let key = match kind {
        Some(AstKind::ObjectProperty(p)) if !p.key.is_computed() => &p.key,
        Some(AstKind::ObjectMethodProperty(p)) if !p.key.is_computed() => &p.key,
        _ => return None,
    };
    key.static_name()?.as_str().map(str::to_string)
}

fn is_state(expression: &Expression, state: &str) -> bool {
    matches!(expression, Expression::Identifier(id) if id.name == state)
}

/// `state` or `state.a.b`.
fn is_part_of_state(expression: &Expression, state: &str) -> bool {
    match expression {
        Expression::StaticMemberExpression(m) if !m.optional => is_part_of_state(&m.object, state),
        Expression::ComputedMemberExpression(m) if !m.optional => is_part_of_state(&m.object, state),
        _ => is_state(expression, state),
    }
}

/// True for a function whose result is a new object or array every time: `() => ({ ... })`, `() => xs.filter(...)`.
fn builds_new(function: &Argument) -> bool {
    fn new(expression: &Expression) -> bool {
        match expression {
            Expression::ObjectExpression(_) | Expression::ArrayExpression(_) => true,
            Expression::CallExpression(call) => method_name(call).is_some_and(|n| BUILDING_METHODS.contains(&n)),
            _ => false,
        }
    }

    let body = match function {
        Argument::ArrowFunctionExpression(f) => match &f.body {
            ArrowFunctionBody::FunctionBody(body) => body,
            other => return other.as_expression().is_some_and(new),
        },
        Argument::FunctionExpression(f) => match &f.body {
            Some(body) => body,
            None => return false,
        },
        _ => return false,
    };
    matches!(body.statements.last(), Some(Statement::ReturnStatement(r)) if r.argument.as_ref().is_some_and(new))
}

impl<'a> Collector<'a, '_> {
    /// The node `up` levels above the node at `index` of the stack.
    fn above(&self, index: usize, up: usize) -> Option<&AstKind<'a>> {
        index.checked_sub(up).map(|i| &self.stack[i])
    }

    fn text(&self, span: Span) -> &str {
        &self.source[span.start as usize..span.end as usize]
    }

    /// Where the function closest around the current node is on the stack.
    fn function_around(&self) -> Option<usize> {
        self.stack.iter().rposition(|a| matches!(a, AstKind::Function(_) | AstKind::ArrowFunctionExpression(_)))
    }

    /// The state parameter's name of the reducer at `index` of the stack; none for any other function.
    fn reduced_state(&self, index: usize) -> Option<String> {
        let (params, span) = match self.stack[index] {
            AstKind::Function(f) => (&f.params, f.span),
            AstKind::ArrowFunctionExpression(f) => (&f.params, f.span),
            _ => return None,
        };
        let state = params.items.first()?.pattern.get_identifier_name()?.to_string();
        let case = match self.above(index, 1) {
            Some(AstKind::CallExpression(call)) if call.arguments.last().is_some_and(|a| a.span() == span) => {
                self.store.is_call_of(call, "on", ngrx_store)
                    || (self.store.toolkit && method_name(call).is_some_and(|n| CASE_METHODS.contains(&n)))
            }
            _ => false,
        };
        if case || (self.store.toolkit && self.is_slice_reducer(index)) {
            return Some(state);
        }

        let takes_action = params.rest.is_none()
            && match params.items.as_slice() {
                [_, action] => match &action.pattern {
                    BindingPattern::ObjectPattern(o) => o.properties.iter().any(|p| !p.key.is_computed() && p.key.is_specific_static_name("type")),
                    pattern => pattern.get_identifier_name().is_some_and(|n| n == "action"),
                },
                _ => false,
            };
        (takes_action && !NOT_STATES.contains(&state.as_str())).then_some(state)
    }

    /// `createSlice({ reducers: { name(state) { }, other: { reducer(state) { }, prepare } } })`
    fn is_slice_reducer(&self, function: usize) -> bool {
        // The function, its property, the object of reducers and the property that holds it.
        let mut at = 1;
        if property_name(self.above(function, 1)).is_some_and(|n| n == "reducer")
            && property_name(self.above(function, 3)).is_some_and(|n| n != "reducers")
        {
            at = 3;
        }

        property_name(self.above(function, at)).is_some()
            && property_name(self.above(function, at + 2)).is_some_and(|n| n == "reducers")
            && matches!(self.above(function, at + 4), Some(AstKind::CallExpression(call)) if self.store.is_call_of(call, "createSlice", redux))
    }

    /// True in the function that Redux Toolkit builds a reducer with: `createReducer(state, (builder) => ...)`, or
    /// `extraReducers` and `reducers` of `createSlice`. It runs one time, at the first use of the reducer, so whichever
    /// test is first reaches it and every test depends on it.
    pub(crate) fn runs_once(&self) -> bool {
        if !self.store.toolkit {
            return false;
        }

        let Some(function) = self.function_around() else { return false };
        match self.above(function, 1) {
            Some(AstKind::CallExpression(call)) => {
                call.arguments.get(1).is_some_and(|a| a.span() == self.stack[function].span()) && self.store.is_call_of(call, "createReducer", redux)
            }
            property => {
                property_name(property).is_some_and(|n| n == "extraReducers" || n == "reducers")
                    && matches!(self.above(function, 3), Some(AstKind::CallExpression(call)) if self.store.is_call_of(call, "createSlice", redux))
            }
        }
    }

    /// True when the current node is all that the function at `function` returns there: `return x` or `() => x`.
    fn is_returned(&self, span: Span, function: usize) -> bool {
        let mut span = span;
        for (i, ancestor) in self.stack.iter().enumerate().rev() {
            match ancestor {
                AstKind::TSAsExpression(_) | AstKind::TSSatisfiesExpression(_) => span = ancestor.span(),
                AstKind::ReturnStatement(_) => return true,
                AstKind::ArrowFunctionExpression(a) => {
                    return i == function && !matches!(a.body, ArrowFunctionBody::FunctionBody(_)) && a.body.span() == span;
                }
                _ => return false,
            }
        }

        false
    }

    /// The store mutants of the expression at `span`.
    pub(crate) fn store_mutations(&mut self, kind: AstKind<'a>, span: Span) {
        if matches!(kind, AstKind::TSSatisfiesExpression(_)) {
            return;
        }

        if let Some(function) = self.function_around()
            && let Some(state) = self.reduced_state(function)
        {
            let returned = self.is_returned(span, function);
            // condition ? changed : state: cond.to-false and cond.to-true turn it into the state.
            let covered = match kind {
                AstKind::IdentifierReference(id) => id.name == state.as_str(),
                AstKind::ConditionalExpression(c) => is_state(&c.consequent, &state) || is_state(&c.alternate, &state),
                _ => false,
            };
            if returned && !covered {
                self.replace(IGNORE_ACTION, span, state.clone());
            }

            self.state_copy(kind, span, &state, returned);
        }

        match kind {
            AstKind::CallExpression(call) => self.store_call(call, span),
            AstKind::StaticMemberExpression(member) => {
                let assigned = matches!(self.parent(), Some(AstKind::AssignmentExpression(a)) if a.left.span() == span);
                if let Some(to) = self.store.adapter_operation(member)
                    && !assigned
                {
                    let text = format!("{}{to}", &self.source[span.start as usize..member.property.span.start as usize]);
                    self.replace(OTHER_OPERATION, span, text);
                }
            }
            AstKind::ObjectExpression(object) if object.properties.len() > 1 && self.is_reducer_map(span) => {
                let items: Vec<Span> = object.properties.iter().map(GetSpan::span).collect();
                for (i, property) in object.properties.iter().enumerate() {
                    if !property.is_spread() {
                        let text = format!("{{ {} }}", self.without(&items, i));
                        self.replace(DROP_SLICE, span, text);
                    }
                }
            }
            _ => {}
        }
    }

    /// The items of a list but one, as written, with commas between them.
    fn without(&self, items: &[Span], index: usize) -> String {
        items.iter().enumerate().filter(|(i, _)| *i != index).map(|(_, s)| self.text(*s)).collect::<Vec<_>>().join(", ")
    }

    /// `{ ...state, a: 1 }` and `[...state, item]` in a reducer.
    fn state_copy(&mut self, kind: AstKind<'a>, span: Span, state: &str, returned: bool) {
        let (items, spreads, source, holes) = match kind {
            AstKind::ObjectExpression(o) => {
                let source = match o.properties.first() {
                    Some(ObjectPropertyKind::SpreadProperty(s)) => &s.argument,
                    _ => return,
                };
                let items: Vec<Span> = o.properties.iter().map(GetSpan::span).collect();
                (items, o.properties.iter().map(|p| p.is_spread()).collect::<Vec<_>>(), source, false)
            }
            AstKind::ArrayExpression(a) => {
                let source = match a.elements.first() {
                    Some(ArrayExpressionElement::SpreadElement(s)) => &s.argument,
                    _ => return,
                };
                let holes = a.elements.iter().any(|e| matches!(e, ArrayExpressionElement::Elision(_)));
                (a.elements.iter().map(GetSpan::span).collect(), Vec::new(), source, holes)
            }
            _ => return,
        };
        if items.len() < 2 || !is_part_of_state(source, state) {
            return;
        }

        let whole_state = is_state(source, state);
        let is_object = matches!(kind, AstKind::ObjectExpression(_));
        if is_object && (items.len() > 2 || !returned) {
            for i in (1..items.len()).filter(|i| !spreads[*i]) {
                let text = format!("{{ {} }}", self.without(&items, i));
                self.replace(DROP_UPDATE, span, text);
            }
        }

        let rest = self.without(&items, 0);
        self.replace(DROP_SPREAD, span, if is_object { format!("{{ {rest} }}") } else { format!("[{rest}]") });
        if !self.store.drafts && whole_state && !holes {
            let text = if is_object { format!("Object.assign({state}, {{ {rest} }})") } else { format!("({state}.push({rest}), {state})") };
            self.replace(MUTATE_STATE, span, text);
        }
    }

    fn store_call(&mut self, call: &'a CallExpression<'a>, span: Span) {
        // A call in an optional chain cannot lose a part of it.
        if call.optional || matches!(self.parent(), Some(AstKind::ChainExpression(_))) {
            return;
        }

        let parent = self.parent().copied();
        let name = method_name(call);
        let callee = match &call.callee {
            Expression::Identifier(id) => Some(id.name.as_str()),
            _ => None,
        };
        let args: Vec<Span> = call.arguments.iter().map(GetSpan::span).collect();
        let plain = !call.arguments.iter().any(Argument::is_spread);
        let object = match &call.callee {
            Expression::StaticMemberExpression(m) => Some(&m.object),
            _ => None,
        };
        let on_call = matches!(object, Some(Expression::CallExpression(_)));

        if let (Some(object), Some(name)) = (object, name)
            && self.store.toolkit
            && CASE_METHODS.contains(&name)
            && (on_call || !matches!(parent, Some(AstKind::ExpressionStatement(_))))
        {
            return self.replace(DROP_CASE, span, self.text(object.span()).to_string());
        }

        let is_on = self.store.is_call_of(call, "on", ngrx_store);
        if plain && (is_on || self.store.is_call_of(call, "ofType", of_type)) {
            let Some(first) = args.first() else { return };
            let head = self.source[span.start as usize..first.start as usize].to_string();
            for i in 0..args.len() - usize::from(is_on) {
                let text = format!("{head}{})", self.without(&args, i));
                self.replace(if is_on { DROP_CASE } else { EFFECT_IGNORES }, span, text);
            }
            return;
        }

        if self.store.toolkit && args.len() <= 2 && plain && (name == Some("rejectWithValue") || callee == Some("rejectWithValue")) {
            let text = args.first().map_or("undefined", |a| self.text(*a)).to_string();
            return self.replace(REJECT_TO_FULFILL, span, text);
        }

        if let Some(Expression::CallExpression(dispatched)) = object
            && name == Some("unwrap")
            && args.is_empty()
            && (self.store.toolkit || matches!(&dispatched.callee, Expression::Identifier(id) if id.name == "dispatch"))
        {
            return self.replace(DROP_UNWRAP, span, self.text(dispatched.span).to_string());
        }

        if let (Some(AstKind::YieldExpression(y)), Some(callee)) = (parent, callee)
            && !y.delegate
            && let Some((module, imported)) = self.store.imports.get(callee)
            && saga(module)
            && SAGA_EFFECTS.contains(&imported.as_str())
        {
            return self.replace(SKIP_EFFECT, span, "undefined".to_string());
        }

        if callee.is_some_and(|c| self.is_middleware_next(c, args.len(), span)) {
            return self.replace(BLOCK_ACTION, span, "undefined".to_string());
        }

        if let Expression::StaticMemberExpression(member) = &call.callee
            && let Some(to) = self.store.adapter_operation(member)
        {
            let property = member.property.span;
            let text = format!(
                "{}{to}{}",
                &self.source[span.start as usize..property.start as usize],
                &self.source[property.end as usize..span.end as usize]
            );
            return self.replace(OTHER_OPERATION, span, text);
        }

        if plain && args.len() > 1 && self.store.is_call_of(call, "createSelector", selectors) && call.arguments.last().is_some_and(builds_new) {
            // The selector with everything it has (resultFunc, projector, ...), but called it computes its result every time.
            let text = format!(
                "((...f) => Object.assign((...a) => f.at(-1)(...f.slice(0, -1).map((g) => g(...a))), {}(...f)))({})",
                callee.unwrap_or_default(),
                self.without(&args, usize::MAX)
            );
            self.replace_shown(NO_MEMO, span, text, "createSelector(...) without memoization");
        }
    }

    /// `store => next => action => { ... next(action) ... }`
    fn is_middleware_next(&self, callee: &str, arguments: usize, span: Span) -> bool {
        if arguments != 1 || matches!(self.parent(), Some(AstKind::ExpressionStatement(_))) {
            return false;
        }

        let Some(on_action) = self.function_around() else { return false };
        let arrow = |up: usize| match self.above(on_action, up) {
            Some(AstKind::ArrowFunctionExpression(f)) if f.params.items.len() == 1 && f.params.rest.is_none() => Some(*f),
            _ => None,
        };
        let (Some(action), Some(next), Some(store)) = (arrow(0), arrow(1), arrow(2)) else { return false };
        next.body.span() == action.span
            && store.body.span() == next.span
            && action.body.span() != span // arrow.to-undefined
            && next.params.items[0].pattern.get_identifier_name().is_some_and(|n| n == callee)
    }

    /// The object of `combineReducers({ ... })`, `provideStore({ ... })`, `StoreModule.forRoot({ ... })` or
    /// `configureStore({ reducer: { ... } })`.
    fn is_reducer_map(&self, span: Span) -> bool {
        match self.parent() {
            Some(AstKind::CallExpression(call)) if call.arguments.first().is_some_and(|a| a.span() == span) => {
                let combines = |module: &str| redux(module) || ngrx_store(module);
                let for_root = || match &call.callee {
                    Expression::StaticMemberExpression(m) if m.property.name == "forRoot" => match &m.object {
                        Expression::Identifier(id) => self.store.imports.get(id.name.as_str()).is_some_and(|(_, name)| name == "StoreModule"),
                        _ => false,
                    },
                    _ => false,
                };
                self.store.is_call_of(call, "combineReducers", combines) || self.store.is_call_of(call, "provideStore", ngrx_store) || for_root()
            }
            parent @ Some(AstKind::ObjectProperty(p)) if p.value.span() == span && property_name(parent).is_some_and(|n| n == "reducer") => {
                matches!(self.above(self.stack.len(), 3), Some(AstKind::CallExpression(call)) if self.store.is_call_of(call, "configureStore", redux))
            }
            _ => false,
        }
    }
}

#[cfg(test)]
mod tests {
    use crate::analyze::analyze;

    #[derive(serde::Deserialize)]
    struct Case {
        name: String,
        file: String,
        source: String,
        mutants: Vec<String>,
    }

    #[test]
    fn finds_what_the_babel_engine_finds() {
        let solid = |text: &str| text.chars().filter(|c| !c.is_whitespace()).collect::<String>();
        let cases: Vec<Case> = serde_json::from_str(include_str!("../../../js/test/shared/store-mutants.json")).unwrap();
        for case in cases {
            let found: Vec<String> = analyze(&case.source, &case.file, &|id| id.starts_with("store."))
                .unwrap()
                .mutations
                .iter()
                .map(|m| solid(&format!("{}: {} => {}{}", m.id, m.original_text, m.replacement_text, if m.runs_once { "(once)" } else { "" })))
                .collect();
            assert_eq!(found, case.mutants.iter().map(|m| solid(m)).collect::<Vec<_>>(), "{}", case.name);
        }
    }
}
