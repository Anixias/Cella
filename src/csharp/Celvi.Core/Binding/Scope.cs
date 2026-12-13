using Celvi.Core.Symbols;

namespace Celvi.Core.Binding;

public sealed class Scope
{
	public static Scope Empty { get; } = new(null, "", null);
	
	public IEnumerable<Symbol> Symbols => GetChain().Where(static symbol => symbol is not LabelSymbol);
	public IEnumerable<LabelSymbol> Labels => GetChain().OfType<LabelSymbol>();
	
	private readonly Scope? _parent;
	private readonly string _name;
	private readonly Symbol? _symbol;
	
	private Scope(Scope? parent, string name, Symbol? symbol)
	{
		_parent = parent;
		_name = name;
		_symbol = symbol;
	}
	
	public Scope With(string name, Symbol symbol) => new(this, name, symbol);
	
	public Scope With(Symbol? symbol) =>
		symbol is null || symbol is not LabelSymbol && symbol.Name == "_" ? this : With(symbol.Name, symbol);
	
	public Scope With(IEnumerable<Symbol?> symbols) =>
		symbols.Aggregate(this, static (scope, symbol) => scope.With(symbol));
	
	public Symbol? Resolve(string name)
	{
		for (var scope = this; scope is not null; scope = scope._parent)
		{
			if (scope._symbol is not (null or LabelSymbol) && scope._name == name)
				return scope._symbol;
		}
		
		return null;
	}
	
	public LabelSymbol? ResolveLabel(string name) => Labels.FirstOrDefault(label => label.Name == name);
	
	private IEnumerable<Symbol> GetChain()
	{
		for (var scope = this; scope is not null; scope = scope._parent)
		{
			if (scope._symbol is { } symbol)
				yield return symbol;
		}
	}
}
