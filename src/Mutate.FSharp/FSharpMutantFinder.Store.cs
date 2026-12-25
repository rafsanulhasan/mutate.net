using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>Stores: Fluxor's reducers, effects and middleware, and the update functions of Elmish.</summary>
internal sealed partial class FSharpMutantFinder
{
    /// <summary>The reducer or update function being walked, or null in other code.</summary>
    private StoreFunction? _store;

    /// <summary>A function that takes a state and returns the next one.</summary>
    /// <param name="State">The name of the parameter that holds the state.</param>
    private sealed record StoreFunction(string State)
    {
        /// <summary>The expressions that are, as a whole, a state the function returns.</summary>
        public HashSet<object> Returned { get; } = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>The store mutants of a whole function: what it returns, by the kind of function it is.</summary>
    private void Store(SynBinding binding, Range name, bool setter, SynExpr body, FSharpType? returned, bool once)
    {
        _store = null;
        if (returned is null || _symbols.Definition(name, setter) is not { } function)
        {
            return;
        }

        if (HasAttribute(binding, "ReducerMethod") || IsOverrideOf(function, "Fluxor.Reducer", "Reduce"))
        {
            if (Parameters(binding, function) is [({ } state, var type), ..] && Equals(FSharpTypes.Strip(type), returned))
            {
                _store = new StoreFunction(state);
                EndValues(body, value => NextState(value, once));
            }
        }
        else if (HasAttribute(binding, "EffectMethod") || IsOverrideOf(function, "Fluxor.Effect", "HandleAsync"))
        {
            if (!IsSeveralStatements(body) && LastName(body) != "CompletedTask" && FSharpTypes.Name(returned) == "System.Threading.Tasks.Task" && returned.GenericArguments.Count == 0)
            {
                Add(body.Range, "store.effect.ignore-action", "System.Threading.Tasks.Task.CompletedTask", "Task.CompletedTask", once);
            }
        }
        else if (IsOverrideOf(function, "Fluxor.Middleware", "MayDispatchAction"))
        {
            EndValues(body, value =>
            {
                if (value is not SynExpr.Const) // bool.* flips it
                {
                    Add(value.Range, "store.middleware.allow-action", "true", null, once);
                    Add(value.Range, "store.middleware.block-action", "false", null, once);
                }
            });
        }
        else if (IsModelAndCommand(returned, out FSharpType? model))
        {
            // The model comes last in update msg model, so the last parameter of its type is the one.
            string? state = Parameters(binding, function).LastOrDefault(p => Equals(FSharpTypes.Strip(p.Type), model)).Name;
            _store = state is null ? null : new StoreFunction(state);
            EndValues(body, value => NextModelAndCommand(value, once));
        }
        else if (name.EndColumn - name.StartColumn == "update".Length && Text(name) == "update" && _text.Contains("Elmish", StringComparison.Ordinal)
            && Parameters(binding, function) is [_, ({ } last, var type)] && Equals(FSharpTypes.Strip(type), returned))
        {
            // Program.mkSimple takes an update that returns the model alone.
            _store = new StoreFunction(last);
            EndValues(body, value => NextState(value, once));
        }
    }

    private void NextState(SynExpr value, bool once)
    {
        value = Unparenthesize(value);
        _store!.Returned.Add(value);
        if (!IsThrow(value) && Text(value.Range) != _store.State)
        {
            Add(value.Range, "store.reducer.ignore-action", _store.State, null, once);
        }
    }

    private void NextModelAndCommand(SynExpr value, bool once)
    {
        value = Unparenthesize(value);
        if (value is SynExpr.Tuple { isStruct: false } tuple && tuple.exprs.Length == 2)
        {
            if (_store is not null)
            {
                NextState(tuple.exprs[0], once);
            }

            SynExpr command = tuple.exprs[1];
            if (LastName(command) != "none" && Text(command.Range) != "[]")
            {
                // A command is a list of effects: [] needs no name of the Elmish library.
                Add(command.Range, "store.effect.drop-command", "[]", "Cmd.none", once);
            }
        }
        else if (_store is not null && !IsThrow(value))
        {
            // Another function answers the message.
            Add(value.Range, "store.reducer.ignore-action", $"({_store.State}, [])", $"{_store.State}, Cmd.none", once);
        }
    }

    /// <summary>
    /// The mutants of <c>{ state with A = 1; B = 2 }</c> in a reducer: one field at a time keeps its old value. True when
    /// <c>with.remove</c> would repeat one of the reducer's mutants.
    /// </summary>
    private bool StateUpdate(SynExpr.Record record, SynExpr source, bool once)
    {
        if (_store is not { } store || source is not SynExpr.Ident { ident.idText: var name } || name != store.State)
        {
            return false;
        }

        bool returned = store.Returned.Contains(record);
        bool single = record.recordFields.Length == 1;
        if (returned && single)
        {
            return true; // store.reducer.ignore-action
        }

        foreach (SynExprRecordField field in record.recordFields.OfType<SynExprRecordFieldOrSpread.Field>().Select(f => f.field))
        {
            FSharpList<Ident> path = field.fieldName.Item1.LongIdent;
            if (field.expr is { Value: var value } && path.Length > 0)
            {
                // The field may be written with its record or module in front (Model.Count), or go into a nested record (Inner.Count).
                string old = $"{store.State}.{LastIdent(path).idText}";
                if (path.Length == 1 && Text(value.Range) != old)
                {
                    Add(value.Range, "store.reducer.drop-update", old, null, once);
                }
            }
        }

        return returned;
    }

