using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Celvi.Core.Binding;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.LanguageServer;

public static partial class Markdown
{
	[GeneratedRegex("^ *`{3,}[^`\n]*$", RegexOptions.Multiline)]
	private static partial Regex CodeBlock { get; }
	
	[GeneratedRegex("\n(?!\n)")]
	private static partial Regex LineStart { get; }
	
	public static string Describe(ImmutableArray<DocumentationText> comment, Func<string, string> uriOf)
	{
		var description = RenderLabel(null);
		var text = CodeBlock.Match(description) is { Success: true, Index: var index } ? index : description.Length;
		var parameters = comment
			.Where(static part => part.Label is { Type: not (TokenType.KeywordRet or TokenType.KeywordPanic) })
			.Select(part => $"- `{part.Name}`: {LineStart.Replace(Render(part, uriOf), "\n  ")}");
		
		string[] sections =
		[
			description[..text].TrimEnd(),
			AddTitle("Parameters", string.Join('\n', parameters)),
			AddTitle("Returns", RenderLabel(TokenType.KeywordRet)),
			AddTitle("Panics", RenderLabel(TokenType.KeywordPanic)),
			description[text..]
		];
		
		return string.Join("\n\n", sections.Where(static section => section.Length > 0));
		
		string RenderLabel(TokenType? label) => string.Concat(comment.Where(part => part.Label?.Type == label)
			.Select(part => Render(part, uriOf)));
	}
	
	public static string Summarize(ImmutableArray<DocumentationText> comment)
	{
		if (comment is not [{ Label: null } text, ..])
			return "";
		
		var description = Render(text);
		var paragraph = description.IndexOf("\n\n", StringComparison.Ordinal) is >= 0 and var end
			? description[..end]
			: description;
		
		return CodeBlock.IsMatch(paragraph) ? "" : paragraph;
	}
	
	public static string Render(DocumentationText text, Func<string, string>? uriOf = null) =>
		string.Concat(text.Spans.Select(span => Render(span, uriOf)));
	
	private static string Render(DocumentationSpan span, Func<string, string>? uriOf)
	{
		if (span.Targets is not [var target, ..])
			return span.Text;
		
		var name = $"`{span.Text}`";
		if (uriOf is null || target is ParameterSymbol or TypeParameterSymbol ||
		    SemanticModel.FindDeclaration(target) is not var (source, range))
			return name;
		
		var (line, character) = Protocol.ToLineCharacter(source, range.Start);
		return $"[{name}]({uriOf(source.FilePath)}#L{line + 1},{character + 1})";
	}
	
	private static string AddTitle(string title, string text) => text.Length == 0 ? "" : $"**{title}**\n\n{text}";
}