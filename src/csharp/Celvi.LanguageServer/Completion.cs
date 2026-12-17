using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Celvi.Core.Binding;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.LanguageServer;

public static partial class Completion
{
	public const string Placeholder = "celviCompletionProbe";
	
	private const int PlainText = 1;
	private const int Snippet = 2;
	
	private enum ItemKind
	{
		Method = 2,
		Function = 3,
		Field = 5,
		Variable = 6,
		Class = 7,
		Interface = 8,
		Module = 9,
		Reference = 18,
		Property = 10,
		Enum = 13,
		Keyword = 14,
		EnumMember = 20,
		Constant = 21,
		Struct = 22,
		TypeParameter = 25
	}
	
	private static readonly string[] _statementKeywords =
	[
		"val", "var", "const", "ret", "if", "else", "for", "loop", "while", "do", "break", "cont", "match", "when",
		"atomic", "panic", "drop", "defer"
	];
	
	private static readonly string[] _expressionKeywords =
	[
		"true", "false", "null", "undef", "default", "new", "self", "imm", "own", "if", "match", "sizeOf",
		"alignOf", "nameOf"
	];
	
	private static readonly string[] _typeKeywords = ["dyn", "fun", "imm", ..NativeSymbols.GenericNames];
	
	private static readonly string[] _requirementKeywords =
		["copy", "default", "ext", "drop", "null", "atomic", "new", "fun"];
	
	private static readonly string[] _constraintKeywords = ["const", "trait", .._requirementKeywords];
	
	private static readonly string[] _declarationKeywords =
	[
		"fun", "rec", "enum", "union", "trait", "impl", "const", "val", "var", "ext", "pub", "pvt", "mod", "op",
		"prop", "get", "set", "req", "weak"
	];
	
	private static readonly string[] _topLevelKeywords = ["mod", "use", "ext", "pub", "pvt"];
	
	private static readonly HashSet<string> _completionKeywords =
	[
		"ret", "if", "while", "match", "in", "is", "panic", "drop", "own", "break", "cont", "impl", "req"
	];
	
	private static readonly HashSet<char> _operatorCharacters = [..".=+-*/%&|^<>!"];
	
	private static readonly HashSet<string> _spacedOperators =
	[
		"=", "+", "-", "*", "/", "%", "&", "|", "^", "<<", ">>", "<", ">", "<=", ">=", "==", "!=", "&&", "||", "+=",
		"-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "+%", "-%", "*%", "..", "..=", "=>", "->"
	];
	
	public static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c == '_';
	
	public static bool FollowsCompletionKeyword(string text, int offset)
	{
		var end = offset;
		while (end > 0 && text[end - 1] is ' ' or '\t')
			end--;
		
		var start = FindNameStart(text, end);
		return end < offset && _completionKeywords.Contains(text[start..end]);
	}
	
	public static bool FollowsOperator(string text, int offset)
	{
		var end = offset;
		while (end > 0 && text[end - 1] is ' ' or '\t')
			end--;
		
		var start = end;
		while (start > 0 && _operatorCharacters.Contains(text[start - 1]))
			start--;
		
		return end < offset && _spacedOperators.Contains(text[start..end]);
	}
	
	[GeneratedRegex("^[ \t]*///(?!/)")]
	private static partial Regex CommentStart { get; }
	
	[GeneratedRegex(@"(^[ \t]*///[ \t]*@\w*|(@|^[ \t]*///[ \t]*@use[ \t]+)(?<open>\[)([^\[\]]|\[\])*)$")]
	private static partial Regex CommentName { get; }
	
	[GeneratedRegex(@"^([^\[\]]|\[\])*\]")]
	private static partial Regex LinkEnd { get; }
	
	[GeneratedRegex(@"(?<![\p{L}\p{N}])@\[\$\w*$")]
	private static partial Regex KeywordLink { get; }
	
	public static bool IsDocumentation(string text, int offset) =>
		CommentStart.IsMatch(text[FindLineStart(text, offset)..offset]);
	
