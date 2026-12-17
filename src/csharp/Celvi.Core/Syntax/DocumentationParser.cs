using System.Collections.Immutable;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Syntax;

public sealed class DocumentationParser(DiagnosticList diagnostics)
{
	private const string LineBreak = "\n";
	
	private readonly List<(Token? Label, List<DocumentationPart> Parts)> _sections = [(null, [])];
	private readonly List<SourceLocation> _tags = [];
	
	public static ImmutableArray<DocumentationNode> Parse(IReadOnlyList<Token> lines, ImmutableArray<Token> tokens,
		DiagnosticList diagnostics)
	{
		var comments = new OrderedDictionary<(int Next, bool IsTrailing), List<Token>>();
		var next = 0;
		foreach (var line in lines)
		{
			var start = line.SourceLocation.Range.Start;
			while (next < tokens.Length - 1 && tokens[next].SourceLocation.Range.Start < start)
				next++;
			
			comments.GetOrAdd((next, next > 0 && tokens[next - 1].Line == line.Line)).Add(line);
		}
		
		return
		[
			..comments.Select(comment => new DocumentationParser(diagnostics).Parse(comment.Value,
				comment.Key.IsTrailing || comment.Key.Next == tokens.Length - 1
					? comment.Value[0]
					: tokens[comment.Key.Next]))
		];
	}
	
	private DocumentationNode Parse(List<Token> lines, Token target)
	{
		var fence = string.Empty;
		var parts = _sections[0].Parts;
		foreach (var line in lines)
		{
			var (source, (start, end)) = line.SourceLocation;
			start += TokenType.DocumentationComment.Representation.Length;
			if (start < end && source[start] == ' ')
				start++;
			
			var text = source.GetText(new(start, end)).TrimEnd();
			var marker = FindFence(text);
			if (fence.Length == 0 && marker.Length == 0)
			{
				start = ParseLabel(source, start, start + text.Length, ref parts);
				ParseText(source, start, end, parts);
			}
			else
			{
				if (fence.Length == 0)
					(parts, fence) = (_sections[0].Parts, marker);
				else if (marker.StartsWith(fence) && text.Trim().Length == marker.Length)
					fence = string.Empty;
				
				parts.Add(new(text.ToString()));
			}
			
			parts.Add(new(LineBreak));
		}
		
		return new([..lines], target, [.._sections.Select(Build)], [.._tags]);
	}
	
	private DocumentationSection Build((Token? Label, List<DocumentationPart> Parts) section)
	{
		var (label, parts) = section;
		while (parts is [{ Link: null } first, ..] && string.IsNullOrWhiteSpace(first.Text))
			parts.RemoveAt(0);
		
		while (parts is [.., { Link: null } last] && string.IsNullOrWhiteSpace(last.Text))
			parts.RemoveAt(parts.Count - 1);
		
		if (label is { Type: TokenType.KeywordUse } use && parts is [{ Link: not null }, _, ..])
			Report(use.SourceLocation, "Unexpected text after '@use'");
		
		return new(label, [..parts]);
	}
	
	private static string FindFence(ReadOnlySpan<char> text)
	{
		var marker = text.TrimStart();
		var info = marker.TrimStart('`');
		return marker.Length - info.Length < 3 || info.Contains('`')
			? ""
			: new string('`', marker.Length - info.Length);
	}
	
	private int ParseLabel(ISource source, int start, int end, ref List<DocumentationPart> parts)
	{
		var position = SkipSpaces(source, start, end);
		if (position == end || FindLabel(source, position) is not { } label)
			return start;
		
		parts = [];
		_sections.Add((label, parts));
		var marker = label.Type == TokenType.Identifier ? position + 1 : label.SourceLocation.Range.End;
		_tags.Add(new(source, new(position, marker)));
		position = SkipSpaces(source, label.SourceLocation.Range.End, end);
		if (label.Type != TokenType.KeywordUse)
			return position;
		
		if (position < end && source[position] == '[')
			return ParseLink(source, position, position, end, parts);
		
		Report(label.SourceLocation, "Expected '[' after '@use'");
		return position;
	}
	
	private static Token? FindLabel(ISource source, int position)
	{
		if (source[position] != '@' || char.IsLetterOrDigit(source[position - 1]))
			return null;
		
		var label = new Scanner(source).ScanToken(position + 1).Token;
		return label.Type == TokenType.Identifier || TokenTypeInfo.GetKeyword(label.Text) == label.Type ? label : null;
	}
	
