using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public enum ReferenceKind
{
	Description,
	Modules,
	Records,
	Enums,
	Unions,
	Traits,
	Extensions,
	Cases,
	Constructors,
	Constants,
	Variables,
	Fields,
	Properties,
	Methods,
	Functions,
	Operators,
	ImplementedTraits,
	Implementations
}

public readonly record struct ReferencePage(string Module, string? Type = null)
{
	public string Path => $"{Module.Replace('.', '/')}/{Type ?? "index"}";
	public string Title => Type ?? Module;
}

public sealed record ReferenceRow(ReferencePage Page, ReferenceKind Kind, string Name)
{
	public string Parameters { get; init; } = "";
	public string Signature { get; init; } = "";
	public string SignatureTokens { get; init; } = "";
	public string Owner { get; init; } = "";
	public string Condition { get; init; } = "";
	public string Summary { get; init; } = "";
	public string Text { get; init; } = "";
	public string? Link { get; init; }
	public TokenType? Keyword { get; init; }
}

public sealed partial class Documentation
{
	[GeneratedRegex("^( *`{3,})celvi *$", RegexOptions.Multiline)]
	private static partial Regex CelviBlock { get; }
	
	public IEnumerable<ReferenceRow> ListReference(Func<Documentation, string?> rootOf,
		Func<SourceLocation, string?> classify)
	{
		var listed = _entries.Values.Where(IsListed).ToList();
		var modules = listed.Concat(_modules).Select(static entry => entry.File.Module.ModuleName.Text).ToHashSet();
		return listed.SelectMany(entry => ListRows(entry, rootOf, classify))
			.Concat(ListConformances(rootOf))
			.Concat(modules.Order(StringComparer.Ordinal).SelectMany(module => ListModule(module, rootOf)));
	}
	
	private bool IsListed(Entry entry) =>
		entry is { IsBroken: false, Declaration: not ImplSymbol { Node.Traits.IsEmpty: false } } && IsPublic(entry);
	
	private static bool IsPublic(Entry entry) => GetVisibility(entry.Symbol) == Visibility.Public &&
	                                             (entry.Owner is null ||
	                                              GetVisibility(entry.Owner) == Visibility.Public);
	
	private IEnumerable<ReferenceRow> ListRows(Entry entry, Func<Documentation, string?> rootOf,
		Func<SourceLocation, string?> classify)
	{
		var page = PageOf(entry);
		var module = entry.File.Module.ModuleName.Text;
		var index = new ReferencePage(module);
		var comment = Read(entry);
		var (signature, signatureTokens) = SemanticModel.FindDeclaration(entry.Symbol) is { } name
			? CopyHeader(name, FindVisibility(entry.Symbol), classify: classify)
			: ("", "");
		
		if (entry.Owner == entry.Symbol)
		{
			var (kind, keyword, parameters) = DescribeType(entry.Symbol);
			yield return new(index, kind, NameOf(entry.Symbol))
			{
				Parameters = parameters.IsEmpty
					? ""
					: $"[{string.Join(", ", parameters.Select(static parameter => parameter.Identifier.Text))}]",
				Summary = Summarize(comment, index, rootOf),
				Link = LinkPage(index, page)
			};
			
			yield return new(page, ReferenceKind.Description, NameOf(entry.Symbol))
			{
				Signature = signature,
				SignatureTokens = signatureTokens,
				Text = Describe(comment, page, module, rootOf),
				Keyword = keyword
			};
			
			yield break;
		}
		
		if (entry.Owner is { } owner && _signatures.Modules.FindModule(owner)?.ModuleName.Text != module)
			yield return new(index, ReferenceKind.Extensions, page.Title) { Link = LinkPage(index, page) };
		
		yield return new(page, KindOf(entry), NameOf(entry.Symbol))
		{
			Signature = signature,
			SignatureTokens = signatureTokens,
			Owner = entry.Owner is { } type && SemanticModel.FindDeclaration(type) is { } at
				? CopyHeader(at, isName: true).Text
				: "",
			Condition = ConditionOf(entry.Declaration as ImplSymbol),
			Summary = Summarize(comment, page, rootOf),
			Text = Describe(comment, page, module, rootOf)
		};
	}
	
	private static (ReferenceKind Kind, TokenType Keyword, ImmutableArray<TypeParameterNode> Parameters) DescribeType(
		Symbol type) => type switch
	{
		TraitSymbol trait => (ReferenceKind.Traits, TokenType.KeywordTrait, trait.Node.TypeParameters),
		EnumSymbol enumType => (ReferenceKind.Enums, TokenType.KeywordEnum, enumType.Node.TypeParameters),
		RecordSymbol { IsUnion: true } union =>
			(ReferenceKind.Unions, TokenType.KeywordUnion, union.Node.TypeParameters),
		RecordSymbol record => (ReferenceKind.Records, TokenType.KeywordRec, record.Node.TypeParameters),
		_ => throw new InvalidOperationException()
	};
	
	private static ReferenceKind KindOf(Entry entry) => entry.Symbol switch
	{
		EnumCaseSymbol => ReferenceKind.Cases,
		FunctionSymbol { Kind: FunctionKind.Constructor } => ReferenceKind.Constructors,
		FunctionSymbol { Kind: FunctionKind.Destructor } or FunctionSymbol { Operator: not null } =>
			ReferenceKind.Operators,
		FunctionSymbol => entry.Owner is null ? ReferenceKind.Functions : ReferenceKind.Methods,
		PropertySymbol => ReferenceKind.Properties,
		GlobalSymbol { IsConstant: true } => ReferenceKind.Constants,
		GlobalSymbol when entry.Owner is null => ReferenceKind.Variables,
		_ => ReferenceKind.Fields
	};
	
	private IEnumerable<ReferenceRow> ListConformances(Func<Documentation, string?> rootOf)
	{
		foreach (var conformance in _typePool.Conformances
			         .Where(conformance => conformance is { IsImplied: false, Template: null } &&
			                               _files.Contains(conformance.Location.Source.FilePath))
			         .DistinctBy(static conformance => conformance.Location))
		{
			var target = conformance.Target.OriginalDefinition;
			var condition = ConditionOf(conformance.Impl);
			var summary = condition.Length == 0 ? "" : $"When `{condition}`";
			if (FindListed(target) is { } type && GetVisibility(conformance.Trait) == Visibility.Public)
				yield return new(PageOf(type), ReferenceKind.ImplementedTraits,
					conformance.Location.GetText().ToString())
				{
					Summary = summary,
					Link = AddressOf(conformance.Trait, PageOf(type), rootOf)
				};
			
			if (FindListed(conformance.Trait) is { } trait && GetVisibility(target) == Visibility.Public)
				yield return new(PageOf(trait), ReferenceKind.Implementations,
					target is NamedTypeSymbol or PrimitiveType
						? NameOf(target)
						: conformance.Impl?.Node.Target.SourceLocation.GetText().ToString() ?? target.Name)
				{
					Summary = summary,
					Link = AddressOf(target, PageOf(trait), rootOf)
				};
		}
	}
	
	private IEnumerable<ReferenceRow> ListModule(string module, Func<Documentation, string?> rootOf)
	{
		for (var path = _signatures.Modules.Find(module); path is { Path.Length: > 0 }; path = path.Parent)
		{
			var page = new ReferencePage(path.Path);
			var comment = Find(path);
			if (!comment.IsEmpty)
				yield return new(page, ReferenceKind.Description, path.Path)
				{
					Text = Describe(comment, page, path.Path, rootOf)
				};
			
			if (path.Parent is not { Path: { Length: > 0 } parent })
				continue;
			
			var index = new ReferencePage(parent);
			yield return new(index, ReferenceKind.Modules, path.Path)
			{
				Summary = Summarize(comment, index, rootOf),
				Link = LinkPage(index, page)
			};
		}
	}
	
	private Entry? FindListed(Symbol symbol) =>
		FindKey(symbol) is { } key && _entries.GetValueOrDefault(key) is { } entry && IsListed(entry) ? entry : null;
	
	private static ReferencePage PageOf(Entry entry) => new(entry.File.Module.ModuleName.Text, entry switch
	{
		{ Declaration: ImplSymbol { Node.Target: GenericTypeNode target } } => target.Identifier.Text,
		{ Declaration: ImplSymbol { Node.Target: IdentifierTypeNode target } } => target.Token.Text,
		{ Owner: { } owner } => NameOf(owner),
		_ => null
	});
	
	private static string LinkPage(ReferencePage from, ReferencePage to)
	{
		var start = from.Path.Split('/')[..^1];
		var target = to.Path.Split('/');
		var shared = start.Zip(target[..^1]).TakeWhile(static pair => pair.First == pair.Second).Count();
		return $"{string.Join('/', Enumerable.Repeat("..", start.Length - shared).Concat(target.Skip(shared)))}.md";
	}
	
	private string? AddressOf(Symbol symbol, ReferencePage from, Func<Documentation, string?> rootOf)
	{
		if (FindTarget(symbol) is not var (project, page, anchor) || rootOf(project) is not { } root)
			return null;
		
		if (root.Length == 0 && page == from && anchor is not null)
			return $"#{anchor}";
		
		var address = root.Length == 0 ? LinkPage(from, page) : root + page.Path;
		return anchor is null ? address : $"{address}#{anchor}";
	}
	
	private (Documentation Project, ReferencePage Page, string? Anchor)? FindTarget(Symbol symbol)
	{
		if (symbol is ModulePathSymbol module)
			return _projects.FirstOrDefault(project => project._entries.Values.Where(project.IsListed)
					.Concat(project._modules).Any(entry => entry.File.Module.ModuleName.Text == module.Path)) is
				{ } home
				? (home, new ReferencePage(module.Path), null)
				: null;
		
		foreach (var project in _projects)
			if (project.FindListed(symbol) is { } entry)
				return (project, PageOf(entry), entry.Owner == entry.Symbol ? null : NameOf(symbol));
		
		return _requirements.GetValueOrDefault(symbol)?.FirstOrDefault() is { } requirement
			? FindTarget(requirement)
			: null;
	}
	
	private string Summarize(ImmutableArray<DocumentationText> comment, ReferencePage page,
		Func<Documentation, string?> rootOf) =>
		Markdown.Summarize(comment, symbol => AddressOf(symbol, page, rootOf))
			.ReplaceLineEndings(" ")
			.Replace("|", "\\|");
	
	private string Describe(ImmutableArray<DocumentationText> comment, ReferencePage page, string module,
		Func<Documentation, string?> rootOf) =>
		CelviBlock.Replace(Markdown.Describe(comment, symbol => AddressOf(symbol, page, rootOf)),
			$"$1celvi module={module}");
	
	private static string ConditionOf(ImplSymbol? impl) => string.Join(", ", (impl?.Node.TypeParameters ?? [])
		.Where(static parameter => parameter.ValueType is null && (!parameter.Traits.IsEmpty ||
		                                                           !parameter.Keywords.IsEmpty ||
		                                                           !parameter.Constructors.IsEmpty ||
		                                                           parameter.EnumTag is not null))
		.Select(static parameter => CopyHeader(parameter.SourceLocation).Text));
	
	private static Token? FindVisibility(Symbol symbol) => symbol switch
	{
		RecordSymbol type => type.Node.Visibility,
		EnumSymbol type => type.Node.Visibility,
		TraitSymbol trait => trait.Node.Visibility,
		FunctionSymbol { Syntax: FunctionNode function } => function.Visibility,
		FunctionSymbol { Syntax: ConstructorNode constructor } => constructor.Visibility,
		FunctionSymbol { Syntax: ExternalFunctionNode function } => function.Visibility,
		GlobalSymbol global => global.Syntax.Visibility,
		FieldSymbol { Node: { } field } => field.Visibility,
		PropertySymbol { Node: { } property } => property.Visibility,
		_ => null
	};
	
	private static (string Text, string Tokens) CopyHeader(SourceLocation name, Token? visibility = null,
		bool isName = false, Func<SourceLocation, string?>? classify = null)
	{
		var source = name.Source;
		var scanner = new Scanner(source);
		var lineStart = name.Range.Start;
		while (lineStart > 0 && source[lineStart - 1] != '\n')
			lineStart--;
		
		var indentation = source.GetText(new(lineStart, name.Range.Start)).ToString();
		indentation = indentation[..^indentation.TrimStart().Length];
		var text = new StringBuilder();
		var tokens = new List<string>();
		var depth = 0;
		var skipsSpace = false;
		for (var position = name.Range.Start;;)
		{
			var (token, next) = scanner.ScanToken(position);
			var opens = token.Type is TokenType.OpOpenParen or TokenType.OpOpenBracket;
			var closes = token.Type is TokenType.OpCloseParen or TokenType.OpCloseBracket;
			if (token.Type == TokenType.EndOfFile || depth == 0 && (closes || EndsHeader(token.Type, isName)))
				return (text.ToString().TrimEnd(), string.Join(',', tokens));
			
			depth += opens ? 1 : closes ? -1 : 0;
			var written = token.SourceLocation.GetText().ToString();
			var isSkipped = skipsSpace && token.Type == TokenType.Whitespace;
			skipsSpace = token.SourceLocation == visibility?.SourceLocation;
			if (token.Type == TokenType.Newline)
				text.Append('\n');
			else if (!isSkipped && !skipsSpace)
			{
				if (classify?.Invoke(token.SourceLocation) is { } kind)
					tokens.Add($"{text.Length}:{written.Length}:{kind}");
				
				text.Append(text.Length > 0 && text[^1] == '\n' && written.StartsWith(indentation)
					? written[indentation.Length..]
					: written);
			}
			
			position = next;
		}
	}
	
	private static bool EndsHeader(TokenType type, bool isName) =>
		type is TokenType.Newline or TokenType.LineComment or TokenType.OpOpenBrace or TokenType.OpFatArrow or
			TokenType.OpEqual or TokenType.OpComma || isName && type == TokenType.OpColon;
}