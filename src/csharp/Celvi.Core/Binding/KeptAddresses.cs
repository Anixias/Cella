using System.Collections.Immutable;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed class KeptAddresses
{
	private readonly OrderedDictionary<FunctionSymbol, Body> _bodies = [];
	private readonly HashSet<FunctionSymbol> _pending = [];
	
	public void RecordBody(FunctionSymbol function, IResolvedStatementNode statement)
	{
		if (FindBody(function) is { } body)
			body.Statements = statement is ResolvedBlockStatementNode block ? block.Statements : [statement];
	}
	
	public void RecordReturn(FunctionSymbol function, IResolvedExpressionNode? value) =>
		FindBody(function)?.Returns.Add(value);
	
	public void RecordStore(FunctionSymbol function, ResolvedAssignmentExpressionNode store,
		List<Diagnostic> diagnostics)
	{
		if (FindBody(function) is not { } body)
			return;
		
		if (FindReceiverField(function, store.Left) is { } field)
			body.Stores.Add(new(field, store, diagnostics));
		else
			RecordWritable(function, store.Left);
	}
	
	public void RecordWritable(FunctionSymbol function, IResolvedExpressionNode place)
	{
		if (FindBody(function) is { } body && IsReceiver(function, FindRoot(place)))
			body.LendsReceiver = true;
	}
	
	public void Complete()
	{
		_pending.UnionWith(_bodies.Keys.Where(HoldsParameters));
		foreach (var function in _bodies.Keys)
			GetKeptParameters(function);
	}
	
	public IEnumerable<(IResolvedExpressionNode Address, List<Diagnostic> Diagnostics)> FindStoredLocals() =>
		_bodies.Values
			.SelectMany(static body => body.FinalStores)
			.SelectMany(store => FindLocals(store.Node.Right).Select(address => (address, store.Diagnostics)));
	
	public IEnumerable<IResolvedExpressionNode> FindLocals(IResolvedExpressionNode value) =>
		FindKept(value)
			.Where(static kept => kept.IsAddress && IsLocalStorage(kept.Node))
			.Select(static kept => kept.Source);
	
	private Body? FindBody(FunctionSymbol function)
	{
		if (!HoldsParameters(function) && !function.Parameters.Any(IsWritableReceiver))
			return null;
		
		if (!_bodies.TryGetValue(function, out var body))
			_bodies[function] = body = new();
		
		return body;
	}
	
	private ImmutableArray<ParameterSymbol> GetKeptParameters(FunctionSymbol function)
	{
		if (_pending.Remove(function))
			function.KeptParameters = FindKeptParameters(function, _bodies[function]);
		
		return function.KeptParameters;
	}
	
	private ImmutableArray<ParameterSymbol> FindKeptParameters(FunctionSymbol function, Body body)
	{
		if (function.Kind != FunctionKind.Constructor)
			return body.Returns.Count == 0
				? []
				:
				[
					..body.Returns.Select(value => value is null ? [] : FindParameters(function, value))
						.Aggregate(static (first, second) => first.Intersect(second))
				];
		
		if (body.Returns.Count > 0)
			return [];
		
		var statements = body.Statements.OfType<ResolvedExpressionStatementNode>()
			.Select(static statement => statement.Expression)
			.ToHashSet();
		
		return
		[
			..body.FinalStores
				.Where(store => statements.Contains(store.Node))
				.SelectMany(store => FindParameters(function, store.Node.Right))
				.ToOrderedSet()
		];
	}
	
	private IEnumerable<ParameterSymbol> FindParameters(FunctionSymbol function, IResolvedExpressionNode value) =>
		FindKept(value)
			.Where(static kept => kept.IsAddress || kept.Node is ResolvedVarExpressionNode)
			.Select(static kept => (Parameter: FindRoot(kept.Node) as ParameterSymbol, kept.IsAddress))
			.Where(kept => kept.Parameter is { } parameter && function.Parameters.Contains(parameter) &&
			               parameter.Mode != ParameterMode.Value == kept.IsAddress)
			.Select(static kept => kept.Parameter!);
	
	private IEnumerable<Kept> FindKept(IResolvedExpressionNode value) => value switch
	{
		ResolvedVarExpressionNode => [new(value, value, false)],
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpAt } address =>
			[new(address.Operand, address, true)],
		ResolvedFStrExpressionNode { Text: { } text } template => [new(text, template, true)],
		ResolvedFStrExpressionNode { Values.IsEmpty: false } template => [new(template, template, true)],
		ResolvedConversionExpressionNode { Type: not IntegerType } conversion => FindKept(conversion.Source),
		ResolvedOwnExpressionNode owned => FindKept(owned.Value),
		ResolvedMatchExpressionNode match => match.Arms.SelectMany(arm =>
			FindKept(arm.Value)
				.Select(kept => PointsIntoInput(kept, arm) ? new(match.Value, kept.Source, true) : kept)),
		ResolvedRecordExpressionNode record => record.Fields.SelectMany(field => FindKept(field.Value)),
		ResolvedEnumCaseExpressionNode enumCase => enumCase.Payload.SelectMany(FindKept),
		ResolvedArrayExpressionNode array => array.Values.SelectMany(FindKept),
		ResolvedConstructorCallExpressionNode call => FindKept(call.Function.Symbol, call.Arguments, 1),
		ResolvedFunctionCallExpressionNode { IsConversion: true } call =>
			FindKept(call.Function.Symbol, call.Arguments, 0),
		_ => []
	};
	
	private IEnumerable<Kept> FindKept(FunctionSymbol function, ImmutableArray<IResolvedExpressionNode> arguments,
		int offset)
	{
		foreach (var parameter in GetKeptParameters(function))
		{
			var index = function.Parameters.IndexOf(parameter) - offset;
			if (index < 0 || index >= arguments.Length)
				continue;
			
			var argument = arguments[index];
			if (parameter.Mode == ParameterMode.Value)
			{
				foreach (var kept in FindKept(argument))
					yield return kept;
				
				continue;
			}
			
			var place = argument is ResolvedMutArgumentExpressionNode lent ? lent.Place : argument;
			yield return new(place, place, true);
		}
	}
	
	private static bool PointsIntoInput(Kept kept, ResolvedMatchExpressionArm arm) => kept is
	{
		IsAddress: false,
		Node: ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsPointerBinding: true } binding }
	} && arm.Patterns.Any(pattern => pattern.AllBindings.Contains(binding));
	
	private static FieldSymbol? FindReceiverField(FunctionSymbol function, IResolvedExpressionNode place) =>
		place is ResolvedAccessExpressionNode
		{
			Member: FieldSymbol field, Target: ResolvedVarExpressionNode or ResolvedUnaryOpExpressionNode
		} access && IsReceiver(function, FindRoot(access.Target))
			? field
			: null;
	
	private static bool HoldsParameters(FunctionSymbol function) =>
		function.Trait is null && (function.Kind == FunctionKind.Constructor || function.IsConversion);
	
	private static bool IsWritableReceiver(ParameterSymbol parameter) =>
		parameter is { Mode: ParameterMode.Mut, IsDestructorSelf: false };
	
	private static bool IsReceiver(FunctionSymbol function, Symbol? symbol) =>
		symbol is ParameterSymbol parameter && IsWritableReceiver(parameter) && function.Parameters.Contains(parameter);
	
	private static bool IsLocalStorage(IResolvedExpressionNode place) => FindRoot(place) switch
	{
		LocalVariableSymbol local => local is { IsAlias: false, IsMutBinding: false, IsConstant: false },
		ParameterSymbol parameter => parameter is { Mode: ParameterMode.Value, IsDestructorSelf: false },
		_ => place is ResolvedTemporaryExpressionNode or ResolvedFStrExpressionNode
			or ResolvedFunctionCallExpressionNode { PlaceOperator: null } or ResolvedIndirectCallExpressionNode
	};
	
	private static Symbol? FindRoot(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode variable => variable.Symbol,
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode { Symbol: ParameterSymbol { Mode: not ParameterMode.Value } self }
		} => self,
		ResolvedAccessExpressionNode { Member: FieldSymbol, Target: { Type: not PointerType } target } =>
			FindRoot(target),
		ResolvedIndexerExpressionNode { Target: { Type: ArrayType } target } => FindRoot(target),
		_ => null
	};
	
	private readonly record struct Kept(IResolvedExpressionNode Node, IResolvedExpressionNode Source, bool IsAddress);
	
	private sealed record FieldStore
	(
		FieldSymbol Field,
		ResolvedAssignmentExpressionNode Node,
		List<Diagnostic> Diagnostics
	);
	
	private sealed class Body
	{
		public ImmutableArray<IResolvedStatementNode> Statements { get; set; } = [];
		public List<IResolvedExpressionNode?> Returns { get; } = [];
		public List<FieldStore> Stores { get; } = [];
		public bool LendsReceiver { get; set; }
		
		public IEnumerable<FieldStore> FinalStores => LendsReceiver
			? []
			: Stores.GroupBy(static store => store.Field)
				.Where(static stores => stores.Count() == 1)
				.Select(static stores => stores.First())
				.Where(static store => store.Node.Operation is null);
	}
}