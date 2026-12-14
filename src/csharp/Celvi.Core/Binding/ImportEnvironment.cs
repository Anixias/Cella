using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed class ImportUse(ImportExpression import, Token? name)
{
	public ImportExpression Import { get; } = import;
	public Token? Name { get; } = name;
}

public sealed class ImportEnvironment
(
	IEnumerable<Symbol> importedSymbols,
	IEnumerable<Symbol> explicitSymbols,
	IEnumerable<Symbol> hiddenSymbols,
	IEnumerable<ModuleSymbol> activatedModules,
	IReadOnlyCollection<(Symbol Symbol, ImportUse Use)> sources,
	IReadOnlyCollection<(ModuleSymbol Module, ImportUse Use)> moduleSources
)
{
	private readonly ImmutableHashSet<ModuleSymbol> _activatedModules = activatedModules.ToImmutableHashSet();
	private readonly ILookup<Symbol, ImportUse> _sources = sources.ToLookup(static s => s.Symbol, static s => s.Use);
	
	private readonly ILookup<ModuleSymbol, ImportUse> _moduleSources =
		moduleSources.ToLookup(static s => s.Module, static s => s.Use);
	
	private readonly OrderedSet<ImportUse> _uses = sources.Select(static s => s.Use)
		.Concat(moduleSources.Select(static s => s.Use))
		.ToOrderedSet();
	
	private readonly HashSet<ImportUse> _used = [];
	
	public bool Activates(ModuleSymbol module)
	{
		if (!_activatedModules.Contains(module))
			return false;
		
		MarkUsed(_moduleSources[module]);
		return true;
	}
	
	public IEnumerable<Symbol> ImportedSymbols => _importedSymbols.Values.SelectMany(static symbols => symbols);
	
	private readonly OrderedTable<string, ImmutableArray<Symbol>> _importedSymbols = importedSymbols
		.ToOrderedSet()
		.GroupBy(static s => s.Name)
		.Select(static g => KeyValuePair.Create(g.Key, g.ToImmutableArray()))
		.ToOrderedTable();
	
	private readonly ImmutableHashSet<Symbol> _explicitSymbols = explicitSymbols.ToImmutableHashSet();
	private readonly ILookup<string, Symbol> _hiddenSymbols = hiddenSymbols.ToLookup(static s => s.Name);
	
	public ImmutableArray<Symbol> Resolve(string name) =>
		_importedSymbols.GetValueOrDefault(name, ImmutableArray<Symbol>.Empty);
	
	public bool IsExplicit(Symbol symbol) => _explicitSymbols.Contains(symbol);
	
	public IEnumerable<Symbol> ResolveHidden(string name)
	{
		foreach (var symbol in _hiddenSymbols[name])
			MarkResolved(symbol);
		
		return _hiddenSymbols[name];
	}
	
	public void MarkResolved(Symbol symbol) => MarkUsed(_sources[symbol]);
	
	public IEnumerable<ImportUse> SourcesOf(Symbol symbol) => _sources[symbol];
	
	public IEnumerable<ImportUse> FindUnused()
	{
		lock (_used)
			return _uses.Where(use => !_used.Contains(use)).ToList();
	}
	
	private void MarkUsed(IEnumerable<ImportUse> uses)
	{
		lock (_used)
			_used.UnionWith(uses);
	}
}