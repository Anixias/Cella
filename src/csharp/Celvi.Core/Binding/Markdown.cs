using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public static partial class Markdown
{
	[GeneratedRegex("^ *`{3,}[^`\n]*$", RegexOptions.Multiline)]
	private static partial Regex CodeBlock { get; }
	
	[GeneratedRegex("\n(?!\n)")]
	private static partial Regex LineStart { get; }
	
	public static string Describe(ImmutableArray<DocumentationText> comment, Func<Symbol, string?> linkOf)
	{
		var description = RenderLabel(null);
		var text = CodeBlock.Match(description) is { Success: true, Index: var index } ? index : description.Length;
		var parameters = comment
			.Where(static part => part.Label is { Type: not (TokenType.KeywordRet or TokenType.KeywordPanic) })
			.Select(part => $"- `{part.Name}`: {LineStart.Replace(Render(part, linkOf), "\n  ")}");
		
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
			.Select(part => Render(part, linkOf)));
	}
	
	public static string Summarize(ImmutableArray<DocumentationText> comment, Func<Symbol, string?>? linkOf = null)
	{
		if (comment is not [{ Label: null } text, ..])
			return "";
		
		var description = Render(text, linkOf);
		var paragraph = description.IndexOf("\n\n", StringComparison.Ordinal) is >= 0 and var end
			? description[..end]
			: description;
		
		return CodeBlock.IsMatch(paragraph) ? "" : paragraph;
	}
	
	public static string Render(DocumentationText text, Func<Symbol, string?>? linkOf = null) =>
		string.Concat(text.Spans.Select(span => Render(span, linkOf)));
	
	private static string Render(DocumentationSpan span, Func<Symbol, string?>? linkOf)
	{
		if (span.Targets is not [var target, ..])
			return span.IsKeyword ? $"`{span.Text}`" : span.Text;
		
		var name = $"`{span.Text}`";
		return target is ParameterSymbol or TypeParameterSymbol || linkOf?.Invoke(target) is not { } link
			? name
			: $"[{name}]({link})";
	}
	
	private static string AddTitle(string title, string text) => text.Length == 0 ? "" : $"**{title}**\n\n{text}";
}