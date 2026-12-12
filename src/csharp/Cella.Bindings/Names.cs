using System.Text.RegularExpressions;
using Cella.Core.Symbols;
using Cella.Core.Text;

namespace Cella.Bindings;

internal sealed partial class Names(LibraryConfig config)
{
	[GeneratedRegex("[A-Z]+(?![a-z])[0-9]*|[A-Z]?[a-z]+[0-9]*|[0-9]+")]
	private static partial Regex Word { get; }
	
	public string GetTypeName(string name) => config.Rename.TryGetValue(name, out var chosen)
		? chosen
		: Pascal(StartWithLetter(WithoutPrefix(name), 0));
	
	public string GetValueName(string name) => config.Rename.TryGetValue(name, out var chosen)
		? chosen
		: Camel(StartWithLetter(WithoutPrefix(name), 0));
	
	public static string GetMemberName(string name) => Camel(Split(name));
	
	public static string Combine(string type, string member) => type + Pascal(Split(member));
	
	public string[] GetCaseNames(IReadOnlyList<string> sources)
	{
		var words = sources.Select(WithoutPrefix).ToArray();
		var limit = words.Length < 2 ? 0 : words.Min(static parts => parts.Length) - 1;
		var start = CountShared(limit, index => words.Select(parts => parts[index]));
		var end = CountShared(limit - start, index => words.Select(parts => parts[^(index + 1)]));
		return
		[
			..sources.Zip(words, (source, parts) => config.Rename.TryGetValue(source, out var chosen)
				? chosen
				: Camel(StartWithLetter(parts[..^end], start)))
		];
	}
	
	private static int CountShared(int limit, Func<int, IEnumerable<string>> getWords)
	{
		var count = 0;
		while (count < limit && getWords(count).Distinct().Count() == 1)
			count++;
		
		return count;
	}
	
	private string[] WithoutPrefix(string name)
	{
		var prefix = config.Prefixes
			.Where(prefix => name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal))
			.MaxBy(static prefix => prefix.Length);
		
		var words = Split(name[(prefix?.Length ?? 0)..]);
		return words.Length == 0 || char.IsAsciiDigit(words[0][0]) ? Split(name) : words;
	}
	
	private static string[] StartWithLetter(string[] words, int start)
	{
		while (start > 0 && char.IsAsciiDigit(words[start][0]))
			start--;
		
		return words[start..];
	}
	
	private static string[] Split(string name) => [..Word.Matches(name).Select(static match => match.Value)];
	
	private static string Pascal(string[] words) => string.Concat(words.Select(Capitalize));
	
	private static string Camel(string[] words)
	{
		if (words.Length == 0)
			return "_";
		
		var name = words[0].ToLowerInvariant() + Pascal(words[1..]);
		return TokenType.GetKeyword(name) is null && !NativeSymbols.IsBuiltInName(name) ? name : $"{name}Value";
	}
	
	private static string Capitalize(string word) => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
}