	public static string? FindLinkCloser(string text, int offset)
	{
		var name = CommentName.Match(text[FindLineStart(text, offset)..offset]);
		if (!name.Success)
			return null;
		
		var lineEnd = text.IndexOf('\n', offset) is >= 0 and var end ? end : text.Length;
		return !name.Groups["open"].Success || LinkEnd.IsMatch(text[offset..lineEnd]) ? "" : "]";
	}
	
	public static bool IsKeywordLink(string text, int offset) =>
		KeywordLink.IsMatch(text[FindLineStart(text, offset)..offset]);
	
	public static JsonObject ToKeywordList(string closer) => new()
	{
		["isIncomplete"] = false,
		["items"] = new JsonArray([
			..TokenType.KeywordNames.Order(StringComparer.Ordinal).Select((keyword, index) => (JsonNode)new JsonObject
			{
				["label"] = keyword,
				["kind"] = (int)ItemKind.Keyword,
				["sortText"] = $"{index:D6}",
				["insertText"] = keyword + closer
			})
		])
	};
	
	private static int FindLineStart(string text, int offset) =>
		offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
	
	private enum Frame
	{
		String,
		Hole,
		Brace
	}
	
	public static string? FindHoleCloser(string text, int offset)
	{
		var lineStart = FindLineStart(text, offset);
		var frames = new Stack<Frame>();
		if (!Scan(text, lineStart, offset, frames, out _) || !frames.TryPeek(out var top) || top != Frame.Hole)
			return null;
		
		var depth = frames.Count;
		var lineEnd = text.IndexOf('\n', offset);
		if (lineEnd < 0)
			lineEnd = text.Length;
		
		Scan(text, offset, lineEnd, new Stack<Frame>(frames.Reverse()), out var lowest);
		if (lowest < depth)
			return "";
		
		frames.Pop();
		Scan(text, offset, lineEnd, frames, out lowest);
		return lowest < depth - 1 ? "}" : "}\"";
	}
	
	private static bool Scan(string text, int start, int end, Stack<Frame> frames, out int lowest)
	{
		lowest = frames.Count;
		var escaped = false;
		for (var i = start; i < end; i++)
		{
			var c = text[i];
			if (frames.TryPeek(out var top) && top == Frame.String)
			{
				if (escaped)
					escaped = false;
				else if (c == '\\')
					escaped = true;
				else if (c == '"')
					frames.Pop();
				else if (c == '{')
					frames.Push(Frame.Hole);
			}
			else if (c == '"')
				frames.Push(Frame.String);
			else if (c == '{' && frames.Count > 0)
				frames.Push(Frame.Brace);
			else if (c == '}' && frames.Count > 0)
				frames.Pop();
			else if (c == '/' && i + 1 < end && text[i + 1] == '/')
				return false;
			else if (c == '\'')
				i = SkipCharacter(text, i, end);
			
			lowest = Math.Min(lowest, frames.Count);
		}
		
		return true;
	}
	
	private static int SkipCharacter(string text, int start, int end)
	{
		for (var i = start + 1; i < end; i++)
		{
			if (text[i] == '\\')
				i++;
			else if (text[i] == '\'')
				return i;
		}
		
		return end;
	}
	
	public static JsonObject Empty() => new() { ["isIncomplete"] = false, ["items"] = new JsonArray() };
	
	public static int FindNameStart(string text, int offset)
	{
		var start = offset;
		while (start > 0 && IsNameCharacter(text[start - 1]))
			start--;
		
		return start;
	}
	
