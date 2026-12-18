using System.Collections.Immutable;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private TypeArgumentList? ResolveTypeArguments(IndexerExpressionNode node, IEnumerable<ICallable> candidates) =>
		ResolveTypeArguments(node, candidates.Select(static candidate => candidate switch
		{
			FunctionCallable callable => callable.Info,
			ReceiverCallable callable => callable.Info,
			_ => (FunctionInfo?)null
		}).OfType<FunctionInfo>());
	
	private TypeArgumentList? ResolveTypeArguments(IndexerExpressionNode node, IEnumerable<FunctionInfo> functions)
	{
		var context = CurrentResolutionContext;
		var candidates = functions.ToList();
		var shapes = candidates
			.Select(GetOpenTypeParameters)
			.Where(open => TypePool.CountRequiredArguments(open) <= node.Arguments.Length &&
			               node.Arguments.Length <= open.Length)
			.ToList();
		
		if (shapes.Count == 0 && candidates.Count > 1)
		{
			Diagnostics.Add(ReportOverloadArgumentCount(node.SourceLocation, GetName(node.Target),
				node.Arguments.Length));
			
			return null;
		}
		
		var types = node.Arguments
			.Select((argument, i) => context.ResolveGenericArgumentExpression(argument, FindSharedParameter(shapes, i)))
			.ToImmutableArray();
		
		return types.Any(static type => type is InvalidType)
			? null
			: new(types, [..node.Arguments.Select(static argument => argument.SourceLocation)], node.SourceLocation);
	}
	
	private static TypeParameterSymbol?
		FindSharedParameter(List<ImmutableArray<TypeParameterSymbol>> shapes, int index) =>
		shapes is [var first, ..] && shapes.All(shape => shape[index].IsValue == first[index].IsValue &&
		                                                 shape[index].IsTrait == first[index].IsTrait &&
		                                                 shape[index].IsModule == first[index].IsModule &&
		                                                 shape[index].ValueType == first[index].ValueType)
			? first[index]
			: null;
	
	private ICallable? Specialize(ICallable candidate, string name, IReadOnlyList<IResolvedExpressionNode> args,
		TypeArgumentList? typeArguments, SourceLocation location, List<Diagnostic> failures,
		List<Diagnostic>? violations = null)
	{
		FunctionInfo info;
		switch (candidate)
		{
			case FunctionCallable callable:
				info = callable.Info;
				break;
			
			case ReceiverCallable callable:
				info = callable.Info;
				break;
			
			default:
				return candidate;
		}
		
		var open = GetOpenTypeParameters(info);
		if (open.IsEmpty && typeArguments is null)
			return candidate;
		
		ImmutableArray<TypeSymbol> arguments;
		Func<int, SourceLocation> locate;
		if (typeArguments is { } explicitArguments)
		{
			if (CompleteWrittenArguments(candidate, args, open, explicitArguments, name, location, failures) is not
			    { } completed)
				return null;
			
			arguments = SubstituteOwnerArguments(info, completed);
			locate = explicitArguments.Locate;
		}
		else
		{
			var chosen = ChooseFreeLiteralTypes(info, candidate, args, open);
			var inputs = args
				.Take(candidate.ParameterTypes.Length)
				.Select((arg, i) => GetFreeTarget(candidate.ParameterTypes[i]) is { } free && chosen.ContainsKey(free)
					? null
					: CreateInferenceInput(candidate.ParameterTypes[i], candidate.GetMode(i), arg))
				.OfType<InferenceInput>()
				.Concat(chosen.Select(static pair => new InferenceInput(pair.Key, pair.Value) { IsExact = true }))
				.ToList();
			
			inputs.AddRange(FindBoundFunctions(CreateShape(candidate, open), args, inputs));
			
			var result = _inference.Infer(open, inputs, candidate.ReturnType, ExpectedType,
				GetOuterArguments(info));
			
			if (!result.Succeeded)
			{
				failures.Add(ReportInferenceFailure(result, name, location));
				return null;
			}
			
			arguments = SubstituteOwnerArguments(info, result.Arguments);
			locate = _ => location;
			MarkDefaultedArguments(open, candidate, args);
		}
		
		if (ReportConstraintViolation(open, arguments, locate, info) is { } violation)
		{
			failures.Add(violation);
			violations?.Add(violation);
			return null;
		}
		
		var instantiated = InstantiateDeclared(info, arguments);
		var map = TypePool.CreateMap(open, arguments);
		var standInCount = _typePool.CountStandIns(candidate.ParameterTypes, map);
		var discardCount = _typePool.CountDiscards(candidate.ParameterTypes, map);
		ICallable specialized = candidate is FunctionCallable
			? new FunctionCallable(instantiated, Repack(candidate, instantiated))
			{
				IsGeneric = true,
				StandInCount = standInCount,
				DiscardCount = discardCount
			}
			: new ReceiverCallable(instantiated, instantiated.Signature.ReturnType, Repack(candidate, instantiated))
			{
				IsGeneric = true,
				StandInCount = standInCount,
				DiscardCount = discardCount
			};
		
		RecordGenericUses(args, specialized);
		return specialized;
	}
	
	private ImmutableArray<TypeSymbol>? CompleteWrittenArguments(ICallable candidate,
		IReadOnlyList<IResolvedExpressionNode> args, ImmutableArray<TypeParameterSymbol> open,
		TypeArgumentList written, string name, SourceLocation location, List<Diagnostic> failures)
	{
		var count = written.Types.Length;
		var inferred = count < open.Length && count >= TypePool.CountRequiredArguments(open)
			? InferOmittedArguments(CreateWrittenShape(candidate, open, written.Types), args)
			: null;
		
		if (inferred is { Succeeded: true })
			return inferred.Arguments;
		
		if (_typePool.CompleteArguments(open, written.Types) is { } completed)
			return completed;
		
		failures.Add(inferred is null
			? ResolutionContext.ReportGenericArgumentCount(written.Location, name, open)
			: ReportInferenceFailure(inferred, name, location));
		
		return null;
	}
	
	private InferenceResult InferOmittedArguments(CallShape shape, IReadOnlyList<IResolvedExpressionNode> args) =>
		_inference.Infer(shape.Open, CreateInferenceInputs(shape, args),
			shape.ReturnType is { } returnType ? _typePool.Substitute(returnType, shape.Written) : null, ExpectedType,
			shape.Outer);
	
	private OrderedDictionary<TypeParameterSymbol, TypeSymbol> ChooseFreeLiteralTypes(FunctionInfo info,
		ICallable candidate, IReadOnlyList<IResolvedExpressionNode> args, ImmutableArray<TypeParameterSymbol> open)
	{
		var chosen = new OrderedDictionary<TypeParameterSymbol, TypeSymbol>();
		if (info.Symbol.Impl is not { FreeParameters.IsEmpty: false } impl || info.TypeArguments.IsDefaultOrEmpty)
			return chosen;
		
		var bindings = _typePool.FindFreeBindings(impl, [..info.TypeArguments.Take(impl.TypeParameters.Length)]);
		foreach (var free in impl.FreeParameters.Where(open.Contains))
		{
			var inputs = args
				.Take(candidate.ParameterTypes.Length)
				.Where((_, i) => GetFreeTarget(candidate.ParameterTypes[i]) == free)
				.ToList();
			
			if (inputs.Count == 0 || inputs.Any(static input => input is not ResolvedLiteralExpressionNode))
				continue;
			
			var literals = inputs.Cast<ResolvedLiteralExpressionNode>().ToList();
			var shown = bindings
				.Select(binding => binding.GetValueOrDefault(free))
				.OfType<TypeSymbol>()
				.Where(type => type != free)
				.ToOrderedSet();
			
			var fitting = shown.Count == 1
				? shown
				: [..shown.Where(type => literals.All(literal => LiteralAccepts(literal, type)))];
			
			if (fitting is [var only])
				chosen[free] = only;
		}
		
		return chosen;
	}
	
	private static TypeParameterSymbol? GetFreeTarget(TypeSymbol parameter) =>
		parameter as TypeParameterSymbol;
	
	private bool LiteralAccepts(ResolvedLiteralExpressionNode literal, TypeSymbol type) =>
		(literal.Type as UntypedType ?? literal.UntypedSource) is { } untyped &&
		untyped.MaterializationCost(type, MaterializationMode.Overload) < int.MaxValue &&
		(type is not IntegerType integer || literal.IntegerValue is not { } value || FitsInType(value, integer));
	
	private void RecordGenericUses(IReadOnlyList<IResolvedExpressionNode> args, ICallable instantiated)
	{
		if (survey is null)
			return;
		
		for (var i = 0; i < args.Count && i < instantiated.ParameterTypes.Length; i++)
			RecordMaterialization(args[i], instantiated.ParameterTypes[i]);
	}
	
	private void MarkDefaultedArguments(ImmutableArray<TypeParameterSymbol> open, ICallable candidate,
		IReadOnlyList<IResolvedExpressionNode> args)
	{
		if (survey is not { } activeSurvey)
			return;
		
		var count = Math.Min(args.Count, candidate.ParameterTypes.Length);
		foreach (var parameter in open)
		{
			if (ExpectedType is not null && MentionsParameter(candidate.ReturnType, parameter))
				continue;
			
			var inputs = Enumerable.Range(0, count)
				.Where(i => MentionsParameter(candidate.ParameterTypes[i], parameter))
				.Select(i => args[i])
				.ToList();
			
			if (inputs.All(static input => input.Type is UntypedType))
				inputs.Where(static input => input.Type is not FunctionGroupType).ToList()
					.ForEach(activeSurvey.MarkDefaulted);
		}
		
		static bool MentionsParameter(TypeSymbol type, TypeParameterSymbol parameter) =>
			TypePool.FindTypeParameters(type).Contains(parameter);
	}
	
	private FunctionInfo InstantiateLike(FunctionInfo info, FunctionInfo model)
	{
		var count = info.Symbol.DeclaredTypeParameters.Length;
		return GetOpenTypeParameters(info).IsEmpty || model.TypeArguments.Length < count
			? info
			: InstantiateDeclared(info, model.TypeArguments.TakeLast(count));
	}
	
	private FunctionInfo? InferConversion(FunctionInfo info, TypeSymbol type, ResolvedLiteralExpressionNode? literal)
	{
		var open = GetOpenTypeParameters(info);
		if (open.IsEmpty)
			return info;
		
		type = ToConversionSource(info, type);
		var parameter = info.Signature.ParameterTypes[0];
		IEnumerable<InferenceInput?> inputs =
		[
			literal is null
				? new InferenceInput(info.Signature.GetDeclaredType(0), type is FunctionGroupType
				{
					Functions: [var single]
				} && GetOpenTypeParameters(single).IsEmpty
					? GetNaturalType(single)
					: type)
				: CreateInferenceInput(parameter, info.Signature.GetMode(0), literal)
		];
		
		var result = _inference.Infer(open, inputs.OfType<InferenceInput>(), info.Signature.ReturnType, null,
			GetOuterArguments(info));
		
		return result.Succeeded && ReportConstraintViolation(open, result.Arguments, static _ => default, info) is null
			? InstantiateDeclared(info, result.Arguments)
			: null;
	}
	
	private ImmutableArray<TypeSymbol> SubstituteOwnerArguments(FunctionInfo info, ImmutableArray<TypeSymbol> arguments)
	{
		if (info.TypeArguments.IsDefaultOrEmpty)
			return arguments;
		
		var map = TypePool.CreateMap(info.Symbol.TypeParameters, info.TypeArguments);
		return [..arguments.Select(argument => _typePool.Substitute(argument, map))];
	}
	
	private static ImmutableArray<TypeParameterSymbol> GetOpenTypeParameters(FunctionInfo info)
	{
		var declared = info.Symbol.DeclaredTypeParameters;
		if (info.BindsDeclared)
			return [];
		
		if (declared.IsEmpty || info.TypeArguments.IsDefaultOrEmpty)
			return declared;
		
		var offset = info.Symbol.TypeParameters.Length - declared.Length;
		return [..declared.Where((parameter, i) => info.TypeArguments[offset + i] == parameter)];
	}
	
	private FunctionInfo InstantiateDeclared(FunctionInfo info, IEnumerable<TypeSymbol> arguments)
	{
		var symbol = info.Symbol;
		var outerCount = symbol.TypeParameters.Length - symbol.DeclaredTypeParameters.Length;
		var outer = info.TypeArguments.IsDefaultOrEmpty
			? symbol.TypeParameters.Take(outerCount)
			: info.TypeArguments.Take(outerCount);
		
		return _typePool.InstantiateFunction(info, [..outer, ..arguments]) with { BindsDeclared = true };
	}
	
	private InferenceInput? CreateInferenceInput(TypeSymbol parameter, ParameterMode mode, IResolvedExpressionNode arg)
	{
		var type = GetArgumentType(arg);
		if (GetMutTarget(parameter, mode) is { } declared)
			return type is UntypedType or InvalidType
				? null
				: arg is ResolvedMutArgumentExpressionNode { Place: var place } && FindOpenPlace(place) is not null &&
				  FindLiteralType(type) is { } literal
					? new(declared, type) { Literal = literal }
					: new(declared, type) { IsExact = true };
		
		if (FindOpenAddress(arg) is not null && arg.Type is PointerType { BaseType: var addressed } &&
		    parameter is PointerType { BaseType: var pointee } && FindLiteralType(addressed) is { } open)
			return new(pointee, addressed) { Literal = open };
		
		return arg switch
		{
			ResolvedFunctionGroupExpressionNode { Group.Functions: [var single] } when
				GetOpenTypeParameters(single).IsEmpty => new(parameter, GetArgumentFunctionType(single)),
			ResolvedCaseNameExpressionNode => null,
			_ when type is NeverType or FunctionGroupType or InvalidType => null,
			_ when type is UntypedType literal => new(parameter, GetDefaultType(arg)) { Literal = literal },
			_ => ConvertForInference(parameter, type, arg is ResolvedMutArgumentExpressionNode, CanLend(arg, mode)) ??
			     new(parameter, type)
		};
	}
	
	private IEnumerable<InferenceInput> FindBoundFunctions(CallShape shape,
		IReadOnlyList<IResolvedExpressionNode?> values, IReadOnlyList<InferenceInput> inputs)
	{
		for (var i = 0; i < Math.Min(values.Count, shape.Parameters.Count); i++)
		{
			if (shape.Parameters[i] is not TypeParameterSymbol parameter ||
			    values[i] is not ResolvedFunctionGroupExpressionNode { Group: var group } ||
			    group.Functions is [var single] && GetOpenTypeParameters(single).IsEmpty ||
			    FindFunctionBound(parameter, shape) is not { } bound)
				continue;
			
			var map = CreateKnownMap(shape.Open, _inference.InferKnown(shape.Open, inputs, shape.ReturnType,
				ExpectedType, fixLiterals: true, owner: shape.Outer));
			
			if (_typePool.Substitute(bound, map) is FunctionType expected && IsKnown(expected, shape.Open) &&
			    FindFunction(group, expected) is { } found)
				yield return new(parameter, GetArgumentFunctionType(found));
		}
	}
	
	private bool CanLend(IResolvedExpressionNode arg, ParameterMode mode) =>
		arg is not ResolvedMutArgumentExpressionNode && mode.IsReadOnly() && IsStored(arg) && IsWritablePlace(arg);
	
	private InferenceInput? ConvertForInference(TypeSymbol parameter, TypeSymbol type, bool isMut, bool canLend)
	{
		var open = new OrderedSet<TypeParameterSymbol>(TypePool.FindTypeParameters(parameter));
		if (open.Count == 0 || _typePool.TryUnify(parameter, type, open, []))
			return null;
		
		var results = FindConversionResults(parameter, type, isMut, open);
		if (results.Count == 0 && canLend)
			results = FindConversionResults(parameter, type, true, open);
		
		return results is [var only] ? new InferenceInput(parameter, only) : null;
	}
	
	private OrderedSet<TypeSymbol> FindConversionResults(TypeSymbol parameter, TypeSymbol type, bool isMut,
		OrderedSet<TypeParameterSymbol> open) =>
		FindInwardResults(parameter, type, isMut, open).Concat(FindOutwardResults(parameter, type, isMut, open))
			.ToOrderedSet();
	
	private IEnumerable<TypeSymbol> FindInwardResults(TypeSymbol parameter, TypeSymbol type, bool isMut,
		OrderedSet<TypeParameterSymbol> open)
	{
		foreach (var info in GetInwardConversions(parameter))
		{
			if (info.Signature.GetMode(0) == ParameterMode.Mut != isMut)
				continue;
			
			var variables = new OrderedSet<TypeParameterSymbol>([..open, ..GetOpenTypeParameters(info)]);
			var bindings = new Dictionary<TypeParameterSymbol, TypeSymbol>();
			var source = ToConversionSource(info, type);
			if (_typePool.TryUnify(info.Signature.GetDeclaredType(0), source, variables, bindings) &&
			    MeetsConversionBounds(info, variables, bindings))
				yield return _typePool.Substitute(info.Signature.ReturnType, bindings);
		}
	}
	
	private bool MeetsConversionBounds(FunctionInfo info, OrderedSet<TypeParameterSymbol> variables,
		Dictionary<TypeParameterSymbol, TypeSymbol> bindings)
	{
		var map = info.TypeArguments.IsDefaultOrEmpty
			? new Dictionary<TypeParameterSymbol, TypeSymbol>()
			: TypePool.CreateMap(info.Symbol.TypeParameters, info.TypeArguments);
		
		foreach (var parameter in GetOpenTypeParameters(info))
		{
			if (!bindings.TryGetValue(parameter, out var argument))
				continue;
			
			foreach (var bound in _typePool.GetBounds(parameter).Select(bound => _typePool.SubstituteTrait(bound, map)))
			{
				var met = FindConformanceArguments(argument, bound.Trait).Any(arguments =>
					arguments.Length == bound.Arguments.Length && bound.Arguments.Zip(arguments)
						.All(pair => _typePool.TryUnify(pair.First, pair.Second, variables, bindings)));
				
				if (!met)
					return false;
			}
		}
		
		return true;
	}
	
	private IEnumerable<ImmutableArray<TypeSymbol>> FindConformanceArguments(TypeSymbol type, TraitSymbol trait) =>
		type is TypeParameterSymbol parameter
			? _typePool.GetBounds(parameter).Where(bound => bound.Trait == trait)
				.Select(static bound => bound.Arguments)
			: _typePool.FindConformances(type)
				.Where(conformance => conformance.Trait == trait)
				.Select(conformance => _typePool.GetConformanceArguments(conformance, type));
	
	private IEnumerable<TypeSymbol> FindOutwardResults(TypeSymbol parameter, TypeSymbol type, bool isMut,
		OrderedSet<TypeParameterSymbol> open)
	{
		if (type is UntypedType)
			yield break;
		
		foreach (var method in GetOperators(type, TokenType.KeywordAs))
		{
			if (method.Function.Kind != FunctionKind.Method || !CanAccess(type, method.Function))
				continue;
			
			var info = GetFunctionInfo(method, type);
			if (info.Signature is not { ParameterTypes.Length: 1 } signature ||
			    signature.GetMode(0) == ParameterMode.Mut != isMut || !GetOpenTypeParameters(info).IsEmpty)
				continue;
			
			if (_typePool.TryUnify(parameter, signature.ReturnType, open, []))
				yield return signature.ReturnType;
		}
	}
	
	private TypeSymbol GetDefaultType(IResolvedExpressionNode node) => node.Type switch
	{
		UntypedIntegerType when node is ResolvedLiteralExpressionNode literal =>
			FindDefaultIntegerType(literal) ?? NativeSymbols.Int32,
		UntypedIntegerType when node is ResolvedMatchExpressionNode match => FindResults(match)
			.OfType<ResolvedLiteralExpressionNode>()
			.Select(GetDefaultType)
			.DefaultIfEmpty(NativeSymbols.Int32)
			.Aggregate((first, second) => FindCommonType(first, second) ?? first),
		UntypedIntegerType { IsUnsigned: true } => NativeSymbols.UInt32,
		UntypedIntegerType => NativeSymbols.Int32,
		UntypedFloatType => NativeSymbols.Float64,
		UntypedNullType => NativeSymbols.VoidPtr,
		UntypedStringType or InterpolatedStringType => NativeSymbols.Str,
		var type => type
	};
	
	private Diagnostic ReportInferenceFailure(InferenceResult result, string name, SourceLocation location)
	{
		var message = result.Conflicted is { } parameter
			? HoldsDistinctClosures(result.WrittenCandidates)
				? $"Cannot infer '{parameter.Name}' for '{name}' from different lambdas"
				: $"Cannot infer '{parameter.Name}' for '{name}' from {JoinNames(result.WrittenCandidates)}"
			: $"Cannot infer {JoinNames(result.Missing)} for '{name}'";
		
		var diagnostic = new Diagnostic(DiagnosticSeverity.Error, location, message);
		_inferenceFailures.Add(diagnostic);
		return diagnostic;
	}
	
	private static string JoinTypeNames(IEnumerable<IResolvedExpressionNode> values) =>
		string.Join(", ", values.Select(static v => $"'{v.Type.Name}'").ToOrderedSet());
	
	private static bool HoldsDistinctClosures(IEnumerable<TypeSymbol> types)
	{
		var distinct = types.ToOrderedSet();
		return distinct.Count > 1 && distinct.Any(ContainsClosure) &&
		       distinct.Select(static type => type.Name).Distinct().Count() < distinct.Count;
	}
	
	private static bool ContainsClosure(TypeSymbol type) => type switch
	{
		ClosureType => true,
		PointerType pointer => ContainsClosure(pointer.BaseType),
		ArrayType array => ContainsClosure(array.ElementType),
		_ => type.TypeArguments.Any(ContainsClosure)
	};
	
	private static string JoinNames(IEnumerable<TypeSymbol> types) =>
		DiagnosticReporter.JoinNames([..types.Select(static type => type.Name)]);
	
	private static readonly string[] _literalKeywords = ["true", "false", "null"];
	
	private static bool IsWrittenNumber(IExpressionNode syntax) =>
		(syntax is UnaryOpExpressionNode { Op.Type: TokenType.OpMinus } negated ? negated.Operand : syntax)
		is LiteralExpressionNode;
	
	private static string? DescribeLiteralMismatch(IResolvedExpressionNode source, TypeSymbol target)
	{
		if (source is not ResolvedLiteralExpressionNode
		    {
			    Type: IntegerType or FloatType, UntypedSource: UntypedIntegerType or UntypedFloatType
		    } literal || !IsWrittenNumber(literal.Syntax))
			return null;
		
		var text = literal.Syntax.SourceLocation.GetText().ToString();
		return (literal.Type, target) switch
		{
			(IntegerType, IntegerType) or (FloatType, FloatType) => $"'{text}' doesn't fit in '{target.Name}'",
			(IntegerType, FloatType) => $"'{text}' can't be represented exactly in '{target.Name}'",
			_ => null
		};
	}
	
	private Diagnostic? ReportConstraintViolation(ImmutableArray<TypeParameterSymbol> parameters,
		IReadOnlyList<TypeSymbol> arguments, Func<int, SourceLocation> locate, FunctionInfo? owner = null)
	{
		var map = TypePool.CreateMap(parameters, arguments);
		if (owner is { Symbol: var symbol, TypeArguments: var ownerArguments })
		{
			var outer = symbol.TypeParameters.Length - symbol.DeclaredTypeParameters.Length;
			for (var i = 0; i < outer; i++)
				map.TryAdd(symbol.TypeParameters[i],
					ownerArguments.IsDefaultOrEmpty ? symbol.TypeParameters[i] : ownerArguments[i]);
		}
		
		for (var i = 0; i < parameters.Length; i++)
		{
			if (_typePool.FindConstraintViolation(parameters[i], arguments[i], map) is { } violation)
				return violation.At(locate(i));
		}
		
		if (owner?.Symbol is not { Impl.FreeParameters: [var free, ..] } function ||
		    !function.Impl.FreeParameters.All(map.ContainsKey))
			return null;
		
		var index = Math.Max(0, parameters.IndexOf(free));
		foreach (var parameter in function.Impl.TypeParameters)
		{
			if (map.GetValueOrDefault(parameter) is { } argument &&
			    _typePool.FindConstraintViolation(parameter, argument, map, function.DeclaredName) is { } violation)
				return violation.At(locate(index));
		}
		
		return null;
	}
}