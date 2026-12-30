using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using MutateNet.Core;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>
/// Finds what <c>[&lt;ExcludeFromMutationCoverage>]</c> leaves out in F#, in place or with a <c>Scope</c> and <c>Target</c>. The attribute is
/// known by its name, in any namespace.
/// </summary>
internal sealed class AttributeExclusions(FSharpSymbols symbols)
{
    private const string Name = "ExcludeFromMutationCoverage";
    private const string Form = $"[<{Name}>]";

    private readonly List<MutantExclusion> _found = [];
    private readonly List<ExclusionProblem> _problems = [];
    private readonly List<(string Scope, string Target, MutantExclusion Exclusion)> _global = [];

    /// <summary>What can be a target: its documentation ids, or the namespace for a file's part of one.</summary>
    private readonly List<(string File, Range Range, Range Name)> _definitions = [];
    private readonly List<(string File, Range Range, string Namespace)> _namespaces = [];
    private string _file = "";

    /// <summary>Reads the files of a project.</summary>
    public (IReadOnlyList<MutantExclusion> Exclusions, IReadOnlyList<ExclusionProblem> Problems) Find(IEnumerable<(string File, ParsedInput Tree)> files)
    {
        foreach ((string file, ParsedInput tree) in files)
        {
            _file = file;
            if (tree is ParsedInput.ImplFile implementation)
            {
                foreach (SynModuleOrNamespace part in implementation.Item.contents)
                {
                    Part(part);
                }
            }
        }

        foreach ((string scope, string target, MutantExclusion exclusion) in _global)
        {
            Resolve(scope, target, exclusion);
        }

        return (_found, _problems);
    }

    private void Part(SynModuleOrNamespace part)
    {
        string[] names = [.. part.longId.Select(i => i.idText)];
        if (part.kind.IsNamedModule)
        {
            Owner(part.attribs, part.range, part.longId[part.longId.Length - 1].idRange);
            names = names[..^1];
        }

        _namespaces.Add((_file, part.range, string.Join('.', names)));
        Declarations(part.decls);
    }

    private void Declarations(FSharpList<SynModuleDecl> declarations)
    {
        foreach (SynModuleDecl declaration in declarations)
        {
            switch (declaration)
            {
                case SynModuleDecl.NestedModule nested:
                    Owner(nested.moduleInfo.attributes, nested.range, NameOf(nested.moduleInfo));
                    Declarations(nested.decls);
                    break;
                case SynModuleDecl.Let let:
                    foreach (SynBinding binding in let.bindings)
                    {
                        Binding(binding);
                    }

                    break;
                case SynModuleDecl.Types types:
                    foreach (SynTypeDefn type in types.typeDefns)
                    {
                        Type(type);
                    }

                    break;
                case SynModuleDecl.Attributes attributes:
                    foreach (SynAttribute attribute in Exclusions(attributes.attributes))
                    {
                        Read(attribute, null);
                    }

                    break;
            }
        }
    }

    private void Type(SynTypeDefn type)
    {
        Owner(type.typeInfo.attributes, type.range, NameOf(type.typeInfo));
        IEnumerable<SynMemberDefn> members = type.typeRepr is SynTypeDefnRepr.ObjectModel model ? model.members.Concat(type.members) : type.members;
        foreach (SynMemberDefn member in members)
        {
            Member(member);
        }
    }

    private void Member(SynMemberDefn member)
    {
        switch (member)
        {
            case SynMemberDefn.Member method:
                Binding(method.memberDefn);
                break;
            case SynMemberDefn.GetSetMember property:
                foreach (SynBinding binding in new[] { property.memberDefnForGet, property.memberDefnForSet }.Where(b => b is not null).Select(b => b!.Value))
                {
                    Binding(binding, property.range);
                }

                break;
            case SynMemberDefn.AutoProperty property:
                Owner(property.attributes, property.range, property.ident.idRange);
                break;
            case SynMemberDefn.LetBindings lets:
                foreach (SynBinding binding in lets.bindings)
                {
                    Binding(binding);
                }

                break;
            case SynMemberDefn.Interface { members: { } implemented }:
                foreach (SynMemberDefn inner in implemented.Value)
                {
                    Member(inner);
                }

                break;
        }
    }

    private void Binding(SynBinding binding, Range? whole = null)
    {
        Range? name = binding.headPat switch
        {
            SynPat.LongIdent pattern => pattern.longDotId.LongIdent is var ids ? ids[ids.Length - 1].idRange : null,
            SynPat.Named { ident: var ident } => ident.ident.idRange,
            _ => null,
        };
        Owner(binding.attributes, whole ?? binding.RangeOfBindingWithRhs, name);
    }

