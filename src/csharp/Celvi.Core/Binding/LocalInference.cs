using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed class OpenLocal
(
	ISyntaxNode declaration,
	Token identifier,
	IExpressionNode initializer,
	ResolutionContext context
)
{
	public ISyntaxNode Declaration { get; } = declaration;
	public Token Identifier { get; } = identifier;
	public IExpressionNode Initializer { get; } = initializer;
	public ResolutionContext Context { get; } = context;
	public IResolvedExpressionNode? Value { get; init; }
	public bool IsCaseName { get; init; }
	public bool NeedsTarget { get; init; }
	public bool IsCounter { get; init; }
	public OpenLocal? Owner { get; init; }
	public LambdaArgument? Lambda { get; init; }
	public ImmutableArray<BigInteger> Lengths { get; init; } = [];
	public Dictionary<Expectation, Resolution> Reads { get; } = [];
	public Dictionary<int, OpenLocal> Elements { get; } = [];
	public TrackedLocal Tracked => new(Owner ?? this, Lengths);
}

public readonly record struct Expectation(TypeSymbol? Type, bool IsHint)
{
	public ImmutableArray<TypeParameterSymbol> Open { get; init; } = [];
}

public readonly record struct LambdaArgument
(
	IExpressionNode Node,
	LambdaExpressionNode Syntax,
	ResolutionContext Context
);

public readonly record struct Resolution(IResolvedExpressionNode Value, Diagnostic? Error);

public readonly record struct TrackedLocal(OpenLocal Local, ImmutableArray<BigInteger> Lengths)
{
	public bool IsWhole => Lengths.IsEmpty;
}

public readonly record struct OpenAddress(OpenLocal Local, bool IsReadOnly);

public enum LocalUseKind
{
	Read,
	Write,
	Cast,
	Link,
	Literal
}

public readonly record struct LocalUse(OpenLocal Local, LocalUseKind Kind, TypeSymbol? Type, OpenLocal? Other);

public readonly record struct LocalSettlement
(
	IReadOnlyDictionary<ISyntaxNode, Expectation> Types,
	IReadOnlyList<(OpenLocal Local, ImmutableArray<TypeSymbol> Types)> Conflicts
);

public sealed class LocalSurvey
{
	private readonly List<OpenLocal> _declared = [];
	private readonly Dictionary<ISyntaxNode, OpenLocal> _locals = [];
	private readonly Dictionary<LocalVariableSymbol, OpenLocal> _symbols = [];
	private readonly Dictionary<IResolvedExpressionNode, OpenLocal> _places = [];
	private readonly Dictionary<LocalVariableSymbol, OpenAddress> _addresses = [];
	private readonly Dictionary<IResolvedExpressionNode, ImmutableArray<TrackedLocal>> _tracked = [];
	private readonly HashSet<IResolvedExpressionNode> _defaulted = [];
	private readonly List<LocalUse> _uses = [];
	private readonly HashSet<ArrayExpressionNode> _openRows = [];
	
	public Dictionary<(ResolvedMatchExpressionNode Match, TypeSymbol? Type, bool IsCoerced), Resolution> Matches
	{
		get;
	} =
		[];
	
	public bool IsSettled => _locals.Count == 0 && _openRows.Count == 0;
	
	public bool MarkRow(ArrayExpressionNode row, bool isOpen) => isOpen ? _openRows.Add(row) : _openRows.Remove(row);
	
	public OpenLocal Declare(OpenLocal local)
	{
		if (_locals.TryGetValue(local.Declaration, out var existing))
			return existing;
		
		_declared.Add(local);
		_locals[local.Declaration] = local;
		return local;
	}
	
	public void Bind(LocalVariableSymbol symbol, OpenLocal local) => _symbols[symbol] = local;
	
	public OpenLocal? Find(Token name) => _declared.Find(local => local.Identifier == name);
	
	public void Bind(IResolvedExpressionNode place, OpenLocal local) => _places[place] = local;
	
	public void Bind(LocalVariableSymbol pointer, OpenAddress address) => _addresses[pointer] = address;
	
	public OpenAddress? FindAddress(LocalVariableSymbol pointer) =>
		_addresses.TryGetValue(pointer, out var address) ? address : null;
	
	public OpenLocal? Find(LocalVariableSymbol symbol) => _symbols.GetValueOrDefault(symbol);
	
	public OpenLocal? Find(IResolvedExpressionNode place) => place is ResolvedVarExpressionNode
	{
		Symbol: LocalVariableSymbol local
	}
		? Find(local)
		: _places.GetValueOrDefault(place);
	
	public void Track(IResolvedExpressionNode node, IEnumerable<TrackedLocal> locals)
	{
		var all = GetTracked(node).Union(locals).ToImmutableArray();
		if (!all.IsEmpty)
			_tracked[node] = all;
	}
	
	public ImmutableArray<TrackedLocal> GetTracked(IResolvedExpressionNode node) =>
		_tracked.GetValueOrDefault(node, []);
	