    private void DispatchTwice(SynExpr.App app, bool once)
    {
        if (LastIdent(app.funcExpr) is { idText: "Dispatch" } name && IsOneLine(app.Range) && _symbols.Function(name.idRange)?.FullName is "Fluxor.IDispatcher.Dispatch" or "Fluxor.Dispatcher.Dispatch")
        {
            string call = Text(app.Range);
            StatementSwitch(app.Range, "store.dispatch.twice", $"({call}; {call})", once);
        }
    }

    /// <summary>The expressions a function can end with: the last one of each branch.</summary>
    private static void EndValues(SynExpr expression, Action<SynExpr> found)
    {
        switch (expression)
        {
            case SynExpr.Paren paren:
                EndValues(paren.expr, found);
                break;
            case SynExpr.Typed typed:
                EndValues(typed.expr, found);
                break;
            case SynExpr.Sequential sequential:
                EndValues(sequential.expr2, found);
                break;
            case SynExpr.LetOrUse letOrUse:
                EndValues(letOrUse.Item.Body, found);
                break;
            case SynExpr.IfThenElse { elseExpr: { } other } ifThenElse:
                EndValues(ifThenElse.thenExpr, found);
                EndValues(other.Value, found);
                break;
            case SynExpr.Match match:
                foreach (SynMatchClause clause in match.clauses)
                {
                    EndValues(clause.resultExpr, found);
                }

                break;
            case SynExpr.TryWith tryWith:
                EndValues(tryWith.tryExpr, found);
                foreach (SynMatchClause clause in tryWith.withCases)
                {
                    EndValues(clause.resultExpr, found);
                }

                break;
            case SynExpr.TryFinally tryFinally:
                EndValues(tryFinally.tryExpr, found);
                break;
            default:
                found(expression);
                break;
        }
    }

    /// <summary>True for <c>'model * Cmd&lt;'msg&gt;</c>. A command is a list of functions that take a dispatch function.</summary>
    private static bool IsModelAndCommand(FSharpType type, out FSharpType? model)
    {
        model = null;
        if (!type.IsTupleType || type.IsStructTupleType || type.GenericArguments is not [var first, var second])
        {
            return false;
        }

        model = FSharpTypes.Strip(first);
        second = FSharpTypes.Strip(second);
        return FSharpTypes.Name(second) == "Microsoft.FSharp.Collections.FSharpList"
            && IsFunctionToUnit(second.GenericArguments[0], out FSharpType? dispatch) && IsFunctionToUnit(dispatch!, out _);
    }

    private static bool IsFunctionToUnit(FSharpType type, out FSharpType? argument)
    {
        type = FSharpTypes.Strip(type);
        argument = type.IsFunctionType ? type.GenericArguments[0] : null;
        return argument is not null && FSharpTypes.IsUnit(FSharpTypes.Strip(type.GenericArguments[1]));
    }

    private static bool HasAttribute(SynBinding binding, string name) => binding.attributes.Any(list => list.Attributes.Any(a =>
        LastIdent(a.TypeName.LongIdent).idText is var written && (written == name || written == name + "Attribute")));

    private static bool IsOverrideOf(FSharpFunctionUse function, string baseType, string method)
    {
        if (function.Member.DisplayName != method || !function.Member.IsOverrideOrExplicitInterfaceImplementation)
        {
            return false;
        }

        for (FSharpType? current = function.Member.DeclaringEntity?.Value.BaseType?.Value; current is not null; current = current.BaseType?.Value)
        {
            if (FSharpTypes.Name(current) == baseType)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The parameters of a function in order, curried or not, with their names (null for a pattern that is not a name); empty when
    /// the patterns and the types do not match one to one.
    /// </summary>
    private static List<(string? Name, FSharpType Type)> Parameters(SynBinding binding, FSharpFunctionUse function)
    {
        if (binding.headPat is not SynPat.LongIdent { argPats: SynArgPats.Pats arguments })
        {
            return [];
        }

        List<string?> names = [.. arguments.pats.SelectMany(p => ParameterNames(p))];
        List<FSharpType> types = [.. function.Member.CurriedParameterGroups.SelectMany(g => g).Select(p => p.Type)];
        return names.Count == types.Count ? [.. names.Zip(types)] : [];
    }

    private static IEnumerable<string?> ParameterNames(SynPat pattern) => pattern switch
    {
        SynPat.Paren paren => ParameterNames(paren.pat),
        SynPat.Tuple tuple => tuple.elementPats.SelectMany(p => ParameterNames(p)),
        SynPat.Typed typed => ParameterNames(typed.pat),
        SynPat.Named named => [named.ident.ident.idText],
        _ => [null],
    };
}
