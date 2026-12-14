using Celvi.Core.Collections;
using Celvi.Core.Symbols;

namespace Celvi.Core.Binding;

public readonly record struct SignatureTable
{
	public readonly record struct Builder()
	{
		public OrderedDictionary<FileSymbol, ImportEnvironment> ImportEnvironments { get; } = [];
		public OrderedDictionary<FunctionSymbol, FunctionInfo> Functions { get; } = [];
		public OrderedDictionary<VariableSymbol, TypeSymbol> VariableTypes { get; } = [];
		public OrderedDictionary<GlobalSymbol, GlobalInfo> Globals { get; } = [];
		public OrderedDictionary<TypeSymbol, ISize> TypeSizes { get; } = [];
		public OrderedDictionary<FunctionSymbol, InlineDeclaration> InlineContexts { get; } = [];
		public OrderedDictionary<string, FunctionSymbol> PanicTargets { get; } = [];
		
		public SignatureTable Build() => new()
		{
			ImportEnvironments = ImportEnvironments.ToOrderedTable(),
			Functions = Functions.ToOrderedTable(),
			VariableTypes = VariableTypes.ToOrderedTable(),
			Globals = Globals.ToOrderedTable(),
			TypeSizes = TypeSizes.ToOrderedTable(),
			InlineContexts = InlineContexts.ToOrderedTable(),
			PanicTargets = PanicTargets
		};
	}
	
	public OrderedTable<FileSymbol, ImportEnvironment> ImportEnvironments { get; init; }
	public OrderedTable<FunctionSymbol, FunctionInfo> Functions { get; init; }
	public OrderedTable<VariableSymbol, TypeSymbol> VariableTypes { get; init; }
	public OrderedTable<GlobalSymbol, GlobalInfo> Globals { get; init; }
	public OrderedTable<TypeSymbol, ISize> TypeSizes { get; init; }
	public OrderedTable<FunctionSymbol, InlineDeclaration> InlineContexts { get; init; }
	public OrderedDictionary<string, FunctionSymbol> PanicTargets { get; init; }
	
	public static readonly SignatureTable Empty = new()
	{
		ImportEnvironments = OrderedTable<FileSymbol, ImportEnvironment>.Empty,
		Functions = OrderedTable<FunctionSymbol, FunctionInfo>.Empty,
		VariableTypes = OrderedTable<VariableSymbol, TypeSymbol>.Empty,
		Globals = OrderedTable<GlobalSymbol, GlobalInfo>.Empty,
		TypeSizes = OrderedTable<TypeSymbol, ISize>.Empty,
		InlineContexts = OrderedTable<FunctionSymbol, InlineDeclaration>.Empty,
		PanicTargets = []
	};
	
	public static SignatureTable Combine(params IEnumerable<SignatureTable> tables)
	{
		var builder = new Builder();
		
		foreach (var table in tables)
		{
			foreach (var (file, importEnvironment) in table.ImportEnvironments)
				builder.ImportEnvironments[file] = importEnvironment;
			
			foreach (var (function, info) in table.Functions)
				builder.Functions[function] = info;
			
			foreach (var (var, type) in table.VariableTypes)
				builder.VariableTypes[var] = type;
			
			foreach (var (global, info) in table.Globals)
				builder.Globals[global] = info;
			
			foreach (var (type, size) in table.TypeSizes)
				builder.TypeSizes[type] = size;
			
			foreach (var (function, declaration) in table.InlineContexts)
				builder.InlineContexts[function] = declaration;
			
			foreach (var (path, target) in table.PanicTargets)
				builder.PanicTargets[path] = target;
		}
		
		return builder.Build();
	}
}