    private void Owner(FSharpList<SynAttributeList> attributes, Range range, Range? name)
    {
        if (name is { } defined)
        {
            _definitions.Add((_file, range, defined));
        }

        foreach (SynAttribute attribute in Exclusions(attributes))
        {
            Read(attribute, range);
        }
    }

    private static IEnumerable<SynAttribute> Exclusions(FSharpList<SynAttributeList> attributes) => attributes
        .SelectMany(list => list.Attributes)
        .Where(a => a.TypeName.LongIdent is var ids && ids[ids.Length - 1].idText is Name or Name + "Attribute");

    // Without an owner the attribute is about the project.
    private void Read(SynAttribute attribute, Range? owner)
    {
        int line = attribute.Range.StartLine;
        var mutators = new List<string>();
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (SynExpr argument in Values(attribute.ArgExpr))
        {
            if (argument is SynExpr.App { funcExpr: SynExpr.App { isInfix: true } equality } && Bare(equality.argExpr) is SynExpr.Ident name)
            {
                if (TextOf(argument is SynExpr.App app ? app.argExpr : argument) is { } value)
                {
                    named[name.ident.idText] = value;
                }
            }
            else if (TextOf(argument) is { } mutator)
            {
                mutators.Add(mutator);
            }
            else
            {
                _problems.Add(new(_file, line, $"{Form}: write the name of a mutator as a text, such as \"arith.*\", not as another value."));
            }
        }

        var exclusion = new MutantExclusion(null, 0, 0, 0, 0, mutators, Form, _file, line) { Reason = named.GetValueOrDefault("Reason") is { Length: > 0 } reason ? reason : null };
        string? scope = named.GetValueOrDefault("Scope");
        string? target = named.GetValueOrDefault("Target");
        if (owner is { } range)
        {
            if (scope is not null || target is not null)
            {
                _problems.Add(new(_file, line, $"{Form}: Scope and Target are for [<assembly: {Name}>] only; here it covers what it stands on."));
            }

            Add(_file, range, exclusion);
        }
        else if (scope is null && target is null)
        {
            _found.Add(exclusion);
        }
        else if (GlobalSuppression.Check(Form, scope, target) is { } wrong)
        {
            _problems.Add(new(_file, line, wrong));
        }
        else
        {
            _global.Add((scope!, target!, exclusion));
        }
    }

    private static Range? NameOf(SynComponentInfo info) => info.synType is { Value: { } type } ? NameOf(type) : null;

    private static Range? NameOf(SynType type) => type switch
    {
        SynType.LongIdent name => name.longDotId.LongIdent is var ids ? ids[ids.Length - 1].idRange : null,
        SynType.App generic => NameOf(generic.typeName),
        _ => null,
    };

    private static SynExpr Bare(SynExpr expression) => expression is SynExpr.Paren paren ? Bare(paren.expr) : expression;

    private static IEnumerable<SynExpr> Values(SynExpr argument) => Bare(argument) switch
    {
        SynExpr.Tuple tuple => tuple.exprs.SelectMany(Values),
        SynExpr.ArrayOrListComputed list => Values(list.expr),
        SynExpr.ArrayOrList list => list.exprs.SelectMany(Values),
        SynExpr.Sequential both => Values(both.expr1).Concat(Values(both.expr2)),
        SynExpr.Const { constant: var constant } when constant.IsUnit => [],
        SynExpr other => [other],
    };

    private static string? TextOf(SynExpr expression) => Bare(expression) is SynExpr.Const { constant: SynConst.String text } ? text.text : null;

    private void Resolve(string scope, string target, MutantExclusion exclusion)
    {
        int before = _found.Count;
        string id = GlobalSuppression.IdOf(target);
        if (id[0] == 'N')
        {
            bool descendants = scope.Length > "namespace".Length;
            foreach ((string file, Range range, string @namespace) in _namespaces)
            {
                if (@namespace == id[2..] || (descendants && @namespace.StartsWith(id[2..] + ".", StringComparison.Ordinal)))
                {
                    Add(file, range, exclusion);
                }
            }
        }
        else
        {
            foreach ((string file, Range range, _) in _definitions.Where(d => symbols.DocumentationIds(d.Name).Contains(id)))
            {
                Add(file, range, exclusion);
            }
        }

        if (_found.Count == before)
        {
            _problems.Add(new(exclusion.DeclaredFile, exclusion.DeclaredLine, GlobalSuppression.NotFound(Form, target), IsError: false));
        }
    }

    private void Add(string file, Range range, MutantExclusion exclusion) => _found.Add(exclusion with
    {
        File = file, StartLine = range.StartLine, StartColumn = range.StartColumn + 1, EndLine = range.EndLine, EndColumn = range.EndColumn + 1,
    });
}
