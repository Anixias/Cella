using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding;

// Contains the symbols for an entire project/assembly
public readonly record struct SymbolTable
{
	public readonly record struct Builder()
	{
		public OrderedDictionary<ModuleName, ModuleSymbol> ModuleSymbols { get; } = [];
		public OrderedDictionary<ModuleSymbol, OrderedSet<Symbol>> SymbolsByModule { get; } = [];
		public OrderedDictionary<IDeclarationNode, Symbol> DeclarationSymbols { get; } = [];
		
		public SymbolTable Build() => new()
		{
			ModuleSymbols = ModuleSymbols.ToOrderedTable(),
			SymbolsByModule = SymbolsByModule
				.Select(static kvp => KeyValuePair.Create(kvp.Key, kvp.Value
					.GroupBy(static s => s.Name)
					.Select(static g => KeyValuePair.Create(g.Key, g.ToImmutableArray()))
					.ToOrderedTable()))
				.ToOrderedTable(),
			DeclarationSymbols = DeclarationSymbols.ToOrderedTable()
		};
	}
	
	public OrderedTable<ModuleName, ModuleSymbol> ModuleSymbols { get; init; }
	public OrderedTable<ModuleSymbol, OrderedTable<string, ImmutableArray<Symbol>>> SymbolsByModule { get; init; }
	public OrderedTable<IDeclarationNode, Symbol> DeclarationSymbols { get; init; }
	
	public static readonly SymbolTable Empty = new()
	{
		ModuleSymbols = OrderedTable<ModuleName, ModuleSymbol>.Empty,
		SymbolsByModule = OrderedTable<ModuleSymbol, OrderedTable<string, ImmutableArray<Symbol>>>.Empty,
		DeclarationSymbols = OrderedTable<IDeclarationNode, Symbol>.Empty
	};
}