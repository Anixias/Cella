using System.Text.Json;
using System.Text.Json.Nodes;
using Celvi.Compiler;
using Celvi.Compiler.Building;
using Celvi.Core.Binding;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.LanguageServer;

public static class SemanticTokens
{
	public static JsonObject Legend { get; } = new()
	{
		["tokenTypes"] = Names(Enum.GetNames<SemanticKind>()),
		["tokenModifiers"] = Names(Enum.GetNames<SemanticModifiers>()
			.Where(static name => name != nameof(SemanticModifiers.None)))
	};
	
	public static JsonObject Encode(IEnumerable<SymbolReference> references, FileNode? syntax) =>
		Encode(SemanticClassifier.ClassifyFile(references, syntax));
	
	public static JsonObject EncodeProject(string text, IEnumerable<TextRange> settings,
		IEnumerable<SymbolReference> references)
	{
		var source = new StringSource(text, string.Empty);
		return Encode(SemanticClassifier.ClassifyProject(references,
			settings.Select(range => new SourceLocation(source, range))));
	}
	
	private static JsonObject Encode(IEnumerable<ClassifiedToken> tokens)
	{
		var data = new JsonArray();
		var (previousLine, previousCharacter) = (0, 0);
		foreach (var ((source, range), kind, modifiers, _) in tokens)
		{
			var (line, character) = Protocol.ToLineCharacter(source, range.Start);
			data.Add(line - previousLine);
			data.Add(line == previousLine ? character - previousCharacter : character);
			data.Add(range.Length);
			data.Add((int)kind);
			data.Add((int)modifiers);
			(previousLine, previousCharacter) = (line, character);
		}
		
		return new JsonObject { ["data"] = data };
	}
	
	public static JsonObject EncodeDescription(SymbolReference reference, IReadOnlyList<FileModel> models)
	{
		var text = reference.Description;
		var tokens = new FilteredScanner(new StringSource(text, string.Empty)).ToList();
		var names = new HashSet<string> { reference.Location.GetText().ToString(), NameOf(reference.Symbol) };
		var isModule = text.StartsWith("mod ", StringComparison.Ordinal);
		var data = new JsonArray();
		var groups = 0;
		for (var i = 0; i < tokens.Count; i++)
		{
			var token = tokens[i];
			groups += token.Type switch
			{
				TokenType.OpOpenParen or TokenType.OpOpenBracket => 1,
				TokenType.OpCloseParen or TokenType.OpCloseBracket => -1,
				_ => 0
			};
			
			if (token.Type != TokenType.Identifier)
				continue;
			
			var namesParameter = groups > 0 && i + 1 < tokens.Count && tokens[i + 1].Type == TokenType.OpColon;
			var classified = isModule
				? (SemanticKind.Namespace, SemanticModifiers.None)
				: ClassifyName(reference, models, token.Text, namesParameter,
					names.Contains(token.Text) && groups == 0);
			
			if (classified is not var (kind, modifiers))
				continue;
			
			var range = token.SourceLocation.Range;
			data.Add(range.Start);
			data.Add(range.Length);
			data.Add((int)kind);
			data.Add((int)modifiers);
		}
		
		return new JsonObject { ["text"] = text, ["tokens"] = data };
	}
	
	private static (SemanticKind Kind, SemanticModifiers Modifiers)? ClassifyName(SymbolReference reference,
		IReadOnlyList<FileModel> models, string text, bool namesParameter, bool namesSymbol)
	{
		if (namesParameter)
			return reference.Symbol is EnumCaseSymbol
				? (SemanticKind.Property, SemanticModifiers.Readonly)
				: (SemanticKind.Parameter, SemanticModifiers.None);
		
		if (namesSymbol)
			return SemanticClassifier.Classify(reference);
		
		return models.Select(file => file.Model.FindType(text)).FirstOrDefault(static type => type is not null) is
			{ } type
			? SemanticClassifier.Classify(type)
			: null;
	}
	
	private static string NameOf(Symbol symbol) => symbol switch
	{
		FunctionSymbol function => function.DeclaredName,
		MethodSymbol method => method.Function.DeclaredName,
		_ => symbol.Name
	};
	
	private static JsonArray Names(IEnumerable<string> names) =>
		new([..names.Select(static name => JsonValue.Create(JsonNamingPolicy.CamelCase.ConvertName(name)))]);
}