	public static JsonObject ToDocumentationList(CompletionProbe probe, string closer)
	{
		var items = new JsonArray();
		foreach (var overloads in probe.Candidates.GroupBy(NameOf))
		{
			Add(overloads.First(), overloads.Key);
			if (overloads.Skip(1).Any())
				foreach (var overload in overloads)
					if (overload.Symbol is FunctionSymbol function)
						Add(overload, overloads.Key + Documentation.DescribeSignature(function, function.IsConversion));
		}
		
		foreach (var label in probe.Labels)
			items.Add(new JsonObject
			{
				["label"] = label.Representation,
				["kind"] = (int)ItemKind.Keyword,
				["sortText"] = $"{items.Count:D6}"
			});
		
		return new() { ["isIncomplete"] = false, ["items"] = items };
		
		void Add(CompletionCandidate candidate, string label) => items.Add(new JsonObject
		{
			["label"] = label,
			["kind"] = (int)KindOf(candidate.Symbol),
			["detail"] = SemanticModel.Describe(candidate),
			["documentation"] = ToMarkdown(Summarize(probe, candidate)),
			["sortText"] = $"{items.Count:D6}",
			["insertText"] = label + closer
		});
	}
	
	private static string Summarize(CompletionProbe probe, CompletionCandidate candidate) =>
		Markdown.Summarize(probe.Documentation?.Find(candidate.Symbol) ?? []);
	
	public static JsonObject ToList(CompletionProbe? probe, string text, int inserted)
	{
		var items = new JsonArray();
		IEnumerable<string> keywords = (probe?.Place, probe?.Site) switch
		{
			(CompletionPlace.Name, CompletionSite.Statement) => _statementKeywords.Concat(_expressionKeywords)
				.ToOrderedSet(),
			(CompletionPlace.Name, _) => _expressionKeywords,
			(CompletionPlace.Type, _) => _typeKeywords,
			(CompletionPlace.Constraint, _) => _constraintKeywords,
			(CompletionPlace.Requirement, _) => _requirementKeywords,
			(CompletionPlace.Member or CompletionPlace.Trait or CompletionPlace.Label, _) => [],
			(_, CompletionSite.Declaration) => _declarationKeywords,
			(_, CompletionSite.TopLevel) => _topLevelKeywords,
			_ => []
		};
		
		if (probe is not null)
		{
			var insertsCall = !StartsOperand(text, probe.Offset);
			foreach (var group in probe.Candidates.Where(static candidate => IsListed(NameOf(candidate)))
				         .GroupBy(static candidate => (NameOf(candidate), IsFunction(candidate))))
				items.Add(group.Key.Item2
					? ToFunctionItem(probe, group.Key.Item1, [..group], insertsCall)
					: ToItem(probe, group.First()));
			
			foreach (var group in probe.Importable.Where(static candidate => IsListed(candidate.Import!.Name))
				         .GroupBy(static candidate => (Import: candidate.Import!, IsFunction(candidate))))
			{
				if (ToImportEdit(probe, group.Key.Import, text, inserted) is not { } edit)
					continue;
				
				var item = group.Key.Item2
					? ToFunctionItem(probe, group.Key.Import.Name, [..group], insertsCall)
					: ToItem(probe, group.First());
				
				item["labelDetails"]!["description"] = group.Key.Import.Module;
				item["additionalTextEdits"] = new JsonArray(edit);
				items.Add(item);
			}
		}
		
		var labels = items.Select(static item => (string)item!["label"]!).ToHashSet();
		foreach (var keyword in keywords.Where(labels.Add))
			items.Add(new JsonObject
			{
				["label"] = keyword,
				["kind"] = (int)ItemKind.Keyword,
				["sortText"] = $"3{keyword}"
			});
		
		return new() { ["isIncomplete"] = false, ["items"] = items };
	}
	
