using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver : IStatementNodeVisitor<IResolvedStatementNode>,
	IExpressionNodeVisitor<IResolvedExpressionNode>, IDeclarationNodeVisitor<IResolvedDeclarationNode>,
	IConstantResolver
{
	// Used to fold unary operations on literals
	private sealed class UnaryOpJob(TokenType op)
	{
		public TokenType Op { get; } = op;
		public bool Consumed { get; set; }
	}
	
	public DiagnosticList Diagnostics { get; } = new();
	
	public ErrorContainment? Containment
	{
		get => _extSignatureTypes.Containment;
		init => _extSignatureTypes.Containment = value;
	}
	
	public ImmutableArray<ImportExpression> ProjectImports { get; init; } = [];
	public Action<Token, Symbol>? RecordName { get; init; }
	
	private const int UserConversionCost = 100;
	
	private static readonly NativeConversion _boolPromotion =
		new(NativeSymbols.Bool, NativeSymbols.Int32, ConversionKind.Implicit, 0);
	
	private readonly SymbolTable _symbolTable;
	private readonly SignatureCollector _signatures;
	private readonly ConstantEvaluator _evaluator;
	private readonly PatternCoverage _coverage;
	private readonly TypePool _typePool;
	private readonly ConstraintLists _constraintLists;
	
	private readonly Dictionary<(FileSymbol File, TypeSymbol Type, MethodQuery Query), List<MethodSymbol>>
		_methodCache = [];
	
	private int methodCacheVersion;
	private readonly ConversionTable _conversionTable;
	private readonly OperatorRegistry _operatorRegistry;
	private readonly uint _pointerBitSize;
	private readonly BigInteger _isizeMinValue;
	private readonly BigInteger _isizeMaxValue;
	private readonly BigInteger _usizeMinValue;
	private readonly BigInteger _usizeMaxValue;
	private readonly OrderedDictionary<FunctionSymbol, FunctionInfo> _importedFunctions = [];
	private readonly Stack<UnaryOpJob> _unaryOpJobs = [];
	private readonly Stack<Expectation> _expectations = [];
	private readonly Stack<ResolutionContext> _resolutionContexts = [];
	
	private readonly OrderedDictionary<IExpressionNode, IResolvedExpressionNode> _signatureExpressions =
		new(ReferenceEqualityComparer.Instance);
	
	private readonly List<IResolvedExpressionNode[]?> _callArguments = [];
	private readonly HashSet<LocalVariableSymbol> _repeatedBindings = [];
	private readonly Dictionary<ResolvedCaseNameExpressionNode, IResolvedExpressionNode> _caseNameFallbacks = [];
	private readonly Dictionary<ResolvedInterpolatedStringExpressionNode, IResolvedExpressionNode> _foldedStrings = [];
	private readonly Dictionary<(IResolvedExpressionNode, FStrType), IResolvedExpressionNode> _templates = [];
	private readonly ExtSignatureTypes _extSignatureTypes;
	private readonly List<IResolvedExpressionNode> _visited = [];
	private readonly TypeInference _inference;
	private readonly List<Instantiation> _instantiations = [];
	private readonly HashSet<Diagnostic> _inferenceFailures = new(ReferenceEqualityComparer.Instance);
	private readonly List<ResolvedFunctionNode> _lambdas = [];
	private readonly HashSet<IExpressionNode> _resolvingFallbacks = [];
	private IExpressionNode? storeTarget;
	private List<Action>? journal;
	private int openCheckpoints;
	private int lambdaCount;
	private LocalSurvey? survey;
	private IReadOnlyDictionary<ISyntaxNode, Expectation>? settledTypes;
	private LocalSurvey? settledSurvey;
	private IExpressionNode? placeTarget;
	private ResolutionContext CurrentResolutionContext => _resolutionContexts.Peek();
	private Scope CurrentScope => CurrentResolutionContext.LocalScope ?? Scope.Empty;
	private bool reportedNesting;
	
	private Expectation CurrentExpectation => _expectations.TryPeek(out var top) ? top : new(null, false);
	private TypeSymbol? CurrentTargetType => CurrentExpectation is { IsHint: false, Type: var type } ? type : null;
	private TypeSymbol? ExpectedType => CurrentExpectation is { Open.IsEmpty: true, Type: var type } ? type : null;
	
	public Resolver(SymbolTable symbolTable, SignatureCollector signatures, TypePool typePool, uint pointerBitSize)
	{
		_typePool = typePool;
		_constraintLists = new(typePool, Diagnostics);
		_extSignatureTypes = new(typePool);
		_conversionTable = typePool.ConversionTable;
		_inference = new(typePool);
		_operatorRegistry = typePool.OperatorRegistry;
		_pointerBitSize = pointerBitSize;
		_symbolTable = symbolTable;
		_signatures = signatures;
		_evaluator = signatures.Evaluator;
		_evaluator.ResolveBody = ResolveConstantBody;
		_coverage = new PatternCoverage(typePool, _evaluator);
		
		var ptrBits = (int)pointerBitSize;
		_isizeMinValue = -BigInteger.Pow(2, ptrBits - 1);
		_isizeMaxValue = BigInteger.Pow(2, ptrBits - 1) - 1;
		_usizeMinValue = BigInteger.Zero;
		_usizeMaxValue = BigInteger.Pow(2, ptrBits) - 1;
	}
	
	public ResolvedFileNode Resolve(FileNode root) => (ResolvedFileNode)Visit(root);
	
	public IEnumerable<IResolvedExpressionNode> FindSignatureExpressions(string path) => _signatureExpressions
		.Where(pair => pair.Key.SourceLocation.Source.FilePath == path)
		.Select(static pair => pair.Value);
	
	private IResolvedExpressionNode KeepSignatureExpression(IExpressionNode syntax, IResolvedExpressionNode resolved)
	{
		if (RecordName is not null)
			_signatureExpressions[syntax] = resolved;
		
		return resolved;
	}
	
	public IResolvedExpressionNode ResolveInitializer(IExpressionNode initializer, TypeSymbol? type,
		ResolutionContext context)
	{
		_resolutionContexts.Push(context);
		var result = InferLocals(() => VisitNode(initializer, type));
		_resolutionContexts.Pop();
		return KeepSignatureExpression(initializer, result);
	}
	
	public Constant? EvaluateConstant(IExpressionNode expression, ResolutionContext context, TypeSymbol? targetType)
	{
		_resolutionContexts.Push(context);
		var result = KeepSignatureExpression(expression, VisitNode(expression, targetType));
		_resolutionContexts.Pop();
		if (targetType is null || _evaluator.FindConstantError(result) is not { } error)
			return _evaluator.EvaluateRequired(result);
		
		Diagnostics.Add(error);
		return InvalidConstant.Instance;
	}
	
	public ValueParameterUse? FindValueParameterUse(IExpressionNode expression, ResolutionContext context)
	{
		_resolutionContexts.Push(context);
		var checkpoint = OpenCheckpoint();
		var result = VisitNode(expression, null);
		Rollback(checkpoint);
		_resolutionContexts.Pop();
		return FindValueParameterUse(result, true);
	}
	
	private static ValueParameterUse? FindValueParameterUse(IResolvedExpressionNode node, bool isArithmetic)
	{
		var text = node.Syntax.SourceLocation.GetText().ToString();
		switch (node)
		{
			case ResolvedValueParameterExpressionNode:
				return new(isArithmetic, $"'{text}' is a value parameter");
			
			case ResolvedTypeConstantExpressionNode { Owner: TypeParameterSymbol owner }:
				return new(isArithmetic, $"'{text}' depends on '{owner.Name}'");
			
			case ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { ConstantValue: ParametricConstant source } }:
				return FindValueParameterUse(source.Value, isArithmetic);
		}
		
		var keepsArithmetic = isArithmetic && node is ResolvedBinaryOpExpressionNode or ResolvedUnaryOpExpressionNode
			or ResolvedChainedExpressionNode or ResolvedConversionExpressionNode;
		
		return ConstantEvaluator.GetOperands(node)
			.Select(operand => FindValueParameterUse(operand, keepsArithmetic))
			.FirstOrDefault(static use => use is not null);
	}
	
	private IResolvedDeclarationNode VisitNode(IDeclarationNode node)
	{
		var outerNesting = reportedNesting;
		reportedNesting = false;
		Containment?.Enter(node);
		var result = ((IDeclarationNodeVisitor<IResolvedDeclarationNode>)this).Visit(node);
		Containment?.Exit();
		reportedNesting = outerNesting;
		return result;
	}
	
	private IResolvedStatementNode VisitNode(IStatementNode node)
	{
		if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
		{
			ReportNesting(node.SourceLocation);
			return new ResolvedInvalidStatementNode(node);
		}
		
		Containment?.Enter(node);
		var visited = _visited.Count;
		var result = ((IStatementNodeVisitor<IResolvedStatementNode>)this).Visit(node);
		if (RecordName is not null && result is ResolvedInvalidStatementNode invalid && _visited.Count > visited)
			result = new ResolvedInvalidStatementNode(invalid.Syntax)
				{ Parts = [..invalid.Parts, .._visited.Skip(visited)] };
		
		_visited.RemoveRange(visited, _visited.Count - visited);
		Containment?.Exit();
		return result;
	}
	
	private void ReportNesting(SourceLocation location)
	{
		if (reportedNesting)
			return;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, location, "Nesting is too deep"));
		reportedNesting = true;
		Journal(() => reportedNesting = false);
	}
	
	private IResolvedExpressionNode VisitNode(IExpressionNode node) => VisitNode(node, null);
	
	private IResolvedExpressionNode VisitNode(IExpressionNode node, TypeSymbol? targetType)
	{
		if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
		{
			ReportNesting(node.SourceLocation);
			return new ResolvedInvalidExpressionNode(node, targetType);
		}
		
		var visited = _visited.Count;
		_expectations.Push(new(targetType, false));
		IResolvedExpressionNode result;
		try
		{
			result = ((IExpressionNodeVisitor<IResolvedExpressionNode>)this).Visit(node);
			if (result.Type == NativeSymbols.Void)
				result = ReportVoidValue(result, targetType);
			else if (targetType is not null)
				result = CoerceToType(result, targetType);
		}
		finally
		{
			_expectations.Pop();
		}
		
		return KeepVisitedParts(result, visited);
	}
	
	private IResolvedExpressionNode KeepVisitedParts(IResolvedExpressionNode result, int visited)
	{
		if (RecordName is null)
			return result;
		
		if (result is ResolvedInvalidExpressionNode { Parts.IsEmpty: true } invalid && _visited.Count > visited)
			result = invalid.With([.._visited.Skip(visited)]);
		
		_visited.RemoveRange(visited, _visited.Count - visited);
		_visited.Add(result);
		return result;
	}
	
	private IResolvedExpressionNode ResolveExpected(TypeSymbol targetType, Func<IResolvedExpressionNode> resolve)
	{
		_expectations.Push(new(targetType, false));
		try
		{
			return CoerceToType(resolve(), targetType);
		}
		finally
		{
			_expectations.Pop();
		}
	}
	
	private IResolvedExpressionNode VisitDiscarded(IExpressionNode node)
	{
		_expectations.Push(new(null, false));
		var visited = _visited.Count;
		var result = KeepVisitedParts(((IExpressionNodeVisitor<IResolvedExpressionNode>)this).Visit(node), visited);
		_expectations.Pop();
		return result is ResolvedInterpolatedStringExpressionNode ? MaterializeAsDefault(result) : result;
	}
	
	private ResolvedInvalidExpressionNode ReportVoidValue(IResolvedExpressionNode node, TypeSymbol? type)
	{
		var function = node.Syntax is CallExpressionNode call ? call.Target : node.Syntax;
		var text = function switch
		{
			LambdaExpressionNode => "fun",
			VarExpressionNode or AccessExpressionNode => GetName(function),
			_ => string.Join(' ', function.SourceLocation.GetText().ToString()
				.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		};
		
		return Retain(node, Error(node.Syntax, $"'{text}' doesn't return a value", type));
	}
	
	private TypeSymbol GetMemberType(MemberSymbol member) =>
		_typePool.TryGetTypeOfMember(member, out var type) ? type : NativeSymbols.Invalid;
	
	private IEnumerable<string> GetVisibleSymbolNames() =>
		CurrentResolutionContext.GetAllSymbols().Select(static s => s.Name).ToOrderedSet();
	
	private static ResolvedInvalidExpressionNode Retain(IResolvedExpressionNode discarded,
		ResolvedInvalidExpressionNode error) => error.With([discarded]);
	
	private ResolvedInvalidExpressionNode Error(IExpressionNode node, Diagnostic diagnostic, TypeSymbol? type)
	{
		Diagnostics.Add(diagnostic);
		return new(node, type);
	}
	
	private ResolvedInvalidExpressionNode Error(IExpressionNode node, string message, TypeSymbol? type,
		ISyntaxNode? source = null) => Error(node, message, type, source?.SourceLocation ?? node.SourceLocation);
	
	private ResolvedInvalidExpressionNode Error(IExpressionNode node, string message, TypeSymbol? type,
		SourceLocation sourceLocation)
	{
		Diagnostics.Add(new(DiagnosticSeverity.Error, sourceLocation, message));
		return new(node, type);
	}
	
	private ResolvedInvalidExpressionNode Error(IExpressionNode node, DiagnosticText text, TypeSymbol? type,
		SourceLocation sourceLocation) => Error(node, text.At(sourceLocation), type);
	
	private static bool IsInvalid(TypeSymbol type) => type is InvalidType;
	private static bool AnyInvalid(params TypeSymbol[] types) => types.Any(IsInvalid);
	private static bool IsInvalid(IResolvedExpressionNode expression) => expression.Type is InvalidType;
	private static bool AnyInvalid(params IResolvedExpressionNode[] expressions) => expressions.Any(IsInvalid);
	
	private void RejectBuiltInName(Token name)
	{
		if (NativeSymbols.IsBuiltInName(name.Text))
			Diagnostics.Add(new(DiagnosticSeverity.Error, name.SourceLocation, $"Cannot use '{name.Text}' as a name"));
	}
	
	private FunctionInfo GetFunctionInfo(FunctionSymbol function) => _signatures.GetFunctionInfo(function);
	
	private FunctionInfo GetFunctionInfo(FunctionSymbol function, TypeSymbol owner,
		ImmutableArray<TypeSymbol> traitArguments = default) => _typePool.InstantiateFunction(GetFunctionInfo(function),
		_typePool.GetWitnessArguments(owner, function, traitArguments, function.DeclaredTypeParameters));
	
	private FunctionInfo GetFunctionInfo(MethodSymbol method, TypeSymbol owner) =>
		GetFunctionInfo(method.Function, owner, method.TraitArguments);
	
	private TypeSymbol RequireTypeArguments(TypeSymbol type, IExpressionNode node)
	{
		if (type is not NamedTypeSymbol { IsGenericDefinition: true } generic || node is IndexerExpressionNode)
			return type;
		
		if (_typePool.CompleteArguments(generic.TypeParameters, []) is { } arguments)
		{
			var instance = _typePool.Instantiate(generic, arguments);
			TrackTypeInstance(CurrentResolutionContext, instance, node.SourceLocation);
			return instance;
		}
		
		Diagnostics.Add(ResolutionContext.ReportGenericArgumentCount(node.SourceLocation, generic));
		return NativeSymbols.Invalid;
	}
	
	private enum CaseChoice
	{
		Case,
		Symbol,
		Ambiguous
	}
	
	private readonly record struct CallableResolution
	(
		ICallable Callable,
		CallableCost Cost,
		Conversion? ResultConversion,
		Conversion?[] ArgumentConversions
	);
	
	private const int VoidResultRank = 2;
	
	private readonly record struct CallableCost
	(
		int ResultRank,
		int DiscardCount,
		int ConversionCost,
		int Distance,
		int MaterializationCost,
		int ResultCost,
		int GenericRank
	) : IComparable<CallableCost>
	{
		public int CompareTo(CallableCost other)
		{
			var voidComparison = (ResultRank == VoidResultRank).CompareTo(other.ResultRank == VoidResultRank);
			if (voidComparison != 0)
				return voidComparison;
			
			var discardComparison = DiscardCount.CompareTo(other.DiscardCount);
			if (discardComparison != 0)
				return discardComparison;
			
			var conversionCostComparison = ConversionCost.CompareTo(other.ConversionCost);
			if (conversionCostComparison != 0)
				return conversionCostComparison;
			
			var materializationCostComparison = MaterializationCost.CompareTo(other.MaterializationCost);
			if (materializationCostComparison != 0)
				return materializationCostComparison;
			
			var distanceComparison = Distance.CompareTo(other.Distance);
			if (distanceComparison != 0)
				return distanceComparison;
			
			var resultRankComparison = ResultRank.CompareTo(other.ResultRank);
			if (resultRankComparison != 0)
				return resultRankComparison;
			
			var resultCostComparison = ResultCost.CompareTo(other.ResultCost);
			return resultCostComparison != 0 ? resultCostComparison : GenericRank.CompareTo(other.GenericRank);
		}
	}
	
	private readonly struct ResolutionSet
	{
		public static ResolutionSet None => default;
		public static ResolutionSet Single(CallableResolution resolution) => new(resolution);
		public static ResolutionSet Ambiguous(params IEnumerable<CallableResolution> resolutions) => new(resolutions);
		
		public int Count { get; }
		public bool IsAmbiguous => Count > 1;
		public bool HasResult => Count > 0;
		public CallableResolution this[int index] => _resolutions.IsDefaultOrEmpty ? default : _resolutions[index];
		
		private readonly ImmutableArray<CallableResolution> _resolutions;
		
		private ResolutionSet(params IEnumerable<CallableResolution> resolutions)
		{
			_resolutions = resolutions.ToImmutableArray();
			Count = _resolutions.Length;
		}
	}
	
	private sealed record CallShape
	(
		IReadOnlyList<TypeSymbol> Parameters,
		ImmutableArray<TypeParameterSymbol> Open,
		TypeSymbol? ReturnType,
		ImmutableArray<ParameterMode> Modes
	)
	{
		public IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol> Outer { get; init; } =
			new Dictionary<TypeParameterSymbol, TypeSymbol>();
		
		public IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol> Written { get; init; } =
			new Dictionary<TypeParameterSymbol, TypeSymbol>();
	}
	
	private sealed record LambdaAnnotations
	(
		ImmutableArray<TypeSymbol?> Types,
		TypeSymbol? ReturnType
	);
	
	private sealed class LambdaFrame(ResolutionContext outer, IStatementNode? holder)
	{
		public ResolutionContext Outer { get; } = outer;
		public IStatementNode? Holder { get; } = holder;
		public Dictionary<string, LocalVariableSymbol> Bindings { get; } = [];
		public List<(LocalVariableSymbol Binding, VarExpressionNode Use)> Captures { get; } = [];
	}
	
	private sealed class CapturedSymbol(string name, LambdaFrame frame) : Symbol(name)
	{
		public LambdaFrame Frame { get; } = frame;
		public Symbol? Outer => Frame.Outer.ResolveNear(Name);
	}
	
	private readonly record struct Redirection
	(
		DiagnosticList List,
		List<Diagnostic>? Previous,
		List<Diagnostic> Captured
	);
	
	private sealed class Checkpoint(int journalLength, List<Redirection> redirections)
	{
		public int JournalLength { get; } = journalLength;
		public List<Redirection> Redirections { get; } = redirections;
		
		public bool HasErrors => FindError() is not null;
		
		public Diagnostic? FindError() => Redirections
			.SelectMany(static redirection => redirection.Captured)
			.FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
	}
	
	private readonly record struct TypeArgumentList
	(
		ImmutableArray<TypeSymbol> Types,
		ImmutableArray<SourceLocation> Locations,
		SourceLocation Location
	)
	{
		public SourceLocation Locate(int index) => index < Locations.Length ? Locations[index] : Location;
	}
	
	private static string DescribeInstantiated(Symbol owner) => owner switch
	{
		FunctionSymbol { Property: { ContainingType: { } type } property } => $"{type.Name}.{property.Name}",
		FunctionSymbol { Property: { } property } => property.Name,
		_ => owner.Name
	};
	
	private readonly record struct Instantiation
	(
		(Symbol Owner, TypeParameterSymbol Parameter) From,
		(Symbol Owner, TypeParameterSymbol Parameter) To,
		bool IsExpansive,
		SourceLocation Location
	)
	{
		public ErrorContainment.Owner ErrorOwner { get; init; }
	}
	
	private ErrorContainment.Owner CurrentOwner => Containment?.Current ?? default;
	
	private ErrorContainment.Scope Own(ErrorContainment.Owner owner)
	{
		Containment?.Enter(owner);
		return new(Containment);
	}
	
	private ErrorContainment.Scope Own(Symbol symbol)
	{
		Containment?.Enter(_signatures.GetDeclaration(symbol));
		return new(Containment);
	}
	
	private readonly record struct CallForm(int Omitted, TypeSymbol? Element, int Packed);
	
	private static ImmutableArray<TypeSymbol> Expand(ImmutableArray<TypeSymbol> parameters, CallForm? form)
	{
		if (form is not { } shape)
			return parameters;
		
		var fixedCount = parameters.Length - (shape.Element is null ? 0 : 1);
		return
		[
			..parameters[..(fixedCount - shape.Omitted)],
			..shape.Element is { } element ? Enumerable.Repeat(element, shape.Packed) : []
		];
	}
	
	private sealed class FunctionCallable(FunctionInfo info, CallForm? form = null) : ICallable
	{
		public FunctionInfo Info { get; } = info;
		public CallForm? Form { get; } = form;
		public bool IsGeneric { get; init; }
		public int StandInCount { get; init; }
		public int DiscardCount { get; init; }
		public ImmutableArray<TypeSymbol> ParameterTypes { get; } = Expand(info.Signature.ParameterTypes, form);
		public TypeSymbol ReturnType => Info.Signature.ReturnType;
		public bool IsVariadic => Info.Signature.IsVariadic;
		public bool HasVariadicParameter => Info.Signature.HasVariadicParameter;
		public ParameterMode GetMode(int index) => Info.Signature.GetMode(Unpack(index));
		public string? GetParameterName(int index) => Info.Symbol.Parameters[Unpack(index)].WrittenName;
		
		private int Unpack(int index) =>
			Form is null ? index : Math.Min(index, Info.Signature.ParameterTypes.Length - 1);
	}
	
	private sealed class FunctionTypeCallable(FunctionType type, CallForm? form = null) : ICallable
	{
		public FunctionType Type { get; } = type;
		public CallForm? Form { get; } = form;
		public ImmutableArray<TypeSymbol> ParameterTypes { get; } = Expand(type.ParameterTypes, form);
		public TypeSymbol ReturnType => Type.ReturnType;
		public bool IsVariadic => Type.IsVariadic;
		public bool HasVariadicParameter => Type.HasVariadicParameter;
		
		public ParameterMode GetMode(int index) => ParameterMode.Value;
	}
	
	private sealed class ConversionCallable(FunctionInfo info, TypeSymbol target) : ICallable
	{
		public FunctionInfo Info { get; } = info;
		public ImmutableArray<TypeSymbol> ParameterTypes => Info.Signature.ParameterTypes;
		public TypeSymbol ReturnType { get; } = target;
		public ParameterMode GetMode(int index) => Info.Signature.GetMode(index);
	}
	
	private sealed class FieldsCallable(ImmutableArray<TypeSymbol> fields, TypeSymbol record) : ICallable
	{
		public ImmutableArray<TypeSymbol> ParameterTypes { get; } = fields;
		public TypeSymbol ReturnType { get; } = record;
		public ParameterMode GetMode(int index) => ParameterMode.Value;
	}
	
	private sealed class ReceiverCallable(FunctionInfo info, TypeSymbol type, CallForm? form = null) : ICallable
	{
		public FunctionInfo Info { get; } = info;
		public CallForm? Form { get; } = form;
		public bool IsGeneric { get; init; }
		public int StandInCount { get; init; }
		public int DiscardCount { get; init; }
		
		public ImmutableArray<TypeSymbol> ParameterTypes { get; } =
			Expand([..info.Signature.ParameterTypes.Skip(1)], form); // Skip implicit self
		
		public TypeSymbol ReturnType { get; } = type;
		public bool HasVariadicParameter => Info.Signature.HasVariadicParameter;
		public ParameterMode GetMode(int index) => Info.Signature.GetMode(Unpack(index) + 1);
		
		public string? GetParameterName(int index) => Info.Symbol.Parameters[Unpack(index) + 1].WrittenName;
		
		private int Unpack(int index) =>
			Form is null ? index : Math.Min(index, Info.Signature.ParameterTypes.Length - 2);
	}
}

public interface ICallable
{
	ImmutableArray<TypeSymbol> ParameterTypes { get; }
	TypeSymbol ReturnType { get; }
	bool IsVariadic => false;
	bool HasVariadicParameter => false;
	bool IsGeneric => false;
	int StandInCount => 0;
	int DiscardCount => 0;
	bool Accepts(IReadOnlyList<IResolvedExpressionNode> arguments) => true;
	ParameterMode GetMode(int index) => ParameterMode.Value;
	string? GetParameterName(int index) => null;
}