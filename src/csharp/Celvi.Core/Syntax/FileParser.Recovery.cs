using System.Collections;
using System.Collections.Immutable;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax;

public sealed partial class FileParser
{
	private void RecoverTopLevel(ref int index, bool insideBlock)
	{
		var token = Tokens[index];
		var startsLine = index == 0 || token.Line != Tokens[index - 1].Line;
		var namesDeclaration = startsLine && Peek(index + 1, TokenType.OpColon);
		if (token.Text == "pvt" && !namesDeclaration)
		{
			Report(token, "Expected '{' after 'pvt'");
			index++;
			return;
		}
		
		if (token.Text == "pvt")
			Report(token, "Expected '{' after 'pvt'");
		else if (namesDeclaration && _operatorNames.Contains(token.Type))
			Report(token, "Cannot declare operators outside types");
		else if (namesDeclaration && token.Type == TokenType.KeywordNew)
			Report(token, "Cannot declare constructors outside types");
		else if (namesDeclaration && token.Type == TokenType.KeywordDrop)
			Report(token, "Cannot declare destructors outside types");
		else if (namesDeclaration && IsReservedWord(index))
			Report(token, DescribeReservedWord(token));
		else if (startsLine && !namesDeclaration && _declarationKinds.Contains(token.Text))
			Report(token, $"Expected a name before '{token.Text}'");
		else
			ReportUnexpected(token);
		
		index++;
		while (IsOnSameLine(index) && !Peek(index, TokenType.OpOpenBrace) && !Peek(index, TokenType.OpCloseBrace))
			index++;
		
		ResyncTopLevel(ref index, insideBlock);
	}
	
	private void ResyncTopLevel(ref int index, bool insideBlock = false)
	{
		// Skip until another declaration starts. If we encounter braces, keep skipping until closed
		var start = index;
		var braceCount = 0;
		var groupCount = 0;
		var loop = true;
		while (loop && !AtEnd(index))
		{
			switch (Tokens[index].Type)
			{
				case TokenType.OpOpenBracket when index > start && braceCount == 0 && groupCount == 0 &&
				                                  !IsOnSameLine(index):
					loop = false;
					break;
				
				case TokenType.OpOpenBrace:
					braceCount++;
					index++;
					break;
				
				case TokenType.OpCloseBrace when braceCount == 0 && insideBlock:
					loop = false;
					break;
				
				case TokenType.OpCloseBrace:
					braceCount--;
					index++;
					break;
				
				case TokenType.KeywordWhen when braceCount == 0:
					loop = false;
					break;
				
				case TokenType.OpOpenParen or TokenType.OpOpenBracket:
					groupCount++;
					index++;
					break;
				
				case TokenType.OpCloseParen or TokenType.OpCloseBracket:
					groupCount = Math.Max(groupCount - 1, 0);
					index++;
					break;
				
				case TokenType.Identifier:
					if (braceCount > 0 || groupCount > 0 ||
					    !StartsTopLevelDeclaration(index) && !StartsTopLevelForm(index))
						index++;
					else
						loop = false;
					
					break;
				
				default:
					if (braceCount == 0 && groupCount == 0 && StartsTopLevelForm(index))
						loop = false;
					else
						index++;
					
					break;
			}
		}
	}
	
	private bool StartsTopLevelForm(int index)
	{
		if (index == 0 || Tokens[index].Line == Tokens[index - 1].Line)
			return false;
		
		var token = Tokens[index];
		return _declarationKinds.Contains(token.Text) || _topLevelFormWords.Contains(token.Text) ||
		       Peek(index + 1, TokenType.OpColon) && (_operatorNames.Contains(token.Type) ||
		                                              _lifecycleKeywords.Contains(token.Type)) ||
		       LookAhead(() => FindUnnamedImplTarget(index) is not null);
	}
	
	private bool StartsTopLevelDeclaration(int index)
	{
		var keywordIndex = index;
		return Peek(index + 1, TokenType.OpColon) ||
		       Peek(index + 1, TokenType.OpOpenBracket) && IsOnSameLine(index + 1) ||
		       LookAhead(() => Match(ref keywordIndex, _topLevelContextualKeywords, _topLevelKeywords));
	}
	
