using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public readonly record struct DocumentationSpan(string Text, ImmutableArray<Symbol> Targets);

public sealed record DocumentationText(Token? Label, ImmutableArray<DocumentationSpan> Spans)
{
	public string Name => Label?.Text ?? string.Empty;
}

public sealed partial class Documentation
{
	private sealed class Entry
	(
		Symbol symbol,
		Symbol declaration,
		Symbol? owner,
		FileSymbol file,
		DocumentationNode? node,
		bool isBroken
	)
	{
		public Symbol Symbol { get; } = symbol;
		public Symbol Declaration { get; } = declaration;
		public Symbol? Owner { get; } = owner;
		public FileSymbol File { get; } = file;
		public DocumentationNode? Node { get; } = node;
		public bool IsBroken { get; } = isBroken;
		public ImmutableArray<DocumentationText>? Comment { get; set; }
	}
	
	private static readonly DocumentationSpan _paragraph = new("\n\n", []);
	
	private readonly SymbolTable _symbolTable;
	private readonly SignatureCollector _signatures;
	private readonly TypePool _typePool;
	private readonly ImmutableArray<Documentation> _projects;
	private readonly Action<Token, Symbol>? _recordName;
	private readonly CompletionProbe? _probe;
	private readonly OrderedDictionary<(string Path, int Start), Entry> _entries = [];
	private readonly List<Entry> _modules = [];
	private readonly Dictionary<Symbol, OrderedSet<Symbol>> _requirements = [];
	private readonly List<Entry> _reading = [];
	private readonly HashSet<Entry> _cyclic = [];
	private readonly Lazy<Dictionary<(string Path, int Start), Entry>> _describing;
	
	public DiagnosticList Diagnostics { get; } = new();
	
	public Documentation(IReadOnlyCollection<FileNode> files, SymbolTable symbolTable, SignatureCollector signatures,
		TypePool typePool, IEnumerable<Documentation> dependencies, Action<Token, Symbol>? recordName = null,
		CompletionProbe? probe = null, bool reportsMissing = false)
	{
		_symbolTable = symbolTable;
		_signatures = signatures;
		_typePool = typePool;
		_projects = [this, ..dependencies];
		_recordName = recordName;
		_probe = probe;
		_describing = new(FindDescribing);
		_everything = new(() => CreateScope(NativeSymbols.PrimitiveTypes
			.Concat(NativeSymbols.GenericNames.Select(NativeSymbols.FindGeneric).OfType<Symbol>())
			.Concat(ListEverything(signatures.Modules.Root))));
		
		CollectRequirements();
		foreach (var file in files)
			Collect(file);
		
		foreach (var entry in _entries.Values.Concat(_modules))
			Read(entry);
		
		foreach (var entry in _modules.Where(entry => FindModule(entry.File.Module).Count() > 1))
			Report(entry, entry.Node!.SourceLocation, $"'{entry.File.Module.ModuleName}' is documented more than once");
		
		if (reportsMissing)
			foreach (var (symbol, location) in FindUndocumented())
				Report(location, $"'{NameOf(symbol)}' has no documentation", lint: Lints.MissingDocumentation);
	}
	
	public ImmutableArray<DocumentationText> Find(Symbol symbol)
	{
		if (symbol is ModulePathSymbol module)
			return Merge(_signatures.Modules.GetModules(module).Distinct().SelectMany(FindModule)
				.SelectMany(entry => Read(entry)));
		
		if (FindEntry(symbol) is { } entry)
			return Read(entry);
		
		if (FindEntry(symbol, static project => project._describing.Value) is not { } owner)
			return [];
		
		return
		[
			..Read(owner).Where(text => text.Name == symbol.Name).Select(static text => text with { Label = null })
		];
	}
	
	private Entry? FindEntry(Symbol symbol) => FindEntry(symbol, static project => project._entries);
	