	public static JsonObject? ToSignatureHelp(CompletionCall call, Documentation? documentation)
	{
		var activeParameter = call.Argument;
		var functions = call.Candidates
			.Where(candidate => IsFunction(candidate) && NameOf(candidate) == call.Callee)
			.Select(static candidate => candidate.Function!.Value)
			.ToList();
		
		if (functions.Count == 0)
			return null;
		
		var signatures = new JsonArray();
		var activeSignature = -1;
		foreach (var function in functions)
		{
			var (label, ranges) = SemanticModel.DescribeSignature(function, true);
			if (activeSignature < 0 && ranges.Length > activeParameter)
				activeSignature = signatures.Count;
			
			var comment = documentation?.Find(function.Symbol) ?? [];
			signatures.Add(new JsonObject
			{
				["label"] = label,
				["parameters"] = new JsonArray([
					..ranges.Zip(SemanticModel.GetCallParameters(function), (range, index) => new JsonObject
					{
						["label"] = new JsonArray(range.Start, range.End),
						["documentation"] = ToMarkdown(DescribeParameter(function, index, comment))
					})
				])
			});
		}
		
		return new JsonObject
		{
			["signatures"] = signatures,
			["activeSignature"] = Math.Max(activeSignature, 0),
			["activeParameter"] = activeParameter
		};
		
		string DescribeParameter(FunctionInfo function, int index, ImmutableArray<DocumentationText> comment) =>
			function.Symbol.Parameters.ElementAtOrDefault(index) is { } parameter
				? string.Concat(comment.Where(text => text.Name == parameter.Name)
					.Select(static text => Markdown.Render(text)))
				: "";
	}
	
	public static JsonObject? ToMarkdown(string text) =>
		text.Length == 0 ? null : new JsonObject { ["kind"] = "markdown", ["value"] = text };
	
	private static string NameOf(CompletionCandidate candidate) => candidate.Symbol switch
	{
		FunctionSymbol function => function.DeclaredName,
		var symbol => symbol.Name
	};
	
	private static bool IsFunction(CompletionCandidate candidate) =>
		candidate is { Function: not null, Symbol: FunctionSymbol or MethodSymbol };
	
	private static bool IsListed(string name) =>
		name is [var first, ..] && (char.IsLetter(first) || first == '_') && name != "_" &&
		name.All(IsNameCharacter) && !name.Contains(Placeholder) && TokenTypeInfo.GetKeyword(name) is null;
	
	private static JsonObject ToItem(CompletionProbe probe, CompletionCandidate candidate)
	{
		var name = NameOf(candidate);
		return new JsonObject
		{
			["label"] = name,
			["kind"] = (int)KindOf(candidate.Symbol),
			["detail"] = SemanticModel.Describe(candidate),
			["labelDetails"] = new JsonObject { ["detail"] = SemanticModel.DescribeTail(candidate) },
			["documentation"] = ToMarkdown(Summarize(probe, candidate)),
			["sortText"] = $"{RankOf(probe, candidate)}{name}",
			["insertText"] = name,
			["insertTextFormat"] = PlainText
		};
	}
	
	private static bool StartsOperand(string text, int offset) =>
		offset < text.Length && (IsNameCharacter(text[offset]) || text[offset] is '(' or '"' or '\'');
	
	private static JsonObject ToFunctionItem(CompletionProbe probe, string name, List<CompletionCandidate> overloads,
		bool insertsCall)
	{
		var functions = overloads.Select(static overload => overload.Function!.Value).ToList();
		var detail = SemanticModel.Describe(overloads[0]);
		var labelDetails = new JsonObject { ["detail"] = SemanticModel.DescribeTail(overloads[0]) };
		if (overloads.Count > 1)
		{
			var others = overloads.Count == 2 ? "+1 overload" : $"+{overloads.Count - 1} overloads";
			detail += $" ({others})";
			labelDetails["description"] = others;
		}
		
		var documentation = Summarize(probe, overloads[0]);
		if (overloads.Count > 1)
			documentation =
				$"```celvi\n{string.Join('\n', overloads.Select(SemanticModel.Describe))}\n```\n\n{documentation}"
					.TrimEnd();
		
		var item = new JsonObject
		{
			["label"] = name,
			["kind"] = (int)(overloads.Any(static overload => overload.Symbol is MethodSymbol)
				? ItemKind.Method
				: ItemKind.Function),
			["detail"] = detail,
			["labelDetails"] = labelDetails,
			["documentation"] = ToMarkdown(documentation),
			["sortText"] = $"{overloads.Min(overload => RankOf(probe, overload))}{name}"
		};
		
		if (!insertsCall || probe.ExpectedType is FunctionType)
		{
			item["insertText"] = name;
			item["insertTextFormat"] = PlainText;
			return item;
		}
		
		var counts = functions.Select(static function => SemanticModel.GetCallParameters(function).Count())
			.ToOrderedSet();
		
		item["insertText"] = counts switch
		{
			[0] => $"{name}()$0",
			[var count] => $"{name}({string.Join(", ", Enumerable.Range(1, count).Select(static i => $"${{{i}}}"))})$0",
			_ => $"{name}($0)"
		};
		
		item["insertTextFormat"] = Snippet;
		return item;
	}
	
