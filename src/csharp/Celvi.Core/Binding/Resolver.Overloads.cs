using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private ResolutionSet ResolveCallable(IEnumerable<ICallable> candidates,
		IReadOnlyList<IResolvedExpressionNode> args, MaterializationMode mode, TypeSymbol? target = null)
	{
		var options = new List<CallableResolution>();
		
		foreach (var candidate in candidates)
		{
			var parameterCount = candidate.ParameterTypes.Length;
			if (candidate.IsVariadic ? args.Count < parameterCount : args.Count != parameterCount)
				continue;
			
			if (!candidate.Accepts(args))
				continue;
			
			var conversionCost = candidate.StandInCount;
			var discardCount = candidate.DiscardCount;
			var distance = 0;
			var materializationCost = 0;
			var argumentConversions = new Conversion?[args.Count];
			var valid = true;
			
			for (var i = 0; i < parameterCount; i++)
			{
				var (cost, conversion) = MatchArg(args[i], candidate.ParameterTypes[i], candidate.GetMode(i), mode);
				
				if (cost == int.MaxValue || conversion is not null &&
				    candidate is ConversionCallable { Info: var info } &&
				    ToConversionSource(info, conversion.From) != conversion.To)
				{
					valid = false;
					break;
				}
				
				if (args[i].Type is UntypedType)
					materializationCost += cost;
				else
				{
					conversionCost += cost;
					distance += conversion?.Distance ?? 0;
				}
				
				argumentConversions[i] = conversion;
				if (Discards(args[i], candidate.ParameterTypes[i]))
					discardCount++;
			}
			
			if (!valid)
				continue;
			
			var resultRank = 0;
			var resultCost = 0;
			Conversion? resultConversion = null;
			
			if (target is not null && candidate.ReturnType != target &&
			    candidate.ReturnType is not (NeverType or InvalidType))
			{
				var (cost, conversion) = candidate.ReturnType == NativeSymbols.Void
					? (0, null)
					: MatchResult(candidate.ReturnType, target);
				
				if (cost == int.MaxValue)
					continue;
				
				// Exact returns beat converted returns, so set to a higher cost
				resultRank = candidate.ReturnType == NativeSymbols.Void ? VoidResultRank : 1;
				resultCost = cost;
				resultConversion = conversion;
			}
			
			var totalCost = new CallableCost(resultRank, discardCount,
				conversionCost, distance, materializationCost, resultCost,
				candidate.IsGeneric ? 1 : 0);
			
			options.Add(new(candidate, totalCost, resultConversion, argumentConversions));
		}
		
		if (options.Count == 0)
			return ResolutionSet.None;
		
		var best = options.Min(static v => v.Cost);
		var winners = options.Where(v => v.Cost == best).ToList();
		return winners.Count switch
		{
			0 => ResolutionSet.None,
			1 => ResolutionSet.Single(winners[0]),
			_ => ResolutionSet.Ambiguous(winners)
		};
	}
	
	private static bool Discards(IResolvedExpressionNode argument, TypeSymbol parameter) =>
		parameter is FunctionType target && argument.Type switch
		{
			FunctionGroupType group => group.Discards(target),
			FunctionType function => FunctionType.DiscardsResult(function, target),
			_ => false
		};
	
	private List<IResolvedExpressionNode> ApplyArgumentResolution(IReadOnlyList<IResolvedExpressionNode> args,
		CallableResolution resolution)
	{
		var result = new List<IResolvedExpressionNode>(args.Count);
		
		for (var i = 0; i < args.Count; i++)
		{
			var arg = args[i];
			if (i >= resolution.Callable.ParameterTypes.Length)
			{
				result.Add(PromoteVariadicArgument(arg));
				continue;
			}
			
			var target = resolution.Callable.ParameterTypes[i];
			if (resolution.ArgumentConversions[i] is FunctionConversion userConversion)
			{
				result.Add(ApplyArgumentConversion(arg, userConversion));
				continue;
			}
			
			if (resolution.Callable.GetMode(i) == ParameterMode.Mut && LendOperand(arg) is { } lent)
				arg = lent;
			
			if (arg is ResolvedMutArgumentExpressionNode argument)
			{
				result.Add(ApplyMutArgument(argument, target));
				continue;
			}
			
			if (resolution.Callable is not OperationImpl)
				RecordAddressUse(arg, target);
			
			if (arg is ResolvedCaseNameExpressionNode caseName)
				arg = ResolveCaseName(caseName, target);
			
			if (IsDynTarget(target) && arg.Type != target && ConvertToDyn(arg, target) is { } erased)
			{
				result.Add(erased);
				continue;
			}
			
			if (arg.Type is UntypedType)
				arg = MaterializeExpression(arg, target);
			
			if (arg.Type is UntypedType)
				arg = MaterializeAsDefault(arg);
			
			if (target is FStrType fstr && arg.Type == NativeSymbols.Str)
				arg = CreateTextTemplate(arg, fstr);
			
			if (resolution.ArgumentConversions[i] is { } conversion)
				arg = new ResolvedConversionExpressionNode(arg, conversion, arg.Syntax);
			
			result.Add(arg);
		}
		
		return result;
	}
	
	private IResolvedExpressionNode ApplyMutArgument(ResolvedMutArgumentExpressionNode argument, TypeSymbol target)
	{
		var declared = target is PointerType { BaseType: var baseType } ? baseType : argument.Place.Type;
		
		if (FindOpenPlace(argument.Place) is { } open)
			RecordPlaceUse(open, declared);
		
		var place = argument.Place.Type == declared ? argument.Place : AsPlace(argument.Place);
		if (declared is DynType && place.Type != declared && !IsInvalid(place))
			return Erase(new ResolvedMutArgumentExpressionNode(place, _typePool.GetPointerType(place.Type),
				argument.Syntax), target);
		
		return place == argument.Place
			? argument
			: new ResolvedMutArgumentExpressionNode(place, _typePool.GetPointerType(place.Type), argument.Syntax);
	}
	
	private IResolvedExpressionNode PromoteVariadicArgument(IResolvedExpressionNode arg)
	{
		if (arg.Type is UntypedStringType or InterpolatedStringType)
			arg = MaterializeExpression(arg, NativeSymbols.CStr);
		
		if (arg.Type is UntypedType)
			arg = MaterializeAsDefault(arg);
		
		arg = AsPlace(arg);
		switch (arg.Type)
		{
			case NeverType:
				return arg;
			
			case PrimitiveType { Kind: PrimitiveTypeKind.Bool }:
				return new ResolvedConversionExpressionNode(arg, _boolPromotion, arg.Syntax);
			
			case IntegerStorageType type when CountBits(type) < 32:
				return new ResolvedConversionExpressionNode(arg,
					_conversionTable.FindExplicit(type, NativeSymbols.Int32)!,
					arg.Syntax);
			
			case IntegerStorageType type when CountBits(type) <= 64:
				return arg;
			
			case FloatType { Kind: PrimitiveTypeKind.Float32 } type:
				return new ResolvedConversionExpressionNode(arg,
					_conversionTable.FindImplicit(type, NativeSymbols.Float64)!,
					arg.Syntax);
			
			case FloatType { Kind: PrimitiveTypeKind.Float64 }:
				return arg;
			
			case PointerType:
			case PrimitiveType { Kind: PrimitiveTypeKind.CStr }:
			case FunctionType { IsExternal: true }:
				return arg;
			
			case EnumSymbol { IsExternal: true, HasPayload: false } enumType when
				_conversionTable.FindExplicit(enumType, _typePool.GetTagType(enumType)) is { } toTag:
				return PromoteVariadicArgument(new ResolvedConversionExpressionNode(arg, toTag, arg.Syntax));
			
			case EnumSymbol { IsMatch: true } enumType when _typePool.GetMatchedType(enumType) is PointerType matched &&
			                                                _conversionTable.FindExplicit(enumType, matched) is
				                                                { } unwrap:
				return new ResolvedConversionExpressionNode(arg, unwrap, arg.Syntax);
			
			case var type when TypePool.ContainsInvalid(type):
				return arg;
			
			default:
				return Retain(arg, Error(arg.Syntax, $"Cannot pass '{arg.Type.Name}' values to variadic functions",
					NativeSymbols.Invalid));
		}
	}
	
	private uint CountBits(TypeSymbol type) => (uint)_typePool.SizeTable.GetSize(type).CountBits(_pointerBitSize);
	
	private IResolvedExpressionNode ApplyResultResolution(IResolvedExpressionNode node,
		CallableResolution resolution) => resolution.ResultConversion switch
	{
		FunctionConversion userConversion => ApplyUserConversion(node, userConversion),
		{ } conversion => new ResolvedConversionExpressionNode(node, conversion, node.Syntax),
		null => node
	};
	
	private (int Cost, Conversion? Conversion) MatchArg(IResolvedExpressionNode arg, TypeSymbol target,
		ParameterMode parameterMode, MaterializationMode mode)
	{
		var mutTarget = GetMutTarget(target, parameterMode);
		if (parameterMode == ParameterMode.Mut || mutTarget is not null)
		{
			if (parameterMode == ParameterMode.Mut && LendOperand(arg) is { } lent)
				arg = lent;
			
			if (arg is ResolvedMutArgumentExpressionNode { Place: var place } && mutTarget is not null &&
			    FindOpenPlace(place) is { } open)
				return (MatchOpenPlace(open, mutTarget), null);
			
			if (arg is ResolvedMutArgumentExpressionNode mutArgument && mutTarget is not null &&
			    IsMutPlaceOf(mutArgument.Place, mutTarget))
				return (mutArgument.Place.Type == mutTarget ? 0 : 1, null);
			
			if (arg is ResolvedMutArgumentExpressionNode && mutTarget is not null &&
			    FindUserConversion(arg, mutTarget) is { } mutConversion)
				return (mutConversion.Cost, mutConversion);
			
			return (int.MaxValue, null);
		}
		
		if (FindOpenAddress(arg) is var (addressed, isReadOnly))
		{
			if (target is PointerType pointer)
				return (isReadOnly && !pointer.IsReadOnly
					? int.MaxValue
					: MatchOpenAddress(addressed, pointer.BaseType), null);
			
			if (FindAddressedArray(addressed, target) is { } array)
				return (MatchOpenPlace(addressed, array) is var cost and < int.MaxValue
					? cost + UserConversionCost
					: int.MaxValue, null);
		}
		
		if (arg is not ResolvedMutArgumentExpressionNode argument)
			return NeedsLending(arg, target, parameterMode) && IsStored(arg) && IsWritablePlace(arg)
				? FindLendingConversion(arg, target) is var lent ? (lent!.Cost, lent) : default
				: MatchArg(arg, target, mode);
		
		if (parameterMode.IsReadOnly() && FindLendingConversion(argument.Place, target) is { } lending)
			return (lending.Cost, lending);
		
		return (int.MaxValue, null);
	}
	
	private ResolvedMutArgumentExpressionNode? LendOperand(IResolvedExpressionNode arg)
	{
		if (arg is ResolvedMutArgumentExpressionNode || IsInvalid(arg))
			return null;
		
		var place = AsPlace(arg);
		return IsAddressable(place) && IsWritablePlace(place)
			? new ResolvedMutArgumentExpressionNode(MakeWritable(place), _typePool.GetPointerType(place.Type),
				arg.Syntax)
			: null;
	}
	
	private OpenAddress? FindOpenAddress(IResolvedExpressionNode arg) => arg switch
	{
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpAt, Type: PointerType pointer } address =>
			FindOpenPlace(address.Operand) is { } open ? new(open, pointer.IsReadOnly) : null,
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { Captured: null } local } =>
			survey?.FindAddress(local),
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { Captured: not null } captured }
		} => survey?.FindAddress(GetCapturedLocal(captured)),
		ResolvedBinaryOpExpressionNode { Operation: PointerOffsetImpl } offset => FindOpenAddress(offset.Left),
		_ => null
	};
	
	private static LocalVariableSymbol GetCapturedLocal(LocalVariableSymbol local)
	{
		while (local.Captured is LocalVariableSymbol captured)
			local = captured;
		
		return local;
	}
	
	private void RecordAddressUse(IResolvedExpressionNode address, TypeSymbol target)
	{
		if (FindOpenAddress(address) is not var (open, _))
			return;
		
		if (target is PointerType { BaseType: var pointee })
		{
			if (pointee != NativeSymbols.Void &&
			    (open.Value is null || open.Lambda is not null || HaveSameShape(open.Value.Type, pointee)))
				RecordPlaceUse(open, FindOpenConformer(open, pointee) ?? pointee);
		}
		else if (FindAddressedArray(open, target) is { } array)
			RecordPlaceUse(open, array);
	}
	
	private ArrayType? FindAddressedArray(OpenLocal open, TypeSymbol target)
	{
		if (open.Value is not { Type: ArrayType { LengthParameter: null } value })
			return null;
		
		var arrays = GetInwardConversions(target)
			.Where(static info => info.Signature.GetMode(0) == ParameterMode.Value)
			.Where(static info => info.Signature.ParameterTypes[0] is PointerType { IsReadOnly: true })
			.Select(static info => ((PointerType)info.Signature.ParameterTypes[0]).BaseType)
			.OfType<ArrayType>()
			.Where(source => source.LengthParameter is not null || source.Length == value.Length)
			.Select(source => _typePool.GetArrayType(source.ElementType, value.Length))
			.ToOrderedSet();
		
		return arrays is [var only] ? only : null;
	}
	
	private int MatchOpenAddress(OpenLocal open, TypeSymbol pointee) =>
		FindOpenConformer(open, pointee) is { } conformer && MatchOpenPlace(open, conformer) is var cost &&
		cost < int.MaxValue
			? cost + 1
			: MatchOpenPlace(open, pointee);
	
	private TypeSymbol? FindOpenConformer(OpenLocal open, TypeSymbol pointee) =>
		pointee is DynType dyn && open.Value is ResolvedLiteralExpressionNode { Type: UntypedType } literal
			? FindLiteralConformer(literal, dyn)
			: null;
	
	private int MatchOpenPlace(OpenLocal open, TypeSymbol target) => open.Value switch
	{
		null => 0,
		_ when open.Lambda is not null => CanResolveAs(open, target) ? 0 : int.MaxValue,
		{ Type: ArrayType type } when type == target => 0,
		{ Type: ArrayType } when target is ArrayType => CanResolveAs(open, target) ? 1 : int.MaxValue,
		var value when !CouldBecome(value, target) => int.MaxValue,
		ResolvedCaseNameExpressionNode or { Type: FunctionGroupType } => 0,
		{ Type: UntypedType untyped } => untyped.MaterializationCost(target, MaterializationMode.Overload),
		_ => 0
	};
	
	private bool NeedsLending(IResolvedExpressionNode arg, TypeSymbol target, ParameterMode parameterMode) =>
		parameterMode.IsReadOnly() && MatchArg(arg, target, MaterializationMode.Overload).Cost ==
		int.MaxValue && FindLendingConversion(arg, target) is not null;
	
	private FunctionConversion? FindLendingConversion(IResolvedExpressionNode place, TypeSymbol target)
	{
		var type = AsPlace(place).Type;
		if (IsInvalid(type) || IsInvalid(target) || type is UntypedType)
			return null;
		
		var isOpen = FindOpenPlace(AsPlace(place)) is not null;
		var conversions = GetInwardConversions(target)
			.Where(static info => info.Signature.GetMode(0) == ParameterMode.Mut)
			.Select(info => InferConversion(info, type, null))
			.OfType<FunctionInfo>()
			.Where(info => info.Signature.GetDeclaredType(0) is var source &&
			               (source == type || isOpen && HaveSameLength(source, type)))
			.Concat(FindWritableViews(type, target))
			.ToList();
		
		return conversions.Count == 0
			? null
			: new FunctionConversion(conversions[0], ConversionKind.Implicit, UserConversionCost)
			{
				IsAmbiguous = conversions.Count > 1
			};
	}
	
	private IEnumerable<FunctionInfo> FindWritableViews(TypeSymbol type, TypeSymbol target) =>
		target is NamedTypeSymbol or PointerType
			? GetOperators(type, TokenType.KeywordAs)
				.Where(method => method.Function.Kind == FunctionKind.Method && CanAccess(type, method.Function))
				.Select(method => GetFunctionInfo(method, type))
				.Where(info => info.Signature.ParameterTypes.Length == 1 &&
				               info.Signature.GetMode(0) == ParameterMode.Mut && info.Signature.ReturnType == target)
			: [];
	
	private static bool HaveSameShape(TypeSymbol first, TypeSymbol second) => (first, second) switch
	{
		(ArrayType a, ArrayType b) => HaveSameLength(a, b) && HaveSameShape(a.ElementType, b.ElementType),
		_ => first is not ArrayType && second is not ArrayType
	};
	
	private static bool HaveSameLength(TypeSymbol first, TypeSymbol second) =>
		first is ArrayType { LengthParameter: null } a && second is ArrayType { LengthParameter: null } b &&
		a.Length == b.Length;
	
	private (int Cost, Conversion? Conversion) MatchArg(IResolvedExpressionNode arg, TypeSymbol target,
		MaterializationMode mode)
	{
		if (arg is ResolvedCaseNameExpressionNode caseName)
			return MatchCaseName(caseName, target, mode);
		
		if (arg is ResolvedInterpolatedStringExpressionNode template && target is FStrType fstr &&
		    !HolesConform(template, fstr))
			return (int.MaxValue, null);
		
		if (arg.Type == target)
			return (0, null);
		
		if (IsDynTarget(target))
			return CanConvertToDyn(arg.Type is UntypedType ? GetDefaultType(arg) : arg.Type, target)
				? (1, null)
				: arg is ResolvedLiteralExpressionNode { Type: UntypedType untyped } literal &&
				  target is DynType dyn &&
				  FindLiteralConformer(literal, dyn) is { } conformer
					? (2 + untyped.MaterializationCost(conformer, MaterializationMode.Overload), null)
					: (int.MaxValue, null);
		
		if (AsPlace(arg) is var placeArg && placeArg != arg)
		{
			var (cost, placeConversion) = MatchArg(placeArg, target, mode);
			return cost == int.MaxValue ? (cost, null) : (cost + 1, placeConversion);
		}
		
		if (arg is ResolvedFunctionGroupExpressionNode group && target is FunctionType functionType)
			return FindFunction(group.Group, functionType) is { } function
				? ((function.Symbol.IsExternal == functionType.IsExternal ? 0 : 1) +
				   (FunctionGroupType.Matches(function, functionType) ? 0 : 1), null)
				: (int.MaxValue, null);
		
		if (arg.Type is UntypedType u)
		{
			// Special case for literals: If target type cannot store the value, conversion is impossible
			if (FindResults(arg).OfType<ResolvedLiteralExpressionNode>().Any(literal => !LiteralFits(literal, target)))
				return (int.MaxValue, null);
			
			var cost = u.MaterializationCost(target, mode);
			return cost == int.MaxValue && FindUserConversion(arg, target) is { } literalConversion
				? (literalConversion.Cost, literalConversion)
				: (cost, null);
		}
		
		if (IsTemplateSource(arg.Type, target))
			return (1, null);
		
		if (_conversionTable.FindImplicit(arg.Type, target) is { } conversion)
			return (conversion.Cost, conversion);
		
		return FindUserConversion(arg, target) is { } userConversion
			? (userConversion.Cost, userConversion)
			: (int.MaxValue, null);
	}
	
	private (int Cost, Conversion? Conversion) MatchResult(TypeSymbol source, TypeSymbol target)
	{
		if (source == target)
			return (0, null);
		
		if (IsDynTarget(target))
			return CanConvertToDyn(source, target) ? (1, null) : (int.MaxValue, null);
		
		if (IsTemplateSource(source, target))
			return (1, null);
		
		if (_conversionTable.FindImplicit(source, target) is { } conversion)
			return (conversion.Cost, conversion);
		
		return FindUserConversion(source, null, ParameterMode.Value, target) is { } userConversion
			? (userConversion.Cost, userConversion)
			: (int.MaxValue, null);
	}
	
	private (int Cost, Conversion? Conversion) MatchCaseName(ResolvedCaseNameExpressionNode caseName,
		TypeSymbol target, MaterializationMode mode)
	{
		if (target is EnumSymbol enumType && ChooseCase(enumType, caseName) != CaseChoice.Symbol)
			return (IsViableCase(enumType, caseName) ? 0 : 1, null);
		
		return caseName.Symbol is null ? (int.MaxValue, null) : MatchArg(GetFallback(caseName), target, mode);
	}
	
	private static bool IsTemplateSource(TypeSymbol source, TypeSymbol target) =>
		target is FStrType && source == NativeSymbols.Str;
	
	private bool LiteralFits(ResolvedLiteralExpressionNode literal, TypeSymbol target) => (literal.Type, target) switch
	{
		(UntypedIntegerType, IntegerType type) => IntegerValueIn(literal, type) is not null,
		(UntypedIntegerType, FloatType type) => IsExactInFloat(DefaultIntegerValue(literal), type),
		(UntypedFloatType, FloatType type) => FitsInFloat(literal.Value!, type),
		_ => true
	};
}