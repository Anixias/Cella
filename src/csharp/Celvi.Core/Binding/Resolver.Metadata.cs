using System.Numerics;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private readonly Dictionary<TypeParameterSymbol, FieldLoop> _fieldTypeLoops = [];
	private readonly Dictionary<FieldLoop, TypeParameterSymbol> _narrowings = [];
	
	private T WithNarrowings<T>(IResolvedExpressionNode condition, Func<T> resolve)
	{
		var narrowings = FindNarrowings(condition).ToList();
		var previous = narrowings.Select(narrowing => (narrowing.Loop, _narrowings.GetValueOrDefault(narrowing.Loop)))
			.ToList();
		
		foreach (var (loop, narrowed) in narrowings)
			_narrowings[loop] = narrowed;
		
		try
		{
			return resolve();
		}
		finally
		{
			foreach (var (loop, narrowed) in previous)
			{
				if (narrowed is null)
					_narrowings.Remove(loop);
				else
					_narrowings[loop] = narrowed;
			}
		}
	}
	
	private static IEnumerable<(FieldLoop Loop, TypeParameterSymbol Narrowed)> FindNarrowings(
		IResolvedExpressionNode condition) => condition switch
	{
		ResolvedIsExpressionNode { Pattern: { TraitLoop: { } loop, NarrowedType: { } narrowed } } => [(loop, narrowed)],
		ResolvedBinaryOpExpressionNode { Operation: NativeImpl { Op: TokenType.OpAmpersandAmpersand } } node =>
			FindNarrowings(node.Left).Concat(FindNarrowings(node.Right)),
		_ => []
	};
	
	public IResolvedExpressionNode Visit(TypeOfExpressionNode node)
	{
		var described = CurrentResolutionContext.ResolveType(node.Target);
		return IsInvalid(described)
			? new ResolvedInvalidExpressionNode(node, CurrentTargetType)
			: new ResolvedTypeOfExpressionNode(described, _typePool.GetTypeInfoType(described), node);
	}
	
	private IResolvedExpressionNode ResolveMetadataMember(AccessExpressionNode node, IResolvedExpressionNode target)
	{
		var name = node.Member.Text;
		if (_typePool.ResolveMember(target.Type, name) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: var intrinsic }
		    } property)
			return Error(node, DescribeMissingMember(target.Type, name), CurrentTargetType, node.Member.SourceLocation);
		
		RecordName?.Invoke(node.Member, property);
		RecordLoopVariable(node.Target, target);
		
		if (target.Type is FieldInfoType { Loop: var used } &&
		    IsInLambda(used, node.Target, node.Target.SourceLocation.GetText().ToString()))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		return (intrinsic, target.Type) switch
		{
			(NativeMemberIntrinsic.TypeName, TypeInfoType info) => DescribeTypeName(node, info.Described),
			(NativeMemberIntrinsic.TypeFields, TypeInfoType info) =>
				new ResolvedTypeOfExpressionNode(info.Described, _typePool.GetTypeOfMember(property), node),
			(NativeMemberIntrinsic.FieldCount, FieldListType list) => CountFields(node, list.Described),
			(NativeMemberIntrinsic.FieldName, FieldInfoType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.FieldName, NativeSymbols.UntypedString, node)
				{
					Loop = info.Loop
				},
			_ => Error(node, "Cannot use methods as values", CurrentTargetType, node.Member.SourceLocation)
		};
	}
	
	private IResolvedExpressionNode DescribeTypeName(IExpressionNode node, TypeSymbol described) =>
		TypePool.ContainsTypeParameters(described)
			? new ResolvedMetadataExpressionNode(MetadataKind.TypeName, NativeSymbols.UntypedString, node)
			{
				Described = described
			}
			: new ResolvedLiteralExpressionNode(NativeSymbols.UntypedString, described.Name, node);
	
	private IResolvedExpressionNode CountFields(IExpressionNode node, TypeSymbol described)
	{
		if (described is RecordSymbol { IsUnion: true })
			return Error(node, "Cannot list the fields of unions", CurrentTargetType);
		
		return TypePool.ContainsTypeParameters(described)
			? new ResolvedMetadataExpressionNode(MetadataKind.FieldCount, NativeSymbols.UIntSize, node)
			{
				Described = described
			}
			: new ResolvedLiteralExpressionNode(NativeSymbols.UIntSize,
				new BigInteger(_typePool.GetRecordFields(described).Count()),
				node);
	}
	
	private ForHeader? ResolveFieldLoop(ForStatementNode node, IResolvedExpressionNode source)
	{
		if (source is not ResolvedTypeOfExpressionNode { Type: FieldListType list })
			return null;
		
		if (node.BindingMode is { } mode)
			return RejectIteration(node, $"Cannot use '{mode.Text}' in loops over fields", mode.SourceLocation);
		
		if (list.Described is RecordSymbol { IsUnion: true })
			return RejectIteration(node, "Cannot list the fields of unions", node.Source.SourceLocation);
		
		if (!TypePool.ContainsTypeParameters(list.Described) &&
		    _typePool.GetRecordFields(list.Described)
				    .FirstOrDefault(field => !CanAccess(list.Described, field.Visibility))
			    is { } hidden)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Source.SourceLocation,
				$"Cannot list the fields of '{list.Described.Name}'")
			{
				Hints = [DescribeHiddenField(hidden)]
			});
		
		if (list.Described is TypeParameterSymbol { IsSelf: false } parameter &&
		    FindGenericCaller(CurrentResolutionContext) is { } caller && caller.TypeParameters.Contains(parameter))
			AddFieldListRequirement(caller, new(parameter, node.Source.SourceLocation));
		
		var loop = new FieldLoop(list.Described, node.Binding.Text, node.Index?.Name.Text ?? "i")
		{
			Owner = CurrentResolutionContext.ContainingFunction?.Symbol
		};
		
		_fieldTypeLoops[loop.FieldType] = loop;
		var variable = new LocalVariableSymbol(node.Binding, _typePool.CreateFieldInfoType(loop), false)
		{
			IsLoopBinding = true
		};
		
		return new(variable, (body, label, index) =>
			new ResolvedFieldLoopStatementNode(loop, variable, body, label, node) { Index = index });
	}
	
	private IResolvedExpressionNode? TryVisitFieldOf(CallExpressionNode node)
	{
		if (node.Target is not AccessExpressionNode { Target: VarExpressionNode variable } access ||
		    CurrentScope.Resolve(variable.Identifier.Text) is not LocalVariableSymbol
		    {
			    Type: FieldInfoType info
		    } local ||
		    _typePool.ResolveMember(info, access.Member.Text) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: NativeMemberIntrinsic.FieldOf }
		    })
			return null;
		
		MarkUsed(local);
		RecordName?.Invoke(variable.Identifier, local);
		if (IsInLambda(info.Loop, variable, local.Name))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (node.Arguments is not [var argument])
			return Error(node, $"'{access.Member.Text}' takes one value", CurrentTargetType,
				access.Member.SourceLocation);
		
		var described = info.Loop.Described;
		var receiver = AsPlace(VisitNode(argument, null));
		if (IsInvalid(receiver))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (receiver.Type is PointerType { BaseType: var pointee } && pointee == described)
			receiver = new ResolvedUnaryOpExpressionNode(receiver, new NativeImpl(TokenType.OpStar, pointee), argument);
		
		return receiver.Type == described
			? new ResolvedAccessExpressionNode(receiver, info.Loop.Member,
				_narrowings.GetValueOrDefault(info.Loop, info.Loop.FieldType), node)
			: Error(node, $"Cannot convert type '{receiver.Type.Name}' to '{described.Name}'", CurrentTargetType,
				argument);
	}
	
	private IResolvedExpressionNode? TryResolveMetadataTest(IsExpressionNode node, IResolvedExpressionNode value)
	{
		RecordLoopVariable(node.Value, value);
		if (value.Type is FieldInfoType info)
			return IsInLambda(info.Loop, node.Value, node.Value.SourceLocation.GetText().ToString())
				? new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool)
				: ResolveAttributeTest(node, info.Loop);
		
		return value.Type is TypeParameterSymbol parameter && _fieldTypeLoops.TryGetValue(parameter, out var loop)
			? ResolveFieldTraitTest(node, value, loop)
			: null;
	}
	
	private ITypeNode? GetTestedTypeNode(IsExpressionNode node)
	{
		var pattern = node.Pattern;
		if (pattern.Kind is not (PatternKind.Case or PatternKind.Type) || pattern.HasParentheses)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, pattern.SourceLocation, "Expected a type"));
			return null;
		}
		
		return pattern.Type ?? (pattern.TypePath.IsEmpty
			? new IdentifierTypeNode(pattern.CaseName)
			: new QualifiedTypeNode(pattern.SourceLocation, [..pattern.TypePath, pattern.CaseName]));
	}
	
	private IResolvedExpressionNode ResolveAttributeTest(IsExpressionNode node, FieldLoop loop)
	{
		if (GetTestedTypeNode(node) is not { } typeNode)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var type = CurrentResolutionContext.ResolveType(typeNode);
		if (IsInvalid(type))
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var trailing = node.Pattern.Binding;
		if (trailing?.Mode is { } mode)
			Diagnostics.Add(new(DiagnosticSeverity.Error, mode.SourceLocation, mode.Type == TokenType.OpAt
				? "Cannot change attributes"
				: $"Cannot use '{mode.Text}' after a type"));
		
		var binding = trailing?.CaseName is { IsDiscard: false } token
			? new LocalVariableSymbol(token, _typePool.GetPointerType(type, true), false)
			{
				IsPatternBinding = true,
				IsAlias = true
			}
			: null;
		
		var subject = new ResolvedMetadataExpressionNode(MetadataKind.AttributeTest, NativeSymbols.Bool, node.Value)
		{
			Loop = loop,
			Tested = type
		};
		
		var pattern = new ResolvedPattern(null, []) { TestedType = type, TypeBinding = binding, AttributeLoop = loop };
		return new ResolvedIsExpressionNode(subject, pattern, false, false, node);
	}
	
	private IResolvedExpressionNode ResolveFieldTraitTest(IsExpressionNode node, IResolvedExpressionNode value,
		FieldLoop loop)
	{
		if (GetTestedTypeNode(node) is not { } typeNode)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var narrowed = new TypeParameterSymbol(loop.FieldType.Name, []) { IsImplicit = true };
		if ((CurrentResolutionContext with { TraitSelf = narrowed }).ResolveTrait(typeNode) is not { } trait)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var current = _narrowings.GetValueOrDefault(loop, loop.FieldType);
		_typePool.SetBounds(narrowed, [.._typePool.GetBounds(current), trait]);
		loop.Narrowed.Add(narrowed);
		_fieldTypeLoops[narrowed] = loop;
		
		var trailing = node.Pattern.Binding;
		var isMut = trailing?.Mode?.Type == TokenType.OpAt && IsWritableSource(value);
		if (trailing?.Mode is { Type: not TokenType.OpAt } mode)
			Diagnostics.Add(
				new(DiagnosticSeverity.Error, mode.SourceLocation, $"Cannot use '{mode.Text}' after a type"));
		
		var binding = trailing?.CaseName is { IsDiscard: false } token
			? trailing.Mode?.Type == TokenType.OpAt
				? new LocalVariableSymbol(token, _typePool.GetPointerType(narrowed, !isMut), false)
				{
					IsPatternBinding = true,
					IsPointerBinding = true
				}
				: new LocalVariableSymbol(token, _typePool.GetPointerType(narrowed, true), false)
				{
					IsPatternBinding = true,
					IsAlias = true
				}
			: null;
		
		var pattern = new ResolvedPattern(null, [])
		{
			TestedType = trait,
			TypeBinding = binding,
			TraitLoop = loop,
			NarrowedType = narrowed
		};
		
		return new ResolvedIsExpressionNode(value, pattern, isMut, false, node);
	}
	
	private static string DescribeHiddenField(FieldSymbol field) =>
		$"'{field.Name}' is private to its {DiagnosticReporter.DescribeScope(field.Visibility, true)}";
	
	private sealed record FieldListRequirement(TypeParameterSymbol Parameter, SourceLocation Location);
	
	private readonly Dictionary<FunctionSymbol, List<FieldListRequirement>> _fieldListRequirements = [];
	
	private bool AddFieldListRequirement(FunctionSymbol owner, FieldListRequirement requirement)
	{
		var requirements = _fieldListRequirements.GetOrAdd(owner);
		if (requirements.Any(existing => existing.Parameter == requirement.Parameter))
			return false;
		
		requirements.Add(requirement);
		Journal(() => requirements.Remove(requirement));
		return true;
	}
	
	public void ReportFieldListInstances()
	{
		bool changed;
		do
		{
			changed = false;
			foreach (var use in _genericUses)
			{
				foreach (var requirement in _fieldListRequirements.GetValueOrDefault(use.Callee) ?? [])
				{
					if (FindFieldListArgument(use, requirement) is TypeParameterSymbol { IsSelf: false } parameter &&
					    use.Caller?.TypeParameters.Contains(parameter) == true)
						changed |= AddFieldListRequirement(use.Caller, requirement with { Parameter = parameter });
				}
			}
		} while (changed);
		
		var reported = new HashSet<SourceLocation>();
		foreach (var use in _genericUses)
		{
			foreach (var requirement in _fieldListRequirements.GetValueOrDefault(use.Callee) ?? [])
			{
				if (FindFieldListArgument(use, requirement) is not { } argument || argument is TypeParameterSymbol ||
				    _typePool.GetRecordFields(argument).FirstOrDefault(static field =>
					    field.Visibility == Visibility.Private) is not { } hidden ||
				    !reported.Add(use.Location))
					continue;
				
				using var frame = Own(use.ErrorOwner);
				Diagnostics.Add(new(DiagnosticSeverity.Error, use.Location,
					$"Cannot list the fields of '{argument.Name}'")
				{
					Hints = [DescribeHiddenField(hidden), DescribeUse(use.Location, requirement.Location)]
				});
			}
		}
	}
	
	private static TypeSymbol? FindFieldListArgument(GenericUse use, FieldListRequirement requirement)
	{
		var index = use.Callee.TypeParameters.IndexOf(requirement.Parameter);
		return index >= 0 && index < use.TypeArguments.Length ? use.TypeArguments[index] : null;
	}
	
	private ResolvedInvalidStatementNode RejectMetadataMatch(MatchStatementNode node, IResolvedExpressionNode value)
	{
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.Value.SourceLocation,
			$"Cannot use 'match' on '{value.Type.Name}'"));
		
		return new(node);
	}
	
	private bool IsInLambda(FieldLoop loop, ISyntaxNode node, string name)
	{
		if (CurrentResolutionContext.ContainingFunction?.Symbol == loop.Owner)
			return false;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, $"Cannot use '{name}' in lambdas"));
		return true;
	}
	
	private bool DependsOnField(TypeSymbol type) =>
		TypePool.IsMetadataType(type) || _fieldTypeLoops.Keys.Any(parameter => Mentions(type, parameter));
	
	private void RecordLoopVariable(IExpressionNode syntax, IResolvedExpressionNode value)
	{
		if (syntax is VarExpressionNode variable && value is ResolvedVarExpressionNode
		    {
			    Symbol: LocalVariableSymbol local
		    })
			RecordName?.Invoke(variable.Identifier, local);
	}
}