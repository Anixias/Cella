using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private sealed record TestNames
	(
		ImmutableArray<TypeParameterSymbol> Named,
		Dictionary<Token, TypeParameterSymbol> Discarded,
		ImmutableArray<(TypeParameterSymbol Parameter, TypeParameterNode Node)> Constrained
	)
	{
		public IEnumerable<TypeParameterSymbol> All => Named.Concat(Discarded.Values);
	}
	
	private TestNames DeclareTestNames(IEnumerable<ITypeNode> types, ImmutableArray<TypeParameterNode> declared)
	{
		var named = new List<TypeParameterSymbol>();
		var discards = new Dictionary<Token, TypeParameterSymbol>();
		var constrained = new List<(TypeParameterSymbol, TypeParameterNode)>();
		foreach (var node in declared.Concat(TypeParameterNode.CollectDeclared(declared)))
		{
			var parameter = Declare(node.Identifier, SymbolCollector.GetConstraintKeywords(node));
			constrained.Add((parameter, node));
		}
		
		var known = named.Select(static parameter => parameter.Name).ToHashSet();
		foreach (var name in types.SelectMany(TypeParameterNode.CollectBareNames)
			         .Concat(TypeParameterNode.CollectBareNames(declared)))
		{
			if (name.IsDiscard || known.Add(name.Text) && CurrentResolutionContext.Resolve(name.Text) is null)
				Declare(name, []);
		}
		
		return new([..named], discards, [..constrained]);
		
		TypeParameterSymbol Declare(Token name, IEnumerable<Token> keywords)
		{
			var parameter = new TypeParameterSymbol(name.Text, keywords) { IsImplicit = true, Definition = name };
			if (name.IsDiscard)
				discards[name] = parameter;
			else
				named.Add(parameter);
			
			return parameter;
		}
	}
	
	private T WithTestNames<T>(TestNames names, Func<T> resolve)
	{
		if (!names.All.Any())
			return resolve();
		
		var context = CurrentResolutionContext;
		_resolutionContexts.Push(context with
		{
			ScopedTypes = [..context.ScopedTypes.IsDefault ? [] : context.ScopedTypes, ..names.Named],
			Discards = names.Discarded
		});
		
		try
		{
			foreach (var (parameter, node) in names.Constrained)
				ApplyConstraints(parameter, node, null);
			
			return resolve();
		}
		finally
		{
			_resolutionContexts.Pop();
		}
	}
	
	private void AssignDerivations(TestNames names,
		IEnumerable<(TypeSymbol Pattern, TypeSymbol? Subject, DerivationSource Source)> primary, MetadataLoop? loop)
	{
		var pending = names.All.ToOrderedSet();
		foreach (var (pattern, subject, source) in primary)
			Assign(pattern, subject, source);
		
		var progress = true;
		while (progress && pending.Count > 0)
		{
			progress = false;
			foreach (var parameter in names.All.Where(static parameter => parameter.Derivation is not null))
			{
				foreach (var bound in _typePool.GetBounds(parameter).Concat(parameter.Shapes))
					progress |= Assign(bound, parameter, DerivationSource.Conformance);
			}
		}
		
		return;
		
		bool Assign(TypeSymbol pattern, TypeSymbol? subject, DerivationSource source)
		{
			ImmutableArray<TypeParameterSymbol> variables =
				[..TypePool.FindTypeParameters(pattern).Where(pending.Contains).Distinct()];
			
			if (variables.IsEmpty)
				return false;
			
			var derivation = new TypeDerivation(source, subject, pattern, variables);
			if (subject is null)
				loop!.Derivations.Add(derivation);
			
			foreach (var variable in variables)
			{
				variable.Derivation = derivation;
				pending.Remove(variable);
			}
			
			return true;
		}
	}
}