	private static int SkipSpaces(ISource source, int position, int end)
	{
		while (position < end && char.IsWhiteSpace(source[position]))
			position++;
		
		return position;
	}
	
	private void ParseText(ISource source, int position, int end, List<DocumentationPart> parts)
	{
		while (position < end)
		{
			var text = source.GetText(new(position, end));
			if (text is ['@', '[', ..])
			{
				position = ParseLink(source, position, position + 1, end, parts);
				continue;
			}
			
			var length = text is ['@', '@', ..] ? 2 : text[0] == '`' ? FindCodeLength(text) : FindPlainLength(text);
			parts.Add(text is ['@', '@', ..]
				? new("@")
				: new(text[..length].ToString(), Label: FindLabel(source, position)));
			
			position += length;
		}
	}
	
	private static int FindPlainLength(ReadOnlySpan<char> text) =>
		text[1..].IndexOfAny('@', '`') is >= 0 and var next ? next + 1 : text.Length;
	
	private static int FindCodeLength(ReadOnlySpan<char> text)
	{
		var opening = text.Length - text.TrimStart('`').Length;
		for (var position = opening; position < text.Length;)
		{
			var run = text.Length - position - text[position..].TrimStart('`').Length;
			position += Math.Max(run, 1);
			if (run == opening)
				return position;
		}
		
		return opening;
	}
	
	private int ParseLink(ISource source, int start, int open, int end, List<DocumentationPart> parts)
	{
		var scanner = new Scanner(source);
		var tokens = new List<Token>();
		var position = open;
		var depth = 0;
		do
		{
			var token = scanner.ScanToken(position).Token;
			position = token.SourceLocation.Range.End;
			if (token.Type == TokenType.EndOfFile || position > end)
			{
				Report(new(source, new(open, open + 1)), "Expected ']' to close this '['");
				parts.Add(new(source.GetText(new(start, end)).ToString()));
				return end;
			}
			
			depth += token.Type == TokenType.OpOpenBracket ? 1 : token.Type == TokenType.OpCloseBracket ? -1 : 0;
			if (!token.Type.IsFiltered)
				tokens.Add(token);
		} while (depth > 0);
		
		var name = new SourceLocation(source, new(open + 1, position - 1));
		var isKeyword = start < open && source[open + 1] == '$';
		_tags.Add(new(source, new(start, isKeyword ? open + 2 : open + 1)));
		_tags.Add(new(source, new(position - 1, position)));
		parts.Add(isKeyword
			? ParseKeyword(tokens, name)
			: new(name.GetText().ToString(), ParseName(tokens, name)));
		
		return position;
	}
	
	private DocumentationPart ParseKeyword(List<Token> tokens, SourceLocation location)
	{
		var written = tokens[2];
		var part = new DocumentationPart(location.GetText()[1..].ToString());
		if (written.Type == TokenType.Identifier && TokenTypeInfo.GetContextualKeyword(written.Text) is { } contextual)
			written = written with { Type = contextual };
		else if (TokenTypeInfo.GetKeyword(written.Text) != written.Type)
		{
			if (written.Type == TokenType.Identifier)
				Report(written.SourceLocation, $"'{written.Text}' is not a keyword",
					DiagnosticReporter.FindBestMatch(written.Text, TokenType.KeywordNames));
			else
				Report(written.SourceLocation, "Expected a keyword");
			
			return part;
		}
		
		if (tokens.Count <= 4)
			return part with { Text = written.Text, Keyword = written };
		
		Report(tokens[3].SourceLocation, "Expected ']'");
		return part;
	}
	
	private DocumentationLink? ParseName(List<Token> tokens, SourceLocation location)
	{
		var path = new List<Token>();
		var index = 0;
		do
		{
			var name = tokens[++index];
			if (name.Type == TokenType.OpOpenBracket)
			{
				var range = name.SourceLocation.Range.Join(tokens[++index].SourceLocation.Range);
				name = new(TokenType.OpOpenBracket, location.Source, range);
			}
			else if (name.Type is TokenType.OpCloseBracket or TokenType.OpDot or TokenType.Invalid)
			{
				Report(name.SourceLocation, "Expected a name");
				return null;
			}
			
			path.Add(name);
		} while (tokens[++index].Type == TokenType.OpDot);
		
		return new(location, [..path], [..tokens[index..^1]]);
	}
	
	private void Report(SourceLocation location, string message, string? match = null) =>
		diagnostics.Add(DiagnosticReporter.WithSuggestion(
			new(DiagnosticSeverity.Warning, location, message) { Lint = Lints.Documentation }, match));
}