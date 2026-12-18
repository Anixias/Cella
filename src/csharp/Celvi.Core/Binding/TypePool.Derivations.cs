using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;

namespace Celvi.Core.Binding;

public sealed partial class TypePool
{
	private static readonly Dictionary<TypeParameterSymbol, TypeSymbol> _known = [];
	[ThreadStatic] private static HashSet<TypeDerivation>? matching;
	
	public TypeSymbol SubstituteKnown(TypeSymbol type) => Substitute(type, _known);
	
	private static bool ContainsDerived(TypeSymbol type) =>
		ContainsTypeParameters(type) &&
		FindTypeParameters(type).Any(static parameter => parameter.Derivation is { Subject: not null });
	
	public Dictionary<TypeParameterSymbol, TypeSymbol> ExtendCopy(
		IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>? outer, MetadataLoop loop, MetadataItem item)
	{
		var map = outer?.ToDictionary() ?? [];
		if (item.Type is { } itemType)
		{
			map[loop.ItemType] = itemType;
			foreach (var narrowed in loop.Narrowed)
				map[narrowed] = itemType;
		}
		
		if (item.ValueType is { } valueType)
			map[loop.ValueType] = valueType;
		
		foreach (var instantiation in loop.Instantiations)
		{
			if (item.Function is not { } function ||
			    InstantiateItem(SubstituteOuter(loop.Described), function,
				    [..instantiation.Arguments.Select(SubstituteOuter)]) is not { } instance)
				continue;
			
			var instanceType = GetListedFunctionType(instance);
			map[instantiation.StandIn] = instanceType;
			foreach (var narrowed in instantiation.Narrowed)
				map[narrowed] = instanceType;
		}
		
		var attributes = GetItemAttributes(item, null)
			.Select(static attribute => (ImmutableArray<TypeSymbol>)[attribute.Type])
			.ToList();
		
		foreach (var derivation in loop.Derivations)
		{
			if (MatchDerivation(derivation, attributes, map) is not { } bindings)
				continue;
			
			foreach (var (parameter, argument) in bindings)
				map[parameter] = argument;
		}
		
		return map;
		
		TypeSymbol SubstituteOuter(TypeSymbol type) => outer is null ? type : Substitute(type, outer);
	}
	
	private TypeSymbol? Derive(TypeParameterSymbol parameter, IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol> map)
	{
		if (parameter.Derivation is not { Subject: { } subject } derivation || matching?.Contains(derivation) == true ||
		    Substitute(subject, map) is var concrete && ContainsTypeParameters(concrete))
			return null;
		
		var candidates = derivation switch
		{
			{ Source: DerivationSource.Attribute } => GetAttributes(concrete)
				.Select(static attribute => (ImmutableArray<TypeSymbol>)[attribute.Type]),
			{ Pattern: TraitType trait } => FindConformances(concrete)
				.Where(conformance => conformance.Trait == trait.Trait)
				.Select(conformance => GetConformanceArguments(conformance, concrete)),
			_ => [[concrete]]
		};
		
		return MatchDerivation(derivation, candidates, map)?.GetValueOrDefault(parameter);
	}
	
	private Dictionary<TypeParameterSymbol, TypeSymbol>? MatchDerivation(TypeDerivation derivation,
		IEnumerable<ImmutableArray<TypeSymbol>> candidates, IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol> map)
	{
		var own = map.ToDictionary();
		foreach (var variable in derivation.Variables)
			own[variable] = variable;
		
		var pattern = Substitute(derivation.Pattern, own);
		ImmutableArray<TypeSymbol> parts = pattern is TraitType trait ? trait.Arguments : [pattern];
		var variables = derivation.Variables.ToOrderedSet();
		matching ??= [];
		if (!matching.Add(derivation))
			return null;
		
		try
		{
			foreach (var candidate in candidates)
			{
				var bindings = new Dictionary<TypeParameterSymbol, TypeSymbol>();
				if (candidate.Length == parts.Length && TryUnify(parts, candidate, variables, bindings) &&
				    variables.All(bindings.ContainsKey))
					return bindings;
			}
			
			return null;
		}
		finally
		{
			matching.Remove(derivation);
		}
	}
	
	private bool HoldsDerived(TypeSymbol? tested, IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>? map)
	{
		if (tested is null)
			return true;
		
		map ??= _known;
		foreach (var derived in FindDerived(tested))
		{
			if (SubstituteParameter(derived, map) is var value && value == derived ||
			    FindConstraintViolation(derived, value, map) is not null)
				return false;
		}
		
		return true;
	}
	
	private OrderedSet<TypeParameterSymbol> FindDerived(TypeSymbol tested)
	{
		var found = new OrderedSet<TypeParameterSymbol>();
		var pending = new Queue<TypeSymbol>([tested]);
		while (pending.TryDequeue(out var type))
		{
			foreach (var parameter in FindTypeParameters(type))
			{
				if (parameter != type && (parameter.Derivation is null || !found.Add(parameter)))
					continue;
				
				foreach (var bound in GetBounds(parameter))
					pending.Enqueue(bound);
				
				foreach (var shape in parameter.Shapes)
					pending.Enqueue(shape);
			}
		}
		
		return found;
	}
	
	private ImmutableArray<AttributeValue> GetItemAttributes(MetadataItem? item, TypeSymbol? owner) => item switch
	{
		{ Field: { } field } => GetAttributes(field),
		{ Case: { } enumCase } => GetAttributes(enumCase),
		{ Declaration: { } declaration } => GetAttributes(declaration),
		_ when owner is not null => GetAttributes(owner),
		_ => []
	};
}