	private static Dictionary<int, int> PairBraces(ImmutableArray<Token> tokens)
	{
		var pairs = new Dictionary<int, int>();
		var open = new Stack<int>();
		for (var i = 0; i < tokens.Length; i++)
		{
			if (tokens[i].Type == TokenType.OpOpenBrace)
				open.Push(i);
			else if (tokens[i].Type == TokenType.OpCloseBrace && open.TryPop(out var start))
				pairs[tokens[start].SourceLocation.Range.Start] = i;
		}
		
		return pairs;
	}
	
	private bool ClosesAfter(Token open, int index) =>
		_closingBraces.TryGetValue(open.SourceLocation.Range.Start, out var close) && close > index;
	
	private void SkipNestedDeclaration(ref int index)
	{
		var kind = FindDeclarationColon(index)!.Value + 1;
		var next = kind;
		var mark = KeywordMark;
		while (Match(ref next, _topLevelContextualKeywords, _visibilityKeywords))
			kind = next;
		
		RewindKeywords(mark);
		Report(Tokens[kind], $"Cannot nest '{Tokens[kind].Text}' declarations");
		ParseTopLevelDeclaration(ref index, [], null, true);
	}
	
	private bool StartsDeclarationInBody(int index) =>
		Tokens[index].Type == TokenType.Identifier && Tokens[index].Line != Tokens[index - 1].Line &&
		FindDeclarationColon(index) is { } colon && !AtEnd(colon + 1) && IsOnSameLine(colon + 1) &&
		_bodyDeclarationWords.Contains(Tokens[colon + 1].Text);
	
	private void SkipDeclaration(ref int index, int start, bool insideBlock = false)
	{
		if (index > start && !AtEnd(index) && StartsDeclarationInBody(index))
			return;
		
		var braceCount = 0;
		var parameterLists = new Stack<bool>();
		for (var i = start; !AtEnd(i); i++)
		{
			switch (Tokens[i].Type)
			{
				case TokenType.OpOpenBrace:
					braceCount++;
					break;
				
				case TokenType.OpCloseBrace:
					braceCount--;
					if (braceCount > 0)
						break;
					
					index = braceCount < 0 && insideBlock ? i : i + 1;
					return;
				
				case TokenType.OpOpenParen:
					parameterLists.Push(FollowsFun(i));
					break;
				
				case TokenType.OpCloseParen:
					parameterLists.TryPop(out _);
					break;
				
				case TokenType.Identifier when i > start && braceCount == 0 && !parameterLists.Contains(true) &&
				                               StartsDeclarationOnLine(i):
					index = i;
					return;
			}
		}
		
		ResyncTopLevel(ref index, insideBlock);
	}
	
	private bool FollowsFun(int index)
	{
		var keywordIndex = index - 1;
		return Match(ref keywordIndex, TokenType.KeywordFun);
	}
	
	private bool StartsDeclarationOnLine(int index) =>
		Tokens[index].Line != Tokens[index - 1].Line && StartsTopLevelDeclaration(index);
	
	private bool ResyncStatement(ref int index, int start)
	{
		var braces = 0;
		var brackets = 0;
		int? bracesAtError = null;
		for (var i = start + 1; !AtEnd(i); i++)
		{
			CountGroup(Tokens[i - 1].Type, ref braces, ref brackets);
			if (i < index)
				continue;
			
			bracesAtError ??= braces;
			if (!IsOnSameLine(i) && StartsDeclarationInBody(i) && (braces > 0 || bracesAtError > 0))
			{
				index = i;
				return true;
			}
			
			if (i == index && braces > 0 && !IsOnSameLine(i) && TokenSets.StatementKeywords.Contains(Tokens[i].Type))
				return false;
			
			if (braces > 0)
				continue;
			
			if (Tokens[i].Type == TokenType.OpCloseBrace ||
			    !IsOnSameLine(i) && Tokens[i].Type != TokenType.OpOpenBrace &&
			    (brackets <= 0 || TokenSets.StatementKeywords.Contains(Tokens[i].Type)))
			{
				index = i;
				return false;
			}
		}
		
		SkipUntil(ref index, TokenType.EndOfFile);
		return false;
	}
	