	private Entry? FindEntry(Symbol symbol,
		Func<Documentation, IReadOnlyDictionary<(string Path, int Start), Entry>> getEntries) =>
		FindKey(symbol) is { } key
			? _projects.Select(project => getEntries(project).GetValueOrDefault(key))
				.FirstOrDefault(static entry => entry is not null)
			: null;
	
	private Dictionary<(string Path, int Start), Entry> FindDescribing()
	{
		var describing = new Dictionary<(string Path, int Start), Entry>();
		foreach (var entry in _entries.Values)
			foreach (var described in GetDescribed(entry.Symbol))
				if (FindKey(described) is { } key)
					describing[key] = entry;
		
		return describing;
	}
	
	private IEnumerable<Entry> FindModule(ModuleSymbol module) => _projects
		.SelectMany(static project => project._modules)
		.Where(entry => entry.File.Module.ModuleName == module.ModuleName)
		.OrderBy(static entry => Path.GetFileName(entry.File.FullPath), StringComparer.Ordinal)
		.ThenBy(static entry => entry.File.FullPath, StringComparer.Ordinal);
	
	private static (string Path, int Start)? FindKey(Symbol symbol) =>
		((symbol as TypeParameterSymbol)?.Definition?.SourceLocation ?? SemanticModel.FindDeclaration(symbol)) is
		var (source, range)
			? (source.FilePath, range.Start)
			: null;
	
	private IEnumerable<(Symbol Symbol, SourceLocation Location)> FindUndocumented() => _entries.Values
		.Where(entry => entry is { IsBroken: false, Node: null or { Sections: [{ Parts.IsEmpty: true }] } } &&
		                GetVisibility(entry.Symbol) == Visibility.Public &&
		                (entry.Owner is null || GetVisibility(entry.Owner) == Visibility.Public) &&
		                Read(entry).IsEmpty)
		.Select(static entry => (entry.Symbol, SemanticModel.FindDeclaration(entry.Symbol)!.Value));
	
	private void CollectRequirements()
	{
		foreach (var conformance in _typePool.Conformances)
		{
			foreach (var (requirement, witness) in conformance.Witnesses)
				if (witness is FunctionWitness { Function: var function })
					Add(function.Property ?? (Symbol)function, requirement.Property ?? (Symbol)requirement);
			
			foreach (var (requirement, constant) in conformance.ConstantWitnesses)
				Add(constant, requirement);
		}
		
		return;
		
		void Add(Symbol member, Symbol requirement)
		{
			if (member != requirement)
				_requirements.GetOrAdd(member).Add(requirement);
		}
	}
	
	private void Collect(FileNode file)
	{
		var symbol = (FileSymbol)_symbolTable.DeclarationSymbols[file];
		var nodes = new OrderedDictionary<int, DocumentationNode>(file.Documentation.Select(static node =>
			KeyValuePair.Create(node.Target.SourceLocation.Range.Start, node)));
		
		foreach (var (declared, declaration, owner, isBroken) in GetDeclared(file))
		{
			if (FindKey(declared) is not { } key)
				continue;
			
			nodes.Remove(key.Start, out var node);
			_entries[key] = new(declared, declaration, owner, symbol, node, isBroken);
		}
		
		if (nodes.Remove(file.SourceLocation.Range.Start, out var description))
		{
			var module = _signatures.Modules.Find(file.ModuleName.Text)!;
			if (file.Declarations.IsEmpty && file.InactiveCode.IsEmpty)
				_modules.Add(new(module, module, null, symbol, description, file.HasSyntaxErrors));
			else
				Report(description.SourceLocation,
					$"'{file.ModuleName}' must be documented in a file without declarations");
		}
		
		if (file.HasSyntaxErrors)
			return;
		
		foreach (var node in nodes.Values.Where(node => !file.InactiveCode.Any(inactive =>
			         inactive.Range.Contains(node.Target.SourceLocation.Range))))
			Report(node.SourceLocation, "Documentation comments must be above a declaration");
	}
	