	private static int RankOf(CompletionProbe probe, CompletionCandidate candidate)
	{
		var fits = Fits(probe, candidate);
		return candidate.Import switch
		{
			{ InProject: true } => fits ? 40 : 41,
			not null => fits ? 50 : 51,
			_ when fits => 0,
			_ => candidate.Symbol is LocalVariableSymbol or ParameterSymbol or FieldSymbol or PropertySymbol ? 1 : 2
		};
	}
	
	private static bool Fits(CompletionProbe probe, CompletionCandidate candidate)
	{
		if (probe.Place == CompletionPlace.Member && candidate.Symbol is ModulePathSymbol)
			return true;
		
		if (probe.ExpectedType is not { } expected)
			return false;
		
		if (expected is FunctionType)
			return IsFunction(candidate);
		
		var type = candidate switch
		{
			{ Function: { } function } => function.Signature.ReturnType,
			{ Type: { } declared } => declared,
			{ Global: { } global } => global.Type,
			{ Symbol: LocalVariableSymbol local } => local.Type,
			{ Symbol: TypeSymbol named } => named,
			_ => null
		};
		
		return type is not null && (type == expected || type.OriginalDefinition == expected.OriginalDefinition);
	}
	
	private static JsonObject? ToImportEdit(CompletionProbe probe, CompletionImport import, string text, int inserted)
	{
		if (probe.File is not { } file)
			return null;
		
		var edit = ImportEdits.Create(file, import.Module, import.Name);
		return new JsonObject
		{
			["range"] = new JsonObject
			{
				["start"] = ToPosition(text, ToOriginal(edit.Location.Range.Start)),
				["end"] = ToPosition(text, ToOriginal(edit.Location.Range.End))
			},
			["newText"] = edit.NewText
		};
		
		int ToOriginal(int offset) => offset >= probe.Offset + inserted ? offset - inserted : offset;
	}
	
	private static JsonObject ToPosition(string text, int offset)
	{
		var lineStart = FindLineStart(text, offset);
		return new JsonObject { ["line"] = text.AsSpan(0, lineStart).Count('\n'), ["character"] = offset - lineStart };
	}
	
	private static ItemKind KindOf(Symbol symbol) => symbol switch
	{
		LocalVariableSymbol { IsConstant: true } => ItemKind.Constant,
		GlobalSymbol { IsConstant: true } => ItemKind.Constant,
		LocalVariableSymbol or GlobalSymbol or ParameterSymbol => ItemKind.Variable,
		FieldSymbol => ItemKind.Field,
		PropertySymbol => ItemKind.Property,
		EnumCaseSymbol => ItemKind.EnumMember,
		TraitSymbol or TraitType => ItemKind.Interface,
		TypeParameterSymbol => ItemKind.TypeParameter,
		TypeSymbol { OriginalDefinition: RecordSymbol { IsOwn: true } } => ItemKind.Class,
		TypeSymbol { OriginalDefinition: RecordSymbol } => ItemKind.Struct,
		TypeSymbol { OriginalDefinition: EnumSymbol } => ItemKind.Enum,
		ModulePathSymbol => ItemKind.Module,
		LabelSymbol => ItemKind.Reference,
		MethodSymbol => ItemKind.Method,
		FunctionSymbol => ItemKind.Function,
		_ => ItemKind.Keyword
	};
}