	private bool ResyncMember(ref int index, int start)
	{
		droppedMembers++;
		var braces = 0;
		var brackets = 0;
		int? bracesAtError = null;
		for (var i = start + 1; !AtEnd(i); i++)
		{
			CountGroup(Tokens[i - 1].Type, ref braces, ref brackets);
			if (i < index)
				continue;
			
			bracesAtError ??= braces;
			if (braces < 0 || braces == 0 && Tokens[i].Type == TokenType.OpCloseBrace)
			{
				index = i;
				return braces < 0;
			}
			
			if (IsOnSameLine(i))
				continue;
			
			if (braces <= bracesAtError && (StartsDeclarationInBody(i) || StartsMemberDeclaration(i)) ||
			    braces == 0 && brackets <= 0 && Tokens[i].Type != TokenType.OpOpenBrace &&
			    !ExpressionParser.ContinuesExpression(Tokens[i].Type))
			{
				index = i;
				return false;
			}
		}
		
		SkipUntil(ref index, TokenType.EndOfFile);
		return false;
	}
	
	private static void CountGroup(TokenType type, ref int braces, ref int brackets)
	{
		switch (type)
		{
			case TokenType.OpOpenBrace:
				braces++;
				break;
			
			case TokenType.OpCloseBrace:
				braces--;
				break;
			
			case TokenType.OpOpenParen or TokenType.OpOpenBracket:
				brackets++;
				break;
			
			case TokenType.OpCloseParen or TokenType.OpCloseBracket:
				brackets--;
				break;
		}
	}
	
	private void ReportUnclosed(Token openBrace) => Report(openBrace, "Expected '}' to close this '{'");
	
	private bool SkipStray(ref int index, TokenType expected)
	{
		if (!IsOnSameLine(index) || !IsOnSameLine(index + 1) || !Peek(index + 1, expected) || !IsStray(Tokens[index]))
			return false;
		
		ReportUnexpected(Tokens[index]);
		index++;
		return true;
	}
	
	private void SkipStrayBeforeWord(ref int index)
	{
		if (!IsOnSameLine(index) || !IsOnSameLine(index + 1) || !IsStray(Tokens[index]) ||
		    Tokens[index + 1].Text is not [var first, ..] || !char.IsLetter(first))
			return;
		
		ReportUnexpected(Tokens[index]);
		index++;
	}
	
	private delegate (T Result, int End) ParseFrom<T>(int start);
	
	private T ParseWithStrayRecovery<T>(ref int index, ParseFrom<T> parse, Action undo, out int deleted,
		Action? markBroken = null, Func<int, bool>? separates = null)
	{
		deleted = -1;
		var start = index;
		var line = Tokens[start].Line;
		var state = SaveState(start);
		var (result, end) = parse(start);
		var first = Diagnostics.ErrorsSince(state.Diagnostics).FirstOrDefault();
		var trails = first is null && EndsMidLine(end, line) && separates?.Invoke(end) != true;
		if (!trails && (first is null || first.Line != line) || HasLexicalErrors(start, end))
		{
			index = end;
			return result;
		}
		
		if (trails)
		{
			var rest = SaveState(end);
			var (_, restEnd) = parse(end);
			first = Diagnostics.ErrorsSince(rest.Diagnostics).FirstOrDefault(error => error.Line == line);
			var trailing = Diagnostics.ErrorsSince(rest.Diagnostics).Where(error => error.Line == line).ToList();
			RestoreState(rest, restEnd);
			undo();
			RestoreState(state, end);
			(_, end) = parse(start);
			Diagnostics.AddRange(trailing);
		}
		
		var original = Diagnostics.CountErrorsSince(state.Diagnostics);
		var reported = Diagnostics.ErrorsSince(state.Diagnostics).Where(error => error.Line == line).ToList();
		var at = first is null ? end : FindTokenAt(first.SourceLocation.Range.Start, start);
		int[] candidates = first is null ? [at - 1, at] : [at - 1, at, at + 1, ..FindUnclosedOpeners(start, at)];
		foreach (var i in candidates)
		{
			if (i <= start || AtEnd(i + 1) || !IsOnSameLine(i) || !IsOnSameLine(i + 1) || !IsDeletable(Tokens[i]))
				continue;
			
			RestoreState(state, end);
			undo();
			var tokens = Delete(i);
			try
			{
				(result, end) = parse(start);
			}
			finally
			{
				Unbind(tokens);
			}
			
			if (end >= i)
				end++;
			
			var errors = Diagnostics.ErrorsSince(state.Diagnostics).ToList();
			if (errors.Any(error => error.Line == line) || errors.Count + reported.Count > original ||
			    end <= start || EndsMidLine(end, line))
				continue;
			
			if (reported.Count == 0)
				ReportUnexpected(Tokens[i]);
			else
				Diagnostics.AddRange(reported);
			
			markBroken?.Invoke();
			deleted = i;
			index = end;
			return result;
		}
		
		RestoreState(state, end);
		undo();
		(result, end) = parse(start);
		index = end;
		return result;
	}
	
