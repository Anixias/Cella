using System.Diagnostics.CodeAnalysis;
using Celvi.Core.Collections;
using System.Numerics;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	[return: NotNullIfNotNull(nameof(source))]
	private IResolvedExpressionNode? ApplyImplicitConversion(IResolvedExpressionNode? source, TypeSymbol target)
	{
		if (source is null)
			return null;
		
		RecordAddressUse(source, target);
		if (source.Type == target)
			return source;
		
		if (IsInvalid(source) || IsInvalid(target))
			return new ResolvedConversionExpressionNode(source, new IdentityConversion(target), source.Syntax);
		
		if (target is FStrType fstr && AsPlace(source).Type == NativeSymbols.Str)
			return CreateTextTemplate(AsPlace(source), fstr);
		
		if (IsDynTarget(target) && ConvertToDyn(source, target) is { } dynValue)
			return dynValue;
		
		if (AsPlace(source) is var place && place != source)
			return ApplyImplicitConversion(place, target);
		
		if (_conversionTable.FindImplicit(source.Type, target) is { } conversion)
			return new ResolvedConversionExpressionNode(source, conversion, source.Syntax);
		
		if (FindUserConversion(source, target) is { } userConversion)
			return ApplyUserConversion(source, userConversion);
		
		if (IsStored(source) && IsWritablePlace(source) && FindLendingConversion(source, target) is { } lending)
			return ApplyUserConversion(new ResolvedMutArgumentExpressionNode(MakeWritable(source),
				_typePool.GetPointerType(source.Type), source.Syntax), lending);
		
		if (IsDynTarget(target) && ConvertToDyn(source, target) is { } erased)
			return erased;
		
		if (source is ResolvedMatchExpressionNode { Type: UntypedType } match)
			return ResolveMatchOnce(match, target, true, () => CoerceMatch(match, target));
		
		if (source is ResolvedFunctionGroupExpressionNode group)
			return ReportFunctionMismatch(group, target);
		
		if (source.Type is ClosureType && target is FunctionType)
			return Retain(source, Error(source.Syntax, $"Cannot convert a lambda with captures to '{target.Name}'",
				target));
		
		if (HoldsDistinctClosures([source.Type, target]))
			return Retain(source, Error(source.Syntax, "Cannot convert between different lambdas", target));
		
		if (TypePool.ContainsInvalid(source.Type) || TypePool.ContainsInvalid(target))
			return new ResolvedInvalidExpressionNode(source.Syntax, target);
		
		if (source is ResolvedLiteralExpressionNode { Type: UntypedIntegerType untyped, Value: BigInteger value } &&
		    target is IntegerType { IsSigned: var isSigned } && !(untyped.IsUnsigned && isSigned))
			return Retain(source, Error(source.Syntax, value == _integerBound
				? IntegerTooLarge
				: $"'{value}' doesn't fit in '{target.Name}'", target));
		
		if (DescribeLiteralMismatch(source, target) is { } literalMismatch)
			return Retain(source, Error(source.Syntax, literalMismatch, target));
		
		var from = DiagnosticReporter.DescribeType(source.Type);
		return Retain(source, Error(source.Syntax, new Diagnostic(DiagnosticSeverity.Error,
			source.Syntax.SourceLocation,
			$"Cannot convert type '{from}' to '{DiagnosticReporter.DescribeType(target)}'")
		{
			Fixes = FitsByAddress(source, target)
				? [DiagnosticFix.Insert("Add '@'", source.Syntax.SourceLocation, "@")]
				: []
		}, target));
	}
	
	private bool FitsByAddress(IResolvedExpressionNode source, TypeSymbol target)
	{
		if (target is not PointerType pointer || !CanTakeAddress(source, pointer.IsReadOnly))
			return false;
		
		var address = _typePool.GetPointerType(source.Type, pointer.IsReadOnly);
		return address == target || CanConvertToDyn(address, target) || CouldBecome(source, pointer.BaseType) ||
		       CouldStillBecome(source, pointer.BaseType) ||
		       source.Syntax is ArrayExpressionNode array && CanResolveAs(array, pointer.BaseType);
	}
	
	private bool CanTakeAddress(IResolvedExpressionNode place, bool isReadOnly) => HasAddress(place)
		? isReadOnly || IsWritablePlace(place)
		: isReadOnly && IsSimpleTemporary(place);
	
	private static bool IsSimpleTemporary(IResolvedExpressionNode value) =>
		!IsInvalid(value) && value is not ResolvedCaseNameExpressionNode && IsTemporary(value) &&
		value.Syntax is LiteralExpressionNode or ArrayExpressionNode or CallExpressionNode or AccessExpressionNode
			or IndexerExpressionNode or VarExpressionNode;
	
	private DiagnosticFix? AddAddresses(IResolvedExpressionNode[] args, IEnumerable<ICallable> candidates,
		Func<IResolvedExpressionNode[], bool> succeeds)
	{
		foreach (var candidate in candidates)
		{
			var missing = Enumerable.Range(0, Math.Min(args.Length, candidate.ParameterTypes.Length))
				.Where(i => candidate.ParameterTypes[i] is PointerType pointer && args[i].Type is not PointerType &&
				            CanTakeAddress(args[i], pointer.IsReadOnly))
				.ToHashSet();
			
			if (missing.Count > 0 && succeeds([
				    ..args.Select((arg, i) => missing.Contains(i) ? TakeAddress(arg, arg.Syntax) : arg)
			    ]))
				return new("Add '@'",
					missing.Order().Select(i => new TextEdit(args[i].Syntax.SourceLocation.Start, "@")).ToArray());
		}
		
		return null;
	}
	
	private IntegerType? SmallestFittingType(BigInteger value)
	{
		if (value >= int.MinValue && value <= int.MaxValue)
			return NativeSymbols.Int32;
		
		if (value >= long.MinValue && value <= long.MaxValue)
			return NativeSymbols.Int64;
		
		if (value >= Int128.MinValue && value <= Int128.MaxValue)
			return NativeSymbols.Int128;
		
		return null;
	}
	
	private static bool IsMixedSignComparison(TokenType op, TypeSymbol left, TypeSymbol right) =>
		op is TokenType.OpLess or TokenType.OpLessEqual or TokenType.OpGreater or TokenType.OpGreaterEqual
			or TokenType.OpEqualEqual or TokenType.OpBangEqual &&
		left is IntegerType { IsSigned: var leftSigned } && right is IntegerType { IsSigned: var rightSigned } &&
		leftSigned != rightSigned;
	
	private static bool IsShiftOrRotate(TokenType op) => op is TokenType.OpLessLess or TokenType.OpLessLessEqual
		or TokenType.OpGreaterGreater or TokenType.OpGreaterGreaterEqual or TokenType.OpLessLessLess
		or TokenType.OpLessLessLessEqual or TokenType.OpGreaterGreaterGreater or TokenType.OpGreaterGreaterGreaterEqual;
	
	private Diagnostic? FindShiftRangeError(TokenType op, TypeSymbol valueType, IResolvedExpressionNode amount)
	{
		var isShift = op is TokenType.OpLessLess or TokenType.OpLessLessEqual or TokenType.OpGreaterGreater
			or TokenType.OpGreaterGreaterEqual;
		
		if (!isShift || _evaluator.Evaluate(amount) is not IntegerConstant { Value: var value })
			return null;
		
		var bits = CountBits(valueType);
		if (value >= 0 && value < bits)
			return null;
		
		return new Diagnostic(DiagnosticSeverity.Error, amount.Syntax.SourceLocation,
			$"Shift amount {value} is out of range for '{valueType.Name}'")
		{
			Hints = [$"'{valueType.Name}' has {bits} bits"]
		};
	}
	
	private (IntegerType Signed, IntegerType Unsigned)? FindLossyMixedSign(TypeSymbol left, TypeSymbol right)
	{
		if (left is not IntegerType a || right is not IntegerType b || a.IsSigned == b.IsSigned)
			return null;
		
		var (signedType, unsignedType) = a.IsSigned ? (a, b) : (b, a);
		return _conversionTable.FindImplicit(unsignedType, signedType) is null ? (signedType, unsignedType) : null;
	}
	
	private IntegerType? FindMixedSignType(IntegerType signedType, IntegerType unsignedType)
	{
		if (signedType.Kind == PrimitiveTypeKind.IntSize || unsignedType.Kind == PrimitiveTypeKind.UIntSize)
			return null;
		
		var bits = Math.Max(CountBits(signedType), CountBits(unsignedType) + 1);
		return NativeSymbols.PureIntegerTypes.FirstOrDefault(type =>
			type.IsSigned && type.Kind != PrimitiveTypeKind.IntSize && CountBits(type) >= bits);
	}
	
	private TypeSymbol? UnifyTypes(IList<IResolvedExpressionNode> values)
	{
		if (values.Count == 0)
			return NativeSymbols.Never;
		
		// Materialize untyped integer values left to right
		for (var i = 0; i < values.Count - 1; i++)
		{
			values[i] = MaterializeWithPeer(values[i], values[i + 1].Type);
			values[i + 1] = MaterializeWithPeer(values[i + 1], values[i].Type);
		}
		
		// Propagate materialized values back right to left
		for (var i = values.Count - 1; i > 0; i--)
		{
			values[i] = MaterializeWithPeer(values[i], values[i - 1].Type);
			values[i - 1] = MaterializeWithPeer(values[i - 1], values[i].Type);
		}
		
		for (var i = 0; i < values.Count; i++)
			values[i] = MaterializeAsDefault(values[i]);
		
		TypeSymbol? commonType = values[0].Type;
		for (var i = 1; i < values.Count && commonType is not null; i++)
			commonType = FindCommonType(commonType, values[i].Type);
		
		return commonType;
	}
	
	private TypeSymbol? FindCommonType(TypeSymbol a, TypeSymbol b)
	{
		if (a == b || b is NeverType)
			return a;
		
		if (a is NeverType)
			return b;
		
		if (AnyInvalid(a, b))
			return NativeSymbols.Invalid;
		
		if (a is FunctionType { Shared: { } shared } && b is FunctionType { Shared: { } other } && shared == other)
			return shared;
		
		if (_conversionTable.FindImplicit(a, b) is not null)
			return b;
		
		if (_conversionTable.FindImplicit(b, a) is not null)
			return a;
		
		return null;
	}
	
	[return: NotNullIfNotNull(nameof(node))]
	private IResolvedExpressionNode? CoerceToType(IResolvedExpressionNode? node, TypeSymbol target)
	{
		if (node?.Type is NeverType)
			return MaterializeExpression(node, target);
		
		if (node?.Type is UntypedType)
			node = MaterializeExpression(node, target);
		
		return ApplyImplicitConversion(node, target);
	}
	
	private static IResolvedExpressionNode AsPlace(IResolvedExpressionNode node) =>
		node is ResolvedFunctionCallExpressionNode { PlaceOperator: not null, Type: PointerType }
			? ReadThrough(node)
			: node;
	
	private static ResolvedUnaryOpExpressionNode ReadThrough(IResolvedExpressionNode pointer) =>
		new(pointer, new NativeImpl(TokenType.OpStar, ((PointerType)pointer.Type).BaseType), pointer.Syntax);
	
	private ResolvedImplicitAddressExpressionNode TakeImplicitAddress(IResolvedExpressionNode place) =>
		new(place, _typePool.GetPointerType(place.Type, true), place.Syntax);
	
	private IResolvedExpressionNode ApplyArgumentConversion(IResolvedExpressionNode arg, FunctionConversion conversion)
	{
		if (arg is not ResolvedMutArgumentExpressionNode && conversion.Function.Symbol.Kind != FunctionKind.Free &&
		    conversion.Function.Signature.GetMode(0) == ParameterMode.Mut && IsStored(arg) && IsWritablePlace(arg))
			arg = new ResolvedMutArgumentExpressionNode(MakeWritable(arg), _typePool.GetPointerType(arg.Type),
				arg.Syntax);
		
		return ApplyUserConversion(arg, conversion);
	}
	
	private FunctionConversion? FindUserConversion(IResolvedExpressionNode source, TypeSymbol target,
		bool isExplicit = false)
	{
		var (value, use) = source switch
		{
			ResolvedMutArgumentExpressionNode argument => (AsPlace(argument.Place), ParameterMode.Mut),
			ResolvedOwnExpressionNode owned => (AsPlace(owned.Value), ParameterMode.Value),
			_ => (AsPlace(source), ParameterMode.Value)
		};
		
		return IsInvalid(value)
			? null
			: FindUserConversion(value.Type, value as ResolvedLiteralExpressionNode, use, target, isExplicit);
	}
	
	private FunctionConversion? FindUserConversion(TypeSymbol type, ResolvedLiteralExpressionNode? literal,
		ParameterMode use, TypeSymbol target, bool isExplicit = false)
	{
		if (IsInvalid(type) || IsInvalid(target))
			return null;
		
		var outward = FindOutwardConversions(type, use, target, isExplicit);
		var inward = use == ParameterMode.Mut ? [] : GetInwardConversions(target);
		if (outward.Count == 0 && inward.Count == 0)
			return null;
		
		List<(FunctionInfo Info, int Cost)> candidates =
		[
			..outward.Select(static info => (Info: info, Cost: 0)),
			..inward
				.Where(static info => info.Signature.GetMode(0) != ParameterMode.Mut)
				.Select(info => InferConversion(info, type, literal))
				.OfType<FunctionInfo>()
				.Select(info => (Info: info,
					Cost: MatchConversionSource(type, literal, info)))
				.Where(static candidate => candidate.Cost < int.MaxValue)
		];
		
		if (candidates.Count == 0)
			return null;
		
		var cheapest = candidates.Min(static candidate => candidate.Cost);
		var best = candidates.Where(candidate => candidate.Cost == cheapest).ToList();
		return new FunctionConversion(best[0].Info, isExplicit ? ConversionKind.Explicit : ConversionKind.Implicit,
			UserConversionCost + cheapest)
		{
			IsAmbiguous = best.Count > 1
		};
	}
	
	private TypeSymbol ToConversionSource(FunctionInfo info, TypeSymbol type) =>
		type is PointerType { IsReadOnly: false } pointer &&
		info.Signature.GetDeclaredType(0) is PointerType { IsReadOnly: true }
			? _typePool.GetPointerType(pointer.BaseType, true)
			: type;
	
	private int MatchConversionSource(TypeSymbol type, ResolvedLiteralExpressionNode? literal, FunctionInfo info)
	{
		var parameter = info.Signature.ParameterTypes[0];
		if (type == parameter)
			return 0;
		
		if (ToConversionSource(info, type) == parameter)
			return 1;
		
		return type is UntypedType untyped && (literal is null || LiteralFits(literal, parameter))
			? untyped.MaterializationCost(parameter, MaterializationMode.Overload)
			: int.MaxValue;
	}
	
	private List<FunctionInfo> FindOutwardConversions(TypeSymbol type, ParameterMode use, TypeSymbol target,
		bool isExplicit) => FindOutwardConversions(type, use, isExplicit,
		result => result == target);
	
	private List<FunctionInfo> FindOutwardConversions(TypeSymbol type, ParameterMode use, bool isExplicit,
		Func<TypeSymbol, bool> produces)
	{
		if (type is UntypedType)
			return [];
		
		IReadOnlyList<MethodSymbol> declared = isExplicit
			? [..GetMethods(type, "as"), ..GetMethods(type, "new")]
			: GetMethods(type, "as");
		
		if (declared.Count == 0)
			return [];
		
		var matching = declared
			.Where(method => method.Function is { IsConversion: true, Kind: FunctionKind.Method } &&
			                 CanAccess(type, method.Function))
			.Select(method => GetFunctionInfo(method, type))
			.Where(info => info.Signature.ParameterTypes.Length == 1 && produces(info.Signature.ReturnType))
			.ToList();
		
		ParameterMode[] modes = use == ParameterMode.Mut
			? [ParameterMode.Mut]
			: [ParameterMode.Value, ParameterMode.Imm];
		
		return modes
			.Select(mode => matching.Where(info => info.Signature.GetMode(0) == mode).ToList())
			.FirstOrDefault(static infos => infos.Count > 0) ?? [];
	}
	
	private IEnumerable<ArrayType> FindConvertibleArrays(TypeSymbol target, BigInteger length)
	{
		var conversions = _typePool.MemberBlocks
			.Where(block => block.Target is ArrayType && IsActive(block.Impl))
			.SelectMany(static block => block.Impl.Functions.Select(method => (block.Impl, Method: method)))
			.Where(static entry => entry.Method is
				{ Name: "as", Function: { IsConversion: true, Kind: FunctionKind.Method } });
		
		foreach (var (impl, method) in conversions)
		{
			var signature = _signatures.GetFunctionInfo(method.Function).Signature;
			var variables = new OrderedSet<TypeParameterSymbol>(impl.TypeParameters);
			var bindings = new Dictionary<TypeParameterSymbol, TypeSymbol>();
			if (_typePool.TryUnify(signature.ReturnType, target, variables, bindings) &&
			    _typePool.Substitute(signature.GetDeclaredType(0), bindings) is ArrayType source &&
			    (source.LengthParameter is not null || source.Length == length) &&
			    !TypePool.FindTypeParameters(source.ElementType).Intersect(variables).Any() &&
			    _typePool.GetArrayType(source.ElementType, length) is var array &&
			    (FindOutwardConversions(array, ParameterMode.Value, target, false).Count > 0 ||
			     FindWritableViews(array, target).Any()))
				yield return array;
		}
	}
	
	private IReadOnlyList<FunctionInfo> GetInwardConversions(TypeSymbol target)
	{
		if (target is UntypedType or NamedTypeSymbol { IsGenericDefinition: true } ||
		    GetMethods(target, "as") is not { Count: > 0 } declared)
			return [];
		
		return
		[
			..declared
				.Where(method => method.Function is { IsConversion: true, Kind: FunctionKind.Free } &&
				                 CanAccess(target, method.Function))
				.Select(method => GetFunctionInfo(method, target))
				.Where(info => info.Signature.ParameterTypes.Length == 1 && info.Signature.ReturnType == target)
		];
	}
	
	private ResolutionSet ResolveConstruction(ICallable[] candidates, IResolvedExpressionNode[] args,
		TypeSymbol? target)
	{
		var construction = candidates
			.Where(static candidate => candidate is not ConversionCallable { Info.Symbol.Kind: FunctionKind.Free })
			.ToArray();
		
		if (construction.Length < candidates.Length)
		{
			var constructed = ResolveCallable(construction, args, MaterializationMode.Overload, target);
			if (constructed.IsAmbiguous || constructed.HasResult && constructed[0].Callable is not ConversionCallable)
				return constructed;
		}
		
		return ResolveCallable(candidates, args, MaterializationMode.Overload, target);
	}
	
	private ConversionCallable[] FindConversionCallables(IReadOnlyList<IResolvedExpressionNode> args,
		TypeSymbol target)
	{
		if (args is not [var arg] || IsInvalid(arg) || IsInvalid(target))
			return [];
		
		if (target is NamedTypeSymbol { IsGenericDefinition: true } definition)
			return arg is ResolvedMutArgumentExpressionNode
				? []
				:
				[
					..FindOutwardConversions(AsPlace(arg is ResolvedOwnExpressionNode own ? own.Value : arg).Type,
							ParameterMode.Value, true,
							result => result != definition && result.OriginalDefinition == definition)
						.Select(static info => new ConversionCallable(info, info.Signature.ReturnType))
				];
		
		if (arg is ResolvedMutArgumentExpressionNode argument)
			return
			[
				..GetInwardConversions(target)
					.Where(static info => info.Signature.GetMode(0) == ParameterMode.Mut)
					.Select(info => InferConversion(info, AsPlace(argument.Place).Type, null))
					.OfType<FunctionInfo>()
					.Concat(FindWritableViews(AsPlace(argument.Place).Type, target))
					.Select(info => new ConversionCallable(info, target))
			];
		
		var value = AsPlace(arg is ResolvedOwnExpressionNode owned ? owned.Value : arg);
		
		return
		[
			..FindOutwardConversions(value.Type, ParameterMode.Value, target, true)
				.Concat(GetInwardConversions(target)
					.Select(info => InferConversion(info, value.Type, value as ResolvedLiteralExpressionNode))
					.OfType<FunctionInfo>())
				.Select(info => new ConversionCallable(info, target))
		];
	}
	
	private IResolvedExpressionNode ApplyUserConversion(IResolvedExpressionNode source, FunctionConversion conversion,
		IExpressionNode? syntax = null)
	{
		if (!conversion.IsAmbiguous)
			return CallConversion(conversion.Function, source, syntax ?? source.Syntax);
		
		var from = AsPlace(source is ResolvedMutArgumentExpressionNode argument ? argument.Place : source).Type;
		return Error(syntax ?? source.Syntax, $"Conversion from '{from.Name}' to '{conversion.To.Name}' is ambiguous",
			conversion.To);
	}
	
	private static bool PassesOwnParameter(IResolvedExpressionNode source, FunctionInfo info) => source switch
	{
		ResolvedOwnExpressionNode owned => PassesOwnParameter(owned.Value, info),
		ResolvedMutArgumentExpressionNode argument => PassesOwnParameter(argument.Place, info),
		ResolvedVarExpressionNode { Symbol: ParameterSymbol parameter } => info.Symbol.Parameters.Contains(parameter),
		_ => false
	};
	
	private IResolvedExpressionNode CallConversion(FunctionInfo info, IResolvedExpressionNode source,
		IExpressionNode syntax)
	{
		if (CurrentResolutionContext.ContainingFunction?.Symbol == info.Symbol && PassesOwnParameter(source, info))
			Diagnostics.Add(new(DiagnosticSeverity.Warning, syntax.SourceLocation,
				$"Conversion '{info.Symbol.DeclaredName}' calls itself") { Lint = Lints.SelfConversion });
		
		TrackFunctionUse(info, syntax);
		if (info.Symbol.Kind == FunctionKind.Free)
		{
			var value = source switch
			{
				{ Type: UntypedType } => MaterializeExpression(source, info.Signature.ParameterTypes[0]),
				ResolvedMutArgumentExpressionNode argument =>
					ApplyMutArgument(argument, info.Signature.ParameterTypes[0]),
				ResolvedOwnExpressionNode => source,
				{ Type: PointerType } => ApplyImplicitConversion(source, info.Signature.ParameterTypes[0]),
				_ => AsPlace(source)
			};
			
			return new ResolvedFunctionCallExpressionNode(info, [value], syntax) { IsConversion = true };
		}
		
		var receiver = source switch
		{
			ResolvedMutArgumentExpressionNode argument => AsPlace(argument.Place),
			ResolvedOwnExpressionNode => source,
			_ => AsPlace(source)
		};
		
		var call = new ResolvedFunctionCallExpressionNode(info, [CreateReceiver(receiver, info)], syntax)
		{
			IsConversion = true
		};
		
		return call;
	}
}