	private IEnumerable<(Symbol Symbol, Symbol Declaration, Symbol? Owner, bool IsBroken)> GetDeclared(FileNode file)
	{
		foreach (var declaration in file.Declarations)
		{
			var symbol = _symbolTable.DeclarationSymbols[declaration];
			var isBroken = file.DeclarationsWithSyntaxErrors.Contains(declaration);
			var owner = symbol switch
			{
				ImplSymbol impl => _signatures.GetImplTarget(impl).OriginalDefinition,
				NamedTypeSymbol or TraitSymbol => symbol,
				_ => null
			};
			
			if (symbol is not ImplSymbol)
				yield return (symbol, symbol, owner, isBroken);
			
			foreach (var enumCase in symbol is EnumSymbol type ? type.Cases : [])
				yield return (enumCase, symbol, owner, isBroken);
			
			var members = declaration switch
			{
				RecordNode record => record.Members,
				EnumNode enumNode => enumNode.Members,
				TraitNode trait => trait.Members,
				ImplNode impl => impl.Members,
				_ => []
			};
			
			foreach (var member in members)
				yield return (_symbolTable.DeclarationSymbols[member], symbol, owner, isBroken);
		}
	}
	
	private ImmutableArray<DocumentationText> Read(Entry entry)
	{
		if (entry.Comment is { } known)
			return known;
		
		if (_reading.IndexOf(entry) is >= 0 and var first)
		{
			_cyclic.UnionWith(_reading.Skip(first));
			return [];
		}
		
		_reading.Add(entry);
		var comment = entry.Node is { } node
			? Finish(entry, node)
			: Merge(_requirements.GetValueOrDefault(entry.Symbol, [])
				.OrderBy(static requirement => GetTrait(requirement)?.Name, StringComparer.Ordinal)
				.SelectMany(requirement => Find(requirement)));
		
		_reading.Remove(entry);
		entry.Comment = comment;
		return comment;
	}
	
	private static TraitSymbol? GetTrait(Symbol requirement) => requirement switch
	{
		FunctionSymbol function => function.Trait,
		PropertySymbol property => property.Trait,
		_ => ((GlobalSymbol)requirement).Trait
	};
	
	private static ImmutableArray<DocumentationText> Merge(IEnumerable<DocumentationText> texts) =>
	[
		..texts.Where(static text => !text.Spans.IsEmpty)
			.GroupBy(static text => text.Name)
			.Select(static same => same.Aggregate(static (first, second) =>
				first with { Spans = [..first.Spans, _paragraph, ..second.Spans] }))
	];
	
	private ImmutableArray<DocumentationText> Finish(Entry entry, DocumentationNode node)
	{
		var texts = new List<DocumentationText>();
		var used = new List<DocumentationText>();
		foreach (var (label, parts) in node.Sections)
		{
			if (label is { } covered && _probe?.Covers(covered) == true)
				CaptureLabels(entry, node, covered);
			
			if (label is { Type: TokenType.KeywordUse })
			{
				if (parts is [{ Link: { } link }, ..])
					used.AddRange(Use(entry, label.Value, link));
				
				continue;
			}
			
			if (label is { } name)
				CheckLabel(entry, name);
			
			foreach (var inner in parts.Select(static part => part.Label).OfType<Token>()
				         .Where(inner => Fits(entry.Symbol, inner)))
				Report(entry, inner.SourceLocation, $"'@{inner.Text}' is not at the start of a line");
			
			texts.Add(new(label, [
				..parts.Select(part =>
					new DocumentationSpan(part.Text, part.Link is { } target ? ResolveInText(entry, target) : []))
			]));
		}
		
		foreach (var repeated in node.Sections.Select(static section => section.Label).OfType<Token>()
			         .GroupBy(static label => label.Text).Where(static same => same.Count() > 1)
			         .SelectMany(static same => same))
			Report(entry, repeated.SourceLocation, $"'@{repeated.Text}' is declared more than once");
		
		var own = Merge(texts);
		var order = GetDescribed(entry.Symbol).Select(NameOf).Prepend(string.Empty).ToList();
		return
		[
			..own.Concat(Merge(used).Where(text => own.All(existing => existing.Name != text.Name) &&
			                                       (text.Label is not { } name || Fits(entry.Symbol, name))))
				.OrderBy(text => order.IndexOf(text.Name) is >= 0 and var index ? index : order.Count)
		];
	}
	
	private void CaptureLabels(Entry entry, DocumentationNode node, Token covered)
	{
		var written = node.Sections.Select(static section => section.Label).OfType<Token>()
			.Where(label => label != covered).Select(static label => label.Text).ToHashSet();
		
		TokenType[] labels = [TokenType.KeywordRet, TokenType.KeywordPanic, TokenType.KeywordUse];
		_probe!.CaptureLabels(GetDescribed(entry.Symbol).Where(described => !written.Contains(described.Name)),
			labels.Where(label => !written.Contains(label.Representation) &&
			                      Fits(entry.Symbol, covered with { Type = label })));
	}
	
	private ImmutableArray<DocumentationText> Use(Entry entry, Token label, DocumentationLink link)
	{
		var targets = Resolve(entry, link, [..GetScopes(entry)]);
		if (targets.Length > 1)
			Report(entry, link.SourceLocation, $"Reference to '{link.SourceLocation.GetText()}' is ambiguous");
		
		if (targets is not [var target])
			return [];
		
		var comment = Find(target);
		if (_cyclic.Contains(entry))
			Report(entry, label.SourceLocation, $"'{NameOf(entry.Symbol)}' uses its own documentation");
		else if (comment.IsEmpty)
			Report(entry, link.SourceLocation, $"'{NameOf(target)}' has no documentation");
		
		return comment;
	}
	
	private void CheckLabel(Entry entry, Token label)
	{
		if (Fits(entry.Symbol, label))
		{
			if (FindDescribed(entry.Symbol, label.Text) is { } described)
				_recordName?.Invoke(label, described);
		}
		else if (label.Type == TokenType.KeywordRet)
			Report(entry, label.SourceLocation, $"'{NameOf(entry.Symbol)}' returns nothing");
		else
			Report(entry, label.SourceLocation, $"'{NameOf(entry.Symbol)}' has no parameter '{label.Text}'",
				DiagnosticReporter.FindBestMatch(label.Text, GetDescribed(entry.Symbol).Select(NameOf)));
	}
	
	private bool Fits(Symbol symbol, Token label) => label.Type switch
	{
		TokenType.KeywordPanic or TokenType.KeywordUse => true,
		TokenType.KeywordRet => symbol is PropertySymbol || symbol is FunctionSymbol function &&
			_signatures.FindFunctionInfo(function)?.Signature.ReturnType != NativeSymbols.Void,
		_ => FindDescribed(symbol, label.Text) is not null
	};
	
	private static Symbol? FindDescribed(Symbol symbol, string name) =>
		GetDescribed(symbol).FirstOrDefault(described => described.Name == name);
	
	private static IEnumerable<Symbol> GetDescribed(Symbol symbol) => symbol switch
	{
		FunctionSymbol function => function.Parameters.Where(static parameter => parameter.IsWritten)
			.Concat<Symbol>(function.DeclaredTypeParameters),
		NamedTypeSymbol type => type.TypeParameters,
		TraitSymbol trait => trait.TypeParameters,
		ImplSymbol impl => impl.TypeParameters,
		EnumCaseSymbol enumCase => enumCase.Fields,
		_ => []
	};
	
	private void Report(Entry entry, SourceLocation location, string message, string? match = null)
	{
		if (!entry.IsBroken)
			Report(location, message, match);
	}
	
	private void Report(SourceLocation location, string message, string? match = null,
		string lint = Lints.Documentation) => Diagnostics.Add(
		DiagnosticReporter.WithSuggestion(new(DiagnosticSeverity.Warning, location, message) { Lint = lint }, match));
}