	public IResolvedExpressionNode Copy(IResolvedExpressionNode node)
	{
		var copy = (IResolvedExpressionNode)MemberwiseClone(node);
		Track(copy, GetTracked(node));
		return copy;
	}
	
	[UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(MemberwiseClone))]
	private static extern object MemberwiseClone(object node);
	
	public void MarkDefaulted(IResolvedExpressionNode node) => _defaulted.Add(node);
	
	public bool IsDefaulted(IResolvedExpressionNode node) => _defaulted.Contains(node);
	
	public void Add(LocalUse use) => _uses.Add(use);
	
	public void RemoveLast() => _uses.RemoveAt(_uses.Count - 1);
	
	public LocalSettlement Settle(Func<TypeSymbol, TypeSymbol, bool> converts, Func<TypeSymbol, TypeSymbol, bool> casts,
		Func<OpenLocal, TypeSymbol, bool> accepts)
	{
		var parents = _declared.ToDictionary(static local => local, static local => local);
		foreach (var use in _uses.Where(static use => use.Kind == LocalUseKind.Link))
			parents[FindRoot(parents, use.Local)] = FindRoot(parents, use.Other!);
		
		var types = new Dictionary<ISyntaxNode, Expectation>();
		var conflicts = new List<(OpenLocal, ImmutableArray<TypeSymbol>)>();
		var uses = _uses
			.Where(use => parents.ContainsKey(use.Local))
			.ToLookup(use => FindRoot(parents, use.Local));
		
		foreach (var group in _declared.GroupBy(local => FindRoot(parents, local)))
		{
			var groupUses = uses[group.Key].ToList();
			var isCounter = group.Any(static local => local.IsCounter);
			var reads = FindTypes(groupUses, LocalUseKind.Read, isCounter);
			var writes = FindTypes(groupUses, LocalUseKind.Write, isCounter);
			var targets = FindTypes(groupUses, LocalUseKind.Cast, false);
			var choice = Choose(reads, writes, type => group.All(member => accepts(member, type)),
				type => targets.Where(target => !casts(type, target)).ToList(), converts, out var conflicting);
			
			if (choice is null && conflicting.IsDefault && group.All(static member => member.Initializer is
				    UndefExpressionNode) && FindTypes(groupUses, LocalUseKind.Literal, isCounter) is [var literal, ..])
				choice = literal;
			
			if (choice is null && conflicting.IsDefault)
				continue;
			
			var isExact = writes.Count > 0 || choice is FunctionType { IsExternal: true };
			foreach (var member in group)
			{
				types[member.Declaration] = new(choice ?? NativeSymbols.Invalid, member.Lambda is not null && !isExact);
				if (!conflicting.IsDefault)
					conflicts.Add((member, conflicting));
			}
		}
		
		return new(types, conflicts);
	}
	
	private static OrderedSet<TypeSymbol> FindTypes(IEnumerable<LocalUse> uses, LocalUseKind kind,
		bool isCounter) => uses
		.Where(use => use.Kind == kind)
		.Select(static use => use.Type!)
		.Where(static type => type is not DynType)
		.Where(type => !isCounter || type is IntegerType)
		.ToOrderedSet();
	
	private static TypeSymbol? Choose(OrderedSet<TypeSymbol> reads, OrderedSet<TypeSymbol> writes,
		Func<TypeSymbol, bool> accepts, Func<TypeSymbol, List<TypeSymbol>> findUncastable,
		Func<TypeSymbol, TypeSymbol, bool> converts, out ImmutableArray<TypeSymbol> conflicting)
	{
		conflicting = default;
		if (reads.Count > 0)
		{
			var roots = reads.Where(root => reads.All(other => other == root || converts(root, other))).ToList();
			if (roots.Count > 1)
				roots = roots.Where(root => findUncastable(root).Count == 0).ToList();
			
			if (roots is not [var root])
			{
				conflicting = [..reads];
				return null;
			}
			
			if (findUncastable(root) is [_, ..] uncastable)
			{
				conflicting = [root, ..uncastable];
				return null;
			}
			
			if (writes.FirstOrDefault(write => write != root && !converts(write, root)) is { } stray)
			{
				conflicting = [root, stray];
				return null;
			}
			
			return root;
		}
		
		var candidates = writes.Where(accepts).ToList();
		if (candidates.Count == 0)
			return null;
		
		var sinks = candidates.Where(sink => writes.All(other => other == sink || converts(other, sink))).ToList();
		if (sinks.Count > 1)
			sinks = sinks.Where(sink => findUncastable(sink).Count == 0).ToList();
		
		if (sinks is not [var sink])
		{
			conflicting = [..writes];
			return null;
		}
		
		if (findUncastable(sink) is [_, ..] stuck)
		{
			conflicting = [sink, ..stuck];
			return null;
		}
		
		return sink;
	}
	
	private static OpenLocal FindRoot(Dictionary<OpenLocal, OpenLocal> parents, OpenLocal local)
	{
		while (parents[local] != local)
			local = parents[local] = parents[parents[local]];
		
		return local;
	}
}