	private bool EndsMidLine(int end, int line) =>
		!AtEnd(end) && Tokens[end].Line == line && !Peek(end, TokenType.OpCloseBrace);
	
	private IEnumerable<int> FindUnclosedOpeners(int start, int end)
	{
		var open = new Stack<int>();
		for (var i = start; i < end && !AtEnd(i); i++)
		{
			if (Tokens[i].Type is TokenType.OpOpenParen or TokenType.OpOpenBracket)
				open.Push(i);
			else if (Tokens[i].Type is TokenType.OpCloseParen or TokenType.OpCloseBracket)
				open.TryPop(out _);
		}
		
		return open;
	}
	
	private int FindTokenAt(int offset, int start)
	{
		var i = start;
		for (; !AtEnd(i) && Tokens[i].Line == Tokens[start].Line; i++)
		{
			if (Tokens[i].SourceLocation.Range.Start >= offset)
				return i;
		}
		
		return i;
	}
	
	private static bool IsDeletable(Token token) =>
		TokenType.GetOperator(token.Text) is not null && token.Type is not (TokenType.OpOpenBrace or
			TokenType.OpCloseBrace or TokenType.OpColon or TokenType.OpEqual or TokenType.OpArrow or
			TokenType.OpFatArrow);
	
	private static bool IsStray(Token token) =>
		TokenType.GetOperator(token.Text) is not null && token.Type is not (TokenType.OpOpenBrace or
			TokenType.OpCloseBrace or TokenType.OpOpenParen or TokenType.OpOpenBracket or TokenType.OpColon);
	
	private readonly record struct ParseState
	(
		int Index,
		int Diagnostics,
		int Keywords,
		int Attributed,
		int Dropped,
		int DroppedNames,
		int Parsed,
		int Inactive
	);
	
	private delegate bool CutTest(int index, bool isOutside, int groups);
	
	private ParseState SaveState(int index) => new(index, Diagnostics.Mark, KeywordMark, attributedErrors,
		droppedMembers, _droppedNames.Count, _parsedDeclarations.Count, _inactiveRanges.Count);
	
	private bool HasErrorsSince(ParseState state) => Diagnostics.CountErrorsSince(state.Diagnostics) > 0;
	
	private static bool HasNestedStatementAt(IStatementNode root, int offset)
	{
		var pending = new Stack<object>([root]);
		while (pending.TryPop(out var node))
		{
			if (node != root && node is IStatementNode statement && statement.SourceLocation.Range.Start == offset)
				return true;
			
			foreach (var property in node.GetType().GetProperties())
			{
				if (property.GetIndexParameters().Length > 0)
					continue;
				
				switch (property.GetValue(node))
				{
					case string:
						break;
					
					case IEnumerable items when !IsDefaultArray(items):
						foreach (var item in items)
						{
							if (item is not null && IsSyntaxNode(item))
								pending.Push(item);
						}
						
						break;
					
					case { } value when IsSyntaxNode(value):
						pending.Push(value);
						break;
				}
			}
		}
		
		return false;
	}
	
	private static bool IsSyntaxNode(object value) =>
		value.GetType().Namespace == typeof(IStatementNode).Namespace;
	
	private static bool IsDefaultArray(object items) =>
		items.GetType() is { IsGenericType: true } type &&
		type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) &&
		type.GetProperty(nameof(ImmutableArray<object>.IsDefault))!.GetValue(items) is true;
	
	private bool HasLexicalErrors(int start, int end)
	{
		for (var i = start; i < end && !AtEnd(i); i++)
		{
			if (Tokens[i].Error is not null)
				return true;
		}
		
		return false;
	}
	
	private void RestoreState(ParseState state, int end)
	{
		Diagnostics.Rollback(state.Diagnostics);
		RewindKeywords(state.Keywords);
		attributedErrors = state.Attributed;
		droppedMembers = state.Dropped;
		_droppedNames.RemoveRange(state.DroppedNames, _droppedNames.Count - state.DroppedNames);
		_parsedDeclarations.RemoveRange(state.Parsed, _parsedDeclarations.Count - state.Parsed);
		_inactiveRanges.RemoveRange(state.Inactive, _inactiveRanges.Count - state.Inactive);
		var offset = Tokens[state.Index].SourceLocation.Range.Start;
		_brokenStatements.RemoveWhere(statement => statement.SourceLocation.Range.Start >= offset);
		_brokenDeclarations.RemoveWhere(declaration => declaration.SourceLocation.Range.Start >= offset);
		_declarationsWithErrors.RemoveWhere(declaration => declaration.SourceLocation.Range.Start >= offset);
		_missingBodies.RemoveWhere(declaration => declaration.SourceLocation.Range.Start >= offset);
		_incompleteHeaders.RemoveAll(header => header.Identifier.SourceLocation.Range.Start >= offset);
		var cleared = Math.Min(end + 1, _lexicalReported.Length) - state.Index;
		if (cleared > 0)
			Array.Clear(_lexicalReported, state.Index, cleared);
	}
	
	private int? FindCut(int start, int end, bool includesEnd, CutTest test)
	{
		var candidates = new List<(int Index, bool IsOutside, int Groups)>();
		var open = new Stack<(List<(int, bool, int)> Lines, bool HoldsCode)>();
		var groups = 0;
		for (var i = start + 1; i <= end && i <= Tokens.Length; i++)
		{
			switch (Tokens[i - 1].Type)
			{
				case TokenType.OpOpenBrace:
					open.Push(([], !OpensDeclarations(i - 1)));
					break;
				
				case TokenType.OpCloseBrace when open.Count == 0:
					return FirstCut(candidates, test);
				
				case TokenType.OpCloseBrace:
					open.Pop();
					break;
				
				case TokenType.OpOpenParen or TokenType.OpOpenBracket:
					groups++;
					break;
				
				case TokenType.OpCloseParen or TokenType.OpCloseBracket:
					groups--;
					break;
			}
			
			if ((i < end || includesEnd && i == end) && !AtEnd(i) && StartsLine(i))
				(open.TryPeek(out var inner) ? inner.Lines : candidates).Add((i, open.Count == 0, groups));
		}
		
		candidates.AddRange(open.SelectMany(inner => inner.HoldsCode
			? inner.Lines
			: inner.Lines.Where(line => StartsNestedDeclaration(line.Item1))));
		
		return FirstCut(candidates, test);
	}
	
	private bool OpensDeclarations(int brace)
	{
		var header = StartsLine(brace) ? brace - 1 : brace;
		while (header > 0 && !StartsLine(header))
			header--;
		
		return _declarationBlockWords.Contains(Tokens[header].Text) || DeclaresNestedKind(header);
	}
	
	private bool StartsNestedDeclaration(int index) => StartsUse(index) || DeclaresNestedKind(index);
	
	private bool StartsBracketedDeclaration(int index) =>
		Tokens[index].Type == TokenType.Identifier && Peek(index + 1, TokenType.OpOpenBracket) &&
		FindDeclaredKind(index) is { } kind &&
		(TokenSets.MemberKinds.Contains(Tokens[kind].Text) || _bodyDeclarationWords.Contains(Tokens[kind].Text));
	
	private bool DeclaresNestedKind(int header) =>
		FindDeclaredKind(header) is { } kind && _nestedKinds.Contains(Tokens[kind].Text);
	
	private int? FindDeclaredKind(int header)
	{
		if (FindDeclarationColon(header) is not { } colon)
			return null;
		
		var kind = colon + 1;
		while (!AtEnd(kind) && IsOnSameLine(kind) && TokenSets.MemberModifiers.Contains(Tokens[kind].Text))
			kind++;
		
		return !AtEnd(kind) && IsOnSameLine(kind) ? kind : null;
	}
	
	private int? FindDeclarationColon(int header)
	{
		var colon = Tokens[header].Type == TokenType.OpOpenBracket ? header : header + 1;
		if (Peek(colon, TokenType.OpOpenBracket))
		{
			var depth = 0;
			for (; !AtEnd(colon) && (colon == header || IsOnSameLine(colon)); colon++)
			{
				if (Peek(colon, TokenType.OpOpenBracket))
					depth++;
				else if (Peek(colon, TokenType.OpCloseBracket) && --depth == 0)
					break;
			}
			
			if (depth != 0)
				return null;
			
			colon++;
		}
		
		return !AtEnd(colon) && IsOnSameLine(colon) && Peek(colon, TokenType.OpColon) ? colon : null;
	}
	
	private static int? FirstCut(List<(int Index, bool IsOutside, int Groups)> candidates, CutTest test) =>
		candidates.OrderBy(static candidate => candidate.Index)
			.Where(candidate => test(candidate.Index, candidate.IsOutside, candidate.Groups))
			.Select(static candidate => (int?)candidate.Index)
			.FirstOrDefault();
	
	private bool StartsDeclarationCut(int index, bool isOutside, int groups) =>
		StartsMemberDeclaration(index) || StartsDeclarationInBody(index) || StartsNestedDeclaration(index) ||
		StartsBracketedDeclaration(index) || isOutside && groups <= 0 && StartsDeclarationOnLine(index);
	
	private bool StartsStatementCut(int index)
	{
		if (Tokens[index].Type is TokenType.OpOpenBrace or TokenType.KeywordElse ||
		    ExpressionParser.ContinuesExpression(Tokens[index].Type))
			return false;
		
		var state = SaveState(index);
		var end = index;
		bool parsed;
		try
		{
			parsed = ParseStatement(ref end) is not null && !HasErrorsSince(state) &&
			         (!IsOnSameLine(end) || Peek(end, TokenType.OpCloseBrace));
		}
		catch (ParseException)
		{
			parsed = false;
		}
		
		RestoreState(state, end);
		return parsed;
	}
	
	private int? FindDeclarationCut(int start, int end, ParseState state, bool parsed, bool allowsComma)
	{
		var trails = parsed && IsOnSameLine(end) && !Peek(end, TokenType.OpCloseBrace) &&
		             !(allowsComma && Peek(end, TokenType.OpComma));
		
		return HasErrorsSince(state) || trails || HasLexicalErrors(start, end)
			? FindCut(start, end, !parsed, StartsDeclarationCut)
			: null;
	}
	
	private bool ParseTopLevelWithCuts(ref int index, List<IDeclarationNode> declarations, Token? block,
		bool insideBraces = false)
	{
		var count = declarations.Count;
		return ParseWithStrayRecovery(ref index, start =>
		{
			var end = start;
			var parsed = ParseTopLevelCut(ref end, declarations, block, insideBraces);
			return (parsed, end);
		}, () => declarations.RemoveRange(count, declarations.Count - count), out _, () =>
		{
			_brokenDeclarations.UnionWith(declarations.Skip(count));
			_declarationsWithErrors.UnionWith(declarations.Skip(count));
		});
	}
	
	private bool ParseTopLevelCut(ref int index, List<IDeclarationNode> declarations, Token? block,
		bool insideBraces)
	{
		var start = index;
		var count = declarations.Count;
		var state = SaveState(index);
		var parsed = ParseTopLevelDeclaration(ref index, declarations, block, insideBraces);
		if (FindDeclarationCut(start, index, state, parsed, false) is not { } cut)
			return parsed;
		
		RestoreState(state, index);
		declarations.RemoveRange(count, declarations.Count - count);
		index = start;
		var tokens = Bound(cut);
		try
		{
			return ParseTopLevelDeclaration(ref index, declarations, block, insideBraces);
		}
		finally
		{
			Unbind(tokens);
		}
	}
}