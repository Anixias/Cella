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
	private readonly Dictionary<TypeParameterSymbol, MetadataLoop> _fieldTypeLoops = [];
	private readonly Dictionary<MetadataLoop, TypeParameterSymbol> _narrowings = [];
	private readonly HashSet<MetadataLoop> _writableLoops = [];
	
	private T WithNarrowings<T>(IResolvedExpressionNode condition, Func<T> resolve)
	{
		var narrowings = FindNarrowings(condition).ToList();
		var previous = narrowings.Select(narrowing => (narrowing.Loop, _narrowings.GetValueOrDefault(narrowing.Loop)))
			.ToList();
		
		foreach (var (loop, narrowed) in narrowings)
			_narrowings[loop] = narrowed;
		
		var writable = FindWritableTests(condition).Where(_writableLoops.Add).ToList();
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
			
			_writableLoops.ExceptWith(writable);
		}
	}
	
	private static IEnumerable<MetadataLoop> FindWritableTests(IResolvedExpressionNode condition) => condition switch
	{
		ResolvedMetadataExpressionNode { Kind: MetadataKind.FieldIsWritable, Loop: { } loop } => [loop],
		ResolvedBinaryOpExpressionNode { Operation: NativeImpl { Op: TokenType.OpAmpersandAmpersand } } node =>
			FindWritableTests(node.Left).Concat(FindWritableTests(node.Right)),
		_ => []
	};
	
	private static IEnumerable<(MetadataLoop Loop, TypeParameterSymbol Narrowed)> FindNarrowings(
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
		
		if (target.Type is LoopItemType { Loop: var used } &&
		    IsInLambda(used, node.Target, node.Target.SourceLocation.GetText().ToString()))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		return (intrinsic, target.Type) switch
		{
			(NativeMemberIntrinsic.TypeName, TypeInfoType info) => DescribeTypeName(node, info.Described),
			(NativeMemberIntrinsic.TypeFields or NativeMemberIntrinsic.TypeCases or NativeMemberIntrinsic.TypeArguments,
				TypeInfoType info) =>
				new ResolvedTypeOfExpressionNode(info.Described, _typePool.GetTypeOfMember(property), node),
			(NativeMemberIntrinsic.ListLength, MetadataListType list) => CountItems(node, list),
			(NativeMemberIntrinsic.ItemName, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.ItemName, NativeSymbols.UntypedString, node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.FieldType, LoopItemType info) =>
				new ResolvedTypeOfExpressionNode(info.Loop.ItemType, _typePool.GetTypeOfMember(property), node),
			(NativeMemberIntrinsic.CaseValue, LoopItemType info) => ResolveCaseValue(node, info.Loop),
			(NativeMemberIntrinsic.FieldIsWritable, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.FieldIsWritable, NativeSymbols.Bool, node)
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
	
	private IResolvedExpressionNode CountItems(IExpressionNode node, MetadataListType list)
	{
		if (list is { Kind: MetadataListKind.Fields, Described: RecordSymbol { IsUnion: true } })
			return Error(node, "Cannot list the fields of unions", CurrentTargetType);
		
		var view = ViewFields(list.Described);
		return TypePool.ContainsTypeParameters(list.Described)
			? new ResolvedMetadataExpressionNode(MetadataKind.ListLength, NativeSymbols.UIntSize, node)
			{
				Described = list.Described,
				ListKind = list.Kind,
				View = view
			}
			: new ResolvedLiteralExpressionNode(NativeSymbols.UIntSize,
				new BigInteger(_typePool.CountItems(list.Described, list.Kind, view)), node);
	}
	
	private FieldView ViewFields(TypeSymbol described)
	{
		var context = CurrentResolutionContext;
		return new(context.Modules, context.File, context.ContainingType,
			described is TypeParameterSymbol { IsSelf: true });
	}
	
	private IResolvedExpressionNode ResolveCaseValue(AccessExpressionNode node, MetadataLoop loop)
	{
		var message = loop.Described switch
		{
			EnumSymbol { HasPayload: true } payload => $"'{payload.Name}' has payloads",
			EnumSymbol => null,
			TypeParameterSymbol { IsEnum: true } => null,
			TypeParameterSymbol parameter => $"'{node.Member.Text}' requires '{parameter.Name}: enum'",
			var other => $"'{other.Name}' isn't an enum"
		};
		
		return message is null
			? new ResolvedMetadataExpressionNode(MetadataKind.CaseValue, loop.Described, node) { Loop = loop }
			: Error(node, message, CurrentTargetType, node.Member.SourceLocation);
	}
	
	private static string DescribeList(MetadataListKind kind) => kind switch
	{
		MetadataListKind.Fields => "fields",
		MetadataListKind.Cases => "cases",
		_ => "type arguments"
	};
	
	private ForHeader? ResolveFieldLoop(ForStatementNode node, IResolvedExpressionNode source)
	{
		if (source is not ResolvedTypeOfExpressionNode { Type: MetadataListType list })
			return null;
		
		if (node.BindingMode is { } mode)
			return RejectIteration(node, $"Cannot use '{mode.Text}' in loops over {DescribeList(list.Kind)}",
				mode.SourceLocation);
		
		if (list is { Kind: MetadataListKind.Fields, Described: RecordSymbol { IsUnion: true } })
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Source.SourceLocation,
				"Cannot list the fields of unions"));
		
		var loop = new MetadataLoop(list, node.Binding.Text, node.Index?.Name.Text ?? "i")
		{
			Owner = CurrentResolutionContext.ContainingFunction?.Symbol,
			View = ViewFields(list.Described)
		};
		
		if (loop.Kind != MetadataListKind.Cases)
			_fieldTypeLoops[loop.ItemType] = loop;
		
		var variable = new LocalVariableSymbol(node.Binding, _typePool.CreateLoopVariableType(loop), false)
		{
			IsLoopBinding = true
		};
		
		return new(variable, (body, label, index) =>
			new ResolvedMetadataLoopStatementNode(loop, variable, body, label, node) { Index = index });
	}
	
	private IResolvedExpressionNode? TryVisitFieldOf(CallExpressionNode node)
	{
		if (node.Target is not AccessExpressionNode { Target: VarExpressionNode variable } access ||
		    CurrentScope.Resolve(variable.Identifier.Text) is not LocalVariableSymbol
		    {
			    Type: LoopItemType info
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
		
		if (receiver.Type is PointerType { BaseType: var pointee } && IsDescribedBy(pointee, described))
			receiver = new ResolvedUnaryOpExpressionNode(receiver, new NativeImpl(TokenType.OpStar, pointee), argument);
		
		return IsDescribedBy(receiver.Type, described)
			? new ResolvedAccessExpressionNode(receiver,
				_writableLoops.Contains(info.Loop) ? info.Loop.WritableMember : info.Loop.Member,
				_narrowings.GetValueOrDefault(info.Loop, info.Loop.ItemType), node)
			: Error(node, $"Cannot convert type '{receiver.Type.Name}' to '{described.Name}'", CurrentTargetType,
				argument);
	}
	
	private bool IsDescribedBy(TypeSymbol type, TypeSymbol described) =>
		type == described || type is TypeParameterSymbol parameter &&
		_fieldTypeLoops.TryGetValue(parameter, out var loop) && loop.ItemType == described;
	
	private IResolvedExpressionNode? TryResolveMetadataTest(IsExpressionNode node, IResolvedExpressionNode value)
	{
		RecordLoopVariable(node.Value, value);
		if (value.Type is LoopItemType info)
			return IsInLambda(info.Loop, node.Value, node.Value.SourceLocation.GetText().ToString())
				? new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool)
				: ResolveAttributeTest(node, info.Loop, null);
		
		if (value.Type is TypeInfoType typeInfo)
			return ResolveAttributeTest(node, null, typeInfo.Described);
		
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
	
	private IResolvedExpressionNode ResolveAttributeTest(IsExpressionNode node, MetadataLoop? loop, TypeSymbol? owner)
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
			Described = owner,
			Tested = type
		};
		
		var pattern = new ResolvedPattern(null, [])
		{
			TestedType = type,
			TypeBinding = binding,
			AttributeLoop = loop,
			AttributeOwner = owner
		};
		
		return new ResolvedIsExpressionNode(subject, pattern, false, false, node);
	}
	
	private IResolvedExpressionNode ResolveFieldTraitTest(IsExpressionNode node, IResolvedExpressionNode value,
		MetadataLoop loop)
	{
		if (GetTestedTypeNode(node) is not { } typeNode)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var narrowed = new TypeParameterSymbol(loop.ItemType.Name, []) { IsImplicit = true };
		if ((CurrentResolutionContext with { TraitSelf = narrowed }).ResolveTrait(typeNode) is not { } trait)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var current = _narrowings.GetValueOrDefault(loop, loop.ItemType);
		_typePool.SetBounds(narrowed, [.._typePool.GetBounds(current), trait]);
		_typePool.InheritSelfConstraints(narrowed);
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
	
	private ResolvedInvalidStatementNode RejectMetadataMatch(MatchStatementNode node, IResolvedExpressionNode value)
	{
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.Value.SourceLocation,
			$"Cannot use 'match' on '{value.Type.Name}'"));
		
		return new(node);
	}
	
	private bool IsInLambda(MetadataLoop loop, ISyntaxNode node, string name)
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