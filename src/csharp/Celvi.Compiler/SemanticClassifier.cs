using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Compiler;

public enum SemanticKind
{
	Type,
	Struct,
	Enum,
	Interface,
	TypeParameter,
	Function,
	Method,
	Parameter,
	Variable,
	Property,
	EnumMember,
	Keyword,
	Namespace,
	Label,
	DocumentationTag
}

[Flags]
public enum SemanticModifiers
{
	None = 0,
	Declaration = 1,
	Readonly = 2,
	Static = 4,
	Own = 8,
	DefaultLibrary = 16,
	Accessor = 32,
	Documentation = 64
}

public readonly record struct ClassifiedToken
(
	SourceLocation Location,
	SemanticKind Kind,
	SemanticModifiers Modifiers,
	bool IsKeyword
);

public static class SemanticClassifier
{
	private static readonly StringComparer _pathComparer =
		OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
	
	public static IEnumerable<ClassifiedToken> ClassifyFile(IEnumerable<SymbolReference> references, FileNode? syntax)
	{
		var documentation = syntax?.Documentation ?? [];
		List<TextRange> lines =
		[
			..documentation.SelectMany(static node => node.Lines)
				.Select(static line => line.SourceLocation.Range)
				.OrderBy(static range => range.Start)
		];
		
		var keywords = (syntax?.ContextualKeywords ?? []).Select(static keyword =>
			new ClassifiedToken(keyword.SourceLocation, SemanticKind.Keyword, SemanticModifiers.None, true));
		
		var markup = documentation.SelectMany(static node => node.Tags
			.Select(static tag => new ClassifiedToken(tag, SemanticKind.DocumentationTag, SemanticModifiers.None, true))
			.Concat(node.Sections.SelectMany(static section => section.Parts)
				.Select(static part => part.Keyword)
				.OfType<Token>()
				.Select(static keyword => new ClassifiedToken(keyword.SourceLocation, SemanticKind.Keyword,
					SemanticModifiers.Documentation, true))));
		
		return Arrange(references
			.Select(reference => Describe(reference, IsDocumented(lines, reference.Location.Range)))
			.OfType<ClassifiedToken>()
			.Concat(keywords)
			.Concat(markup));
	}
	
	public static IEnumerable<ClassifiedToken> ClassifyProject(IEnumerable<SymbolReference> references,
		IEnumerable<SourceLocation> settings) =>
		Arrange(references.Select(static reference => Describe(reference, false))
			.OfType<ClassifiedToken>()
			.Concat(settings.Select(static setting =>
				new ClassifiedToken(setting, SemanticKind.Property, SemanticModifiers.None, false))));
	
	public static (SemanticKind Kind, SemanticModifiers Modifiers)? Classify(SymbolReference reference) =>
		reference.Symbol switch
		{
			FunctionSymbol { Kind: FunctionKind.Free or FunctionKind.External } =>
				(SemanticKind.Function, SemanticModifiers.None),
			FunctionSymbol or MethodSymbol => (SemanticKind.Method, SemanticModifiers.None),
			LocalVariableSymbol { IsConstant: true } =>
				(SemanticKind.Variable, SemanticModifiers.Static | SemanticModifiers.Readonly),
			LocalVariableSymbol { IsMutable: true } => (SemanticKind.Variable, SemanticModifiers.None),
			LocalVariableSymbol => (SemanticKind.Variable, SemanticModifiers.Readonly),
			GlobalSymbol { IsMutable: true } => (SemanticKind.Variable, SemanticModifiers.Static),
			GlobalSymbol => (SemanticKind.Variable, SemanticModifiers.Static | SemanticModifiers.Readonly),
			ParameterSymbol => (SemanticKind.Parameter, SemanticModifiers.None),
			PropertySymbol => (SemanticKind.Property, SemanticModifiers.Accessor),
			FieldSymbol { IsMutable: true } => (SemanticKind.Property, SemanticModifiers.None),
			FieldSymbol => (SemanticKind.Property, SemanticModifiers.Readonly),
			EnumCaseSymbol => (SemanticKind.EnumMember, SemanticModifiers.None),
			TraitSymbol or TraitType => (SemanticKind.Interface, SemanticModifiers.None),
			TypeParameterSymbol => (SemanticKind.TypeParameter, SemanticModifiers.None),
			TypeSymbol { OriginalDefinition: RecordSymbol record } => (SemanticKind.Struct,
				record.IsOwn ? SemanticModifiers.Own : SemanticModifiers.None),
			TypeSymbol { OriginalDefinition: EnumSymbol enumType } => (SemanticKind.Enum,
				enumType.IsOwn ? SemanticModifiers.Own : SemanticModifiers.None),
			NamedTypeSymbol => (SemanticKind.Type, SemanticModifiers.None),
			TypeSymbol => (SemanticKind.Keyword, SemanticModifiers.DefaultLibrary),
			ModulePathSymbol => (SemanticKind.Namespace, SemanticModifiers.None),
			LabelSymbol => (SemanticKind.Label, SemanticModifiers.None),
			_ => null
		};
	
	private static IEnumerable<ClassifiedToken> Arrange(IEnumerable<ClassifiedToken> tokens)
	{
		var previousEnd = 0;
		foreach (var token in tokens.OrderBy(static token => token.Location.Range.Start)
			         .ThenBy(static token => token.Location.Range.Length)
			         .ThenBy(static token => !token.IsKeyword))
		{
			if (token.Location.Range.Start < previousEnd)
				continue;
			
			previousEnd = token.Location.Range.End;
			yield return token;
		}
	}
	
	private static bool IsDocumented(List<TextRange> lines, TextRange range)
	{
		var (low, high) = (0, lines.Count);
		while (low < high)
		{
			var middle = (low + high) / 2;
			(low, high) = lines[middle].Start <= range.Start ? (middle + 1, high) : (low, middle);
		}
		
		return low > 0 && lines[low - 1].Contains(range);
	}
	
	private static ClassifiedToken? Describe(SymbolReference reference, bool isDocumented)
	{
		var (source, range) = reference.Location;
		var text = reference.Location.GetText().ToString();
		var isOperator = (text == "[]" || TokenTypeInfo.GetOperator(text) is not null) &&
			reference.Symbol is FunctionSymbol or MethodSymbol || IsKeywordOperator(reference.Symbol);
		
		if (!isDocumented && !isOperator && !IsName(text) && !NamesProjectEntry(reference, text) ||
		    Classify(reference) is not var (kind, modifiers))
			return null;
		
		if (isOperator)
			kind = SemanticKind.Method;
		
		if (isDocumented)
			modifiers |= SemanticModifiers.Documentation;
		
		if (reference.Declaration is { } declaration && declaration.Range.Start == range.Start &&
		    _pathComparer.Equals(declaration.Source.FilePath, source.FilePath))
			modifiers |= SemanticModifiers.Declaration;
		
		return new ClassifiedToken(reference.Location, kind, modifiers, false);
	}
	
	private static bool IsKeywordOperator(Symbol symbol) => symbol is FunctionSymbol
	{
		Syntax: FunctionNode { Identifier.Type: TokenType.KeywordPanic or TokenType.KeywordIn or TokenType.KeywordFor }
	};
	
	private static bool NamesProjectEntry(SymbolReference reference, string text) =>
		CelviProject.IsProjectFile(reference.Location.Source.FilePath) && reference.Symbol switch
		{
			FunctionSymbol function => function.DeclaredName,
			var symbol => symbol.Name
		} == text;
	
	private static bool IsName(string text) =>
		new Scanner(new StringSource(text, string.Empty)).ScanToken(0) is
			{ Token.Type: TokenType.Identifier, NextPosition: var end } && end == text.Length;
}