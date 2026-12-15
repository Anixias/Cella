using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Documentation
{
	private readonly Dictionary<Symbol, OrderedDictionary<string, List<Symbol>>> _members = [];
	private readonly Lazy<OrderedDictionary<string, List<Symbol>>> _everything;
	
	private static string NameOf(Symbol symbol) =>
		symbol is FunctionSymbol function ? function.DeclaredName : symbol.Name;
	
	private static Visibility GetVisibility(Symbol symbol) => symbol switch
	{
		FieldSymbol { Visibility: not Visibility.Project and var visibility } => visibility,
		PropertySymbol property => property.Visibility,
		_ => ModuleIndex.GetVisibility(symbol)
	};
	
	private ImmutableArray<Symbol> ResolveInText(Entry entry, DocumentationLink link)
	{
		var parameters = new[] { entry.Symbol, entry.Declaration }.Select(GetDescribed).Select(CreateScope);
		return Resolve(entry, link, link is { Path.Length: 1, Signature.IsEmpty: true }
			? [..parameters, ..GetScopes(entry)]
			: [..GetScopes(entry), ..parameters]);
	}
	
	private ImmutableArray<Symbol> Resolve(Entry entry, DocumentationLink link,
		List<OrderedDictionary<string, List<Symbol>>> start)
	{
		ImmutableArray<Symbol> found = [];
		foreach (var name in link.Path)
		{
			var scopes = found.IsEmpty ? start : [..found.Select(GetMembers)];
			if (_probe?.Covers(name) == true)
				_probe.Capture(CompletionPlace.Documentation, ListUsable(entry, scopes), null);
			
			found = FindUsable(entry, scopes, name.Text);
			if (found.IsEmpty)
			{
				ReportMissing(entry, name, scopes);
				return [];
			}
			
			if (found.Select(symbol => _signatures.Modules.FindModule(symbol)?.ModuleName).Distinct().Count() > 1)
			{
				Report(entry, name.SourceLocation, $"Reference to '{name.Text}' is ambiguous");
				return [];
			}
			
			if (name == link.Path[^1] && !link.Signature.IsEmpty)
				found = [..found.Where(symbol => HasSignature(symbol, link.Signature))];
			
			Record(name, found);
		}
		
		if (found.IsEmpty)
			Report(entry, link.SourceLocation, $"'{link.SourceLocation.GetText()}' not found");
		
		foreach (var name in link.Signature.Where(static token => token.Type == TokenType.Identifier))
			Record(name, FindUsable(entry, GetScopes(entry), name.Text));
		
		return found;
	}
	
	private IEnumerable<CompletionCandidate> ListUsable(Entry entry,
		IEnumerable<OrderedDictionary<string, List<Symbol>>> scopes)
	{
		var names = new HashSet<string>();
		foreach (var (name, symbols) in scopes.SelectMany(static scope =>
			         scope.OrderBy(static pair => pair.Key, StringComparer.Ordinal)))
		{
			var usable = symbols.Where(symbol => CanUse(entry, symbol)).ToList();
			if (usable.Count == 0 || !names.Add(name))
				continue;
			
			foreach (var symbol in usable)
				yield return new(symbol,
					symbol is FunctionSymbol function ? _signatures.FindFunctionInfo(function) : null);
		}
	}
	
	private void Record(Token name, ImmutableArray<Symbol> symbols)
	{
		foreach (var symbol in symbols.Where(static (symbol, i) => i == 0 || symbol is FunctionSymbol))
			_recordName?.Invoke(name, symbol);
	}
	
	private void ReportMissing(Entry entry, Token name, List<OrderedDictionary<string, List<Symbol>>> scopes)
	{
		var hidden = scopes.SelectMany(scope => scope.GetValueOrDefault(name.Text, [])).FirstOrDefault();
		if (hidden is null)
			Report(entry, name.SourceLocation, $"'{name.Text}' not found",
				DiagnosticReporter.FindBestMatch(name.Text, scopes.Select(static scope => scope.Keys)));
		else
			Report(entry, name.SourceLocation, DiagnosticReporter.ReportHidden(name.SourceLocation, name.Text,
				GetVisibility(hidden), IsMember(FindEntry(hidden))).Message);
	}
	
	private static bool HasSignature(Symbol symbol, ImmutableArray<Token> signature)
	{
		if (symbol is not FunctionSymbol function)
			return false;
		
		var written = string.Concat(signature.Select(static token => token.Text));
		return written == Compact(DescribeSignature(function, false)) ||
		       written == Compact(DescribeSignature(function, true));
	}
	
	public static string DescribeSignature(FunctionSymbol function, bool returns)
	{
		var (receiver, parameters, returnType) = function.Syntax switch
		{
			FunctionNode node => (node.Receiver, node.Parameters, node.ReturnType),
			ConstructorNode node => (null, node.Parameters, null),
			ExternalFunctionNode node => (null, node.Parameters, node.ReturnType),
			_ => ((ReceiverNode?)null, ImmutableArray<ParameterNode>.Empty, (ITypeNode?)null)
		};
		
		var types = parameters.Select(static parameter =>
			$"{parameter.Ellipsis?.Text}{parameter.Type.SourceLocation.GetText()}");
		
		if (receiver is not null)
			types = types.Prepend(receiver.Mode is { } mode ? $"{mode.Text} {receiver.Self.Text}" : receiver.Self.Text);
		
		var declared = $"({string.Join(", ", types)})";
		return returns && returnType is not null ? $"{declared} -> {returnType.SourceLocation.GetText()}" : declared;
	}
	
	private static string Compact(string text) =>
		string.Concat(text.Where(static character => !char.IsWhiteSpace(character)));
	
	private ImmutableArray<Symbol> FindUsable(Entry entry, IEnumerable<OrderedDictionary<string, List<Symbol>>> scopes,
		string name) => scopes
		.Select(scope => scope.GetValueOrDefault(name, []).Where(symbol => CanUse(entry, symbol)).ToImmutableArray())
		.FirstOrDefault(static usable => !usable.IsEmpty, []);
	
	private bool CanUse(Entry entry, Symbol symbol)
	{
		var visibility = GetVisibility(symbol);
		if (visibility == Visibility.Public)
			return true;
		
		if (FindKey(symbol) is not { } key || _entries.GetValueOrDefault(key) is not { } declared)
			return false;
		
		return visibility switch
		{
			Visibility.Project => true,
			Visibility.Module => declared.File.Module == entry.File.Module,
			_ => IsMember(declared) ? declared.Owner == entry.Owner : declared.File == entry.File
		};
	}
	
	private static bool IsMember(Entry? entry) => entry?.Owner is { } owner && owner != entry.Symbol;
	
	private IEnumerable<OrderedDictionary<string, List<Symbol>>> GetScopes(Entry entry)
	{
		var modules = _signatures.Modules;
		if (entry.Owner is { } owner)
			yield return GetMembers(owner);
		
		if (modules.Find(entry.File.Module.ModuleName.Text) is { } module)
			yield return GetMembers(module);
		
		yield return GetMembers(entry.File);
		yield return _everything.Value;
	}
	
	private IEnumerable<Symbol> ListEverything(ModulePathSymbol module) =>
		ListMembers(module).Concat(module.Children.Values.SelectMany(ListEverything));
	
	private OrderedDictionary<string, List<Symbol>> GetMembers(Symbol owner) =>
		_members.TryGetValue(owner, out var known) ? known : _members[owner] = CreateScope(ListMembers(owner));
	
	private static OrderedDictionary<string, List<Symbol>> CreateScope(IEnumerable<Symbol> symbols)
	{
		var scope = new OrderedDictionary<string, List<Symbol>>();
		foreach (var symbol in symbols)
			scope.GetOrAdd(NameOf(symbol)).Add(symbol);
		
		return scope;
	}
	
	private IEnumerable<Symbol> ListMembers(Symbol owner)
	{
		if (owner is FileSymbol file)
			return _signatures.FindImports(file)?.ImportedSymbols ?? [];
		
		if (owner is ModulePathSymbol module)
			return module.Members.Values.Concat(module.PrivateMembers.Values)
				.SelectMany(static members => members)
				.Concat(module.Children.Values.Where(child => !module.Members.ContainsKey(child.Name)));
		
		IEnumerable<Symbol> declared = owner switch
		{
			RecordSymbol record => [..record.Members, ..record.Properties, ..record.StaticFields],
			EnumSymbol type => [..type.Cases, ..type.Functions, ..type.Properties, ..type.StaticFields],
			TraitSymbol trait => [..trait.Functions, ..trait.Properties, ..trait.Constants, ..trait.Constructors],
			_ => []
		};
		
		List<Conformance> conformances =
			[.._typePool.Conformances.Where(conformance => IsTarget(owner, conformance.Target))];
		
		var blocks = _typePool.MemberBlocks.Where(block => IsTarget(owner, block.Target))
			.Select(static block => block.Impl)
			.Concat(conformances.Select(static conformance => conformance.Impl).OfType<ImplSymbol>())
			.ToOrderedSet();
		
		List<Symbol> own =
		[
			..declared.Concat(blocks.SelectMany(static block => (IEnumerable<Symbol>)
					[..block.Functions, ..block.Properties, ..block.Constants, ..block.Constructors]))
				.Select(static member => member is MethodSymbol method ? method.Function : member)
		];
		
		var names = own.Select(NameOf).ToHashSet();
		return own.Concat(conformances.Select(static conformance => conformance.Trait)
			.ToOrderedSet()
			.SelectMany(ListMembers)
			.Where(member => !names.Contains(NameOf(member))));
	}
	
	private static bool IsTarget(Symbol owner, TypeSymbol target) => (owner, target) switch
	{
		(BuiltinGenericSymbol { Kind: BuiltinGenericKind.Array }, ArrayType) => true,
		(BuiltinGenericSymbol { Kind: BuiltinGenericKind.Pointer }, PointerType) => true,
		(BuiltinGenericSymbol { Kind: BuiltinGenericKind.FStr }, FStrType) => true,
		_ => owner == target.OriginalDefinition
	};
}