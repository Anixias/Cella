using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Syntax;

public sealed partial class FileParser
{
	private IDeclarationNode? ParseMember(ref int index, Token? block)
	{
		var attributes = ParseAttributes(ref index);
		var member = ParseMemberBody(ref index, block);
		if (attributes.Count == 0)
			return member;
		
		if (member is FieldNode field)
			return new FieldNode(field.Identifier, field.Type, field.Modifiers)
			{
				Visibility = field.Visibility,
				WriteVisibility = field.WriteVisibility,
				Attributes = [..attributes]
			};
		
		AttachAttributes(member, attributes);
		return member;
	}
	
	private void AttachAttributes(IDeclarationNode? member, List<AttributeNode> attributes)
	{
		if (member is FunctionNode { Identifier.Type: TokenType.Identifier } function)
			function.Attributes = [..attributes];
		else if (member is PropertyNode property)
			property.Attributes = [..attributes];
		else if (member is GlobalNode { IsConstant: true } constant)
			constant.Attributes = [..attributes];
		else if (member is not null)
			_misplacedAttributes[attributes[0].Hash.SourceLocation] =
				$"Cannot give attributes to {DescribeAttributeTarget(member)}";
	}
	
	private List<int>? templateNames;
	
	private bool StartsTemplate(int index) => (Peek(index, TokenType.KeywordFor) || Peek(index, TokenType.KeywordIf)) &&
	                                          !Peek(index + 1, TokenType.OpColon);
	
	private bool IsComputedName(int index) => templateNames is not null && index < Tokens.Length &&
	                                          Tokens[index].Type is TokenType.StringLiteral
		                                          or TokenType.InterpolatedStringLiteral;
	
	private bool IsMemberName(int index) => Peek(index, TokenType.Identifier) || IsComputedName(index);
	
	private void RecordComputedName(int index)
	{
		if (IsComputedName(index) && !templateNames!.Contains(index))
			templateNames.Add(index);
	}
	
	private bool MatchComputedName(ref int index, out Token name)
	{
		name = Tokens[index];
		if (!IsComputedName(index) || !Peek(index + 1, TokenType.OpColon))
			return false;
		
		RecordComputedName(index++);
		return true;
	}
	
	public TemplateNode? ParseTemplateAt(int start, ITypeNode? matchedType, bool inEnum)
	{
		var index = start;
		return ParseMemberTemplate(ref index, null, matchedType, inEnum);
	}
	
	private bool ParseTemplateBody(ref int index, Token? block, ITypeNode? matchedType, bool inEnum,
		List<EnumCaseNode> cases, List<IDeclarationNode> members)
	{
		if (Match(ref index, out var openBrace, TokenType.OpOpenBrace))
			return inEnum
				? ParseEnumBody(ref index, openBrace, block, matchedType, cases, members)
				: ParseMembers(ref index, openBrace, block, members);
		
		if (IsOnSameLine(index))
		{
			ReportExpected(index, "'{' or a new line");
			return false;
		}
		
		if (StartsTemplate(index))
		{
			if (ParseMemberTemplate(ref index, block, matchedType, inEnum) is not { } nested)
				return false;
			
			members.Add(nested);
			return true;
		}
		
		if (inEnum && !StartsEnumMember(index))
		{
			if (ParseEnumCase(ref index, matchedType) is not { } enumCase)
				return false;
			
			cases.Add(enumCase);
			return true;
		}
		
		var member = inEnum ? ParseEnumMember(ref index, block) : ParseMember(ref index, block);
		if (member is null)
			return false;
		
		members.Add(member);
		return true;
	}
	
	private delegate bool TemplateBodyParser(ref int index, List<IDeclarationNode> members,
		List<EnumCaseNode> cases, List<ITypeNode> traits);
	
	private TemplateNode? ParseMemberTemplate(ref int index, Token? block, ITypeNode? matchedType, bool inEnum) =>
		ParseTemplate(ref index, (ref i, members, cases, _) =>
			ParseTemplateBody(ref i, block, matchedType, inEnum, cases, members), false);
	
	public TemplateNode? ParseTopLevelTemplateAt(int start)
	{
		var index = start;
		return ParseTopLevelTemplate(ref index);
	}
	
	private TemplateNode? ParseTopLevelTemplate(ref int index) =>
		ParseTemplate(ref index, (ref i, members, _, _) => ParseTopLevelTemplateBody(ref i, members), false);
	
	private bool ParseTopLevelTemplateBody(ref int index, List<IDeclarationNode> declarations)
	{
		if (Match(ref index, out var openBrace, TokenType.OpOpenBrace))
		{
			while (!Match(ref index, TokenType.OpCloseBrace))
			{
				if (AtEnd(index))
				{
					ReportUnclosed(openBrace);
					return false;
				}
				
				if (!ParseTopLevelTemplateItem(ref index, declarations, true))
					RecoverTopLevel(ref index, true);
			}
			
			return true;
		}
		
		if (!IsOnSameLine(index))
			return ParseTopLevelTemplateItem(ref index, declarations, false);
		
		ReportExpected(index, "'{' or a new line");
		return false;
	}
	
	private bool ParseTopLevelTemplateItem(ref int index, List<IDeclarationNode> declarations, bool insideBraces)
	{
		var useIndex = index;
		if (MatchUse(ref useIndex, out var useToken))
		{
			Report(useToken, "Cannot generate imports");
			ParseImportExpression(ref useIndex);
			index = useIndex;
			return true;
		}
		
		var extIndex = index;
		if (StartsVisibleExternals(index) || Match(ref extIndex, _topLevelContextualKeywords, TokenType.KeywordExt))
		{
			Report(Tokens[index], "Cannot generate 'ext' blocks");
			var count = declarations.Count;
			var parsed = ParseTopLevelWithCuts(ref index, declarations, null, insideBraces);
			declarations.RemoveRange(count, declarations.Count - count);
			return parsed;
		}
		
		if (!StartsTemplate(index))
			return ParseTopLevelWithCuts(ref index, declarations, null, insideBraces);
		
		if (ParseTopLevelTemplate(ref index) is not { } nested)
			return false;
		
		declarations.Add(nested);
		return true;
	}
	
	public TemplateNode? ParseRequirementTemplateAt(int start)
	{
		var index = start;
		return ParseRequirementTemplate(ref index);
	}
	
	private TemplateNode? ParseRequirementTemplate(ref int index) =>
		ParseTemplate(ref index, (ref i, members, _, traits) => ParseRequirementBody(ref i, members, traits), true);
	
	private bool ParseRequirementBody(ref int index, List<IDeclarationNode> members, List<ITypeNode> traits)
	{
		if (Match(ref index, out var openBrace, TokenType.OpOpenBrace))
		{
			do
			{
				if (!ParseRequirementItem(ref index, members, traits))
					return false;
			} while (Match(ref index, TokenType.OpPlus));
			
			if (Match(ref index, TokenType.OpCloseBrace))
				return true;
			
			ReportUnclosed(openBrace);
			return false;
		}
		
		if (!IsOnSameLine(index))
			return ParseRequirementItem(ref index, members, traits);
		
		ReportExpected(index, "'{' or a new line");
		return false;
	}
	
	private bool ParseRequirementItem(ref int index, List<IDeclarationNode> members, List<ITypeNode> traits)
	{
		if (StartsTemplate(index))
		{
			if (ParseRequirementTemplate(ref index) is not { } nested)
				return false;
			
			members.Add(nested);
			return true;
		}
		
		if (!Peek(index, TokenType.Identifier) || _constraintKeywords.ContainsKey(Tokens[index].Text))
		{
			ReportExpected(index, "a trait");
			return false;
		}
		
		if (ParseConstraintType(ref index) is not { } trait)
			return false;
		
		traits.Add(trait);
		return true;
	}
	
	private TemplateNode? ParseTemplate(ref int index, TemplateBodyParser parseBody, bool isRequirement)
	{
		var start = index;
		var keyword = Tokens[index++];
		Token? binding = null;
		IExpressionNode? source = null;
		IExpressionNode? condition = null;
		try
		{
			if (keyword.Type == TokenType.KeywordFor)
			{
				if (!Match(ref index, out var name, TokenType.Identifier))
				{
					ReportExpected(index, "a name");
					return null;
				}
				
				binding = name;
				if (!Match(ref index, TokenType.KeywordIn))
				{
					ReportExpected(index, "'in'");
					return null;
				}
				
				source = ParseExpression(ref index);
			}
			else
				condition = ParseExpression(ref index);
		}
		catch (ParseException e)
		{
			AddParseError(e);
			return null;
		}
		
		var members = new List<IDeclarationNode>();
		var cases = new List<EnumCaseNode>();
		var traits = new List<ITypeNode>();
		var outerNames = templateNames;
		var names = new List<int>();
		templateNames = names;
		try
		{
			if (!parseBody(ref index, members, cases, traits))
				return null;
		}
		finally
		{
			templateNames = outerNames;
		}
		
		return new TemplateNode(keyword, [..members])
		{
			Cases = [..cases],
			Traits = [..traits],
			IsRequirement = isRequirement,
			NameIndexes = [..names],
			Binding = binding,
			Source = source,
			Condition = condition,
			SourceTokens = Tokens,
			Start = start,
			FileName = fileName,
			FullPath = fullPath,
			Flags = flags
		};
	}
	
	private List<AttributeNode> ParseAttributes(ref int index)
	{
		var attributes = new List<AttributeNode>();
		while (Match(ref index, out var hash, TokenType.OpHash))
			attributes.Add(new(hash, ParseExpression(ref index)));
		
		return attributes;
	}
	
	private static string DescribeAttributeTarget(IDeclarationNode member) => member switch
	{
		FunctionNode { Identifier.Type: not TokenType.Identifier } => "operators",
		FunctionNode => "functions",
		PropertyNode => "properties",
		ConstructorNode => "constructors",
		DestructorNode => "destructors",
		GlobalNode { IsConstant: true } => "constants",
		GlobalNode => "variables",
		TraitNode => "traits",
		ImplNode => "'impl' blocks",
		_ => "these declarations"
	};
	
	private IDeclarationNode? ParseMemberBody(ref int index, Token? block)
	{
		if (Match(ref index, out var lifecycleKeyword, _lifecycleKeywords))
			return ParseLifecycleMember(ref index, lifecycleKeyword, block);
		
		if (MatchOperatorName(ref index, out var symbol))
			return ParseOperatorMember(ref index, symbol, block);
		
		if (IsReservedWord(index) && Peek(index + 1, TokenType.OpColon))
		{
			Report(Tokens[index], DescribeReservedWord(Tokens[index]));
			return null;
		}
		
		if (MatchUse(ref index, out var useToken))
		{
			Report(useToken, "Cannot nest 'use' declarations");
			return null;
		}
		
		if (!Match(ref index, out var identifier, TokenType.Identifier) &&
		    !MatchComputedName(ref index, out identifier))
		{
			ReportUnexpected(Tokens[index]);
			return null;
		}
		
		RejectDiscardName(identifier);
		if (identifier.Text == "ext" && Peek(index, TokenType.OpOpenBrace))
		{
			Report(identifier, "Cannot nest 'ext' blocks");
			return null;
		}
		
		if (ParseTypeParameters(ref index) is not { } typeParameters)
			return null;
		
		RejectReservedNames(typeParameters);
		SkipStray(ref index, TokenType.OpColon);
		if (!Match(ref index, TokenType.OpColon))
		{
			Report(IsOnSameLine(index) ? Tokens[index] : identifier, $"Expected ':' after '{identifier.Text}'");
			return null;
		}
		
		var modifiers = ParseMemberModifiers(ref index, block);
		if (_nestedKinds.Contains(Tokens[index].Text))
		{
			Report(Tokens[index], $"Cannot nest '{Tokens[index].Text}' declarations");
			return null;
		}
		
		RejectBuiltInName(identifier);
		
		if (Tokens[index].Text == "ext" && Peek(index + 1, TokenType.KeywordFun) &&
		    !Peek(index + 2, TokenType.OpOpenBracket))
		{
			Report(Tokens[index], "Cannot declare 'ext' functions in types");
			return null;
		}
		
		var required = index;
		if (Match(ref required, out var requiredKeyword, _memberContextualKeywords, TokenType.KeywordReq) &&
		    IsOnSameLine(required) && (IsFunctionMember(required) || StartsConstant(required, IsFunctionMember)))
		{
			modifiers.Tokens.Add(requiredKeyword);
			index = required;
		}
		
		MatchConstant(ref index, modifiers, IsFunctionMember);
		MatchConstant(ref index, modifiers, StartsProperty);
		if (FindMisplacedFieldModifier(index) is var (location, message))
		{
			Report(location, message);
			return null;
		}
		
		if (IsFunctionMember(index))
		{
			RejectWriteRestriction(modifiers, "functions");
			Match(ref index, TokenType.KeywordFun);
			return ParseDeclaration(ref index, identifier, "function",
				(ref i) => ParseFunction(ref i, identifier, modifiers, false, typeParameters));
		}
		
		RejectMemberTypeParameters(typeParameters, index);
		if (Match(ref index, out var bindingKeyword, _bindingKeywords))
			return ParseStaticField(ref index, identifier, modifiers, bindingKeyword);
		
		if (StartsProperty(index))
			return ParseDeclaration(ref index, identifier, "property",
				(ref i) => ParseProperty(ref i, identifier, modifiers));
		
		// Fields
		return ParseField(ref index, identifier, modifiers);
	}
	
	private void RejectMemberTypeParameters(List<TypeParameterNode> typeParameters, int index)
	{
		if (typeParameters is not [var first, ..])
			return;
		
		var kind = StartsProperty(index) ? "properties" : Peek(index, TokenType.KeywordConst) ? "constants" : "fields";
		Report(first.SourceLocation, $"Cannot declare type parameters on {kind}");
	}
	
	private bool MatchOperatorName(ref int index, out Token symbol)
	{
		if (Peek(index + 1, TokenType.OpColon) && Match(ref index, out symbol, TokenType.KeywordPanic))
		{
			Report(symbol, "Cannot declare 'panic' operators in types");
			return true;
		}
		
		if (Peek(index + 1, TokenType.OpColon) && Match(ref index, out symbol, _undeclarableOperators))
		{
			Report(symbol, $"Cannot declare '{symbol.Text}' operators");
			return true;
		}
		
		if ((Peek(index + 1, TokenType.OpColon) || Peek(index + 1, TokenType.OpOpenBracket)) &&
		    Match(ref index, out symbol, _conversionKeywords, TokenType.KeywordAs))
			return true;
		
		if (Peek(index, TokenType.OpOpenBracket) && Peek(index + 1, TokenType.OpCloseBracket))
		{
			var (source, range) = Tokens[index].SourceLocation;
			range = range.Join(Tokens[index + 1].SourceLocation.Range);
			symbol = new Token(TokenType.OpOpenBracket, new SourceLocation(source, range), "[]");
			index += 2;
			return true;
		}
		
		return Match(ref index, out symbol, _operatorNames);
	}
	
	private FunctionNode? ParseOperatorMember(ref int index, Token symbol, Token? block) =>
		ParseTypeParameters(ref index) is { } typeParameters
			? ParseDeclaration(ref index, symbol, "operator",
				(ref i) => ParseOperator(ref i, symbol, block, typeParameters))
			: null;
	
	private FunctionNode? ParseOperator(ref int index, Token symbol, Token? block,
		List<TypeParameterNode> typeParameters)
	{
		SkipStray(ref index, TokenType.OpColon);
		if (!Match(ref index, TokenType.OpColon))
		{
			Report(Tokens[index], $"Expected ':' after '{symbol.Text}'");
			return null;
		}
		
		var modifiers = symbol.Type == TokenType.KeywordPanic
			? ParseDeclarationModifiers(ref index, block)
			: ParseMemberModifiers(ref index, block);
		
		RejectWriteRestriction(modifiers, "operators");
		var required = index;
		if (Match(ref required, out var requiredKeyword, _memberContextualKeywords, TokenType.KeywordReq) &&
		    IsOnSameLine(required) && (IsOperatorKeyword(required) || StartsConstant(required, IsOperatorKeyword)))
		{
			modifiers.Tokens.Add(requiredKeyword);
			index = required;
		}
		
		MatchConstant(ref index, modifiers, IsOperatorKeyword);
		if (Match(ref index, _memberContextualKeywords, TokenType.KeywordOp))
			return ParseFunction(ref index, symbol, modifiers, false, typeParameters);
		
		ReportExpected(index, "'op'");
		return null;
	}
	
	private bool IsFunctionMember(int index) =>
		Match(ref index, TokenType.KeywordFun) && !Peek(index, TokenType.OpOpenBracket);
	
	private bool IsOperatorKeyword(int index) => Match(ref index, _memberContextualKeywords, TokenType.KeywordOp);
	
	private bool StartsConstant(int index, Func<int, bool> startsKind) =>
		Peek(index, TokenType.KeywordConst) && IsOnSameLine(index + 1) && startsKind(index + 1);
	
	private void MatchConstant(ref int index, DeclarationModifiers modifiers, Func<int, bool> startsKind)
	{
		if (!StartsConstant(index, startsKind))
			return;
		
		modifiers.Tokens.Add(Tokens[index]);
		index++;
	}
	
	private bool StartsProperty(int index)
	{
		if (Match(ref index, _memberContextualKeywords, TokenType.KeywordProp))
			return !IsOnSameLine(index) || Tokens[index].Type is TokenType.Identifier or TokenType.KeywordFun
				or TokenType.KeywordDyn or TokenType.OpOpenBrace;
		
		return Match(ref index, _memberContextualKeywords, _accessorKeywords) && IsOnSameLine(index) &&
		       Tokens[index].Type is TokenType.OpOpenParen or TokenType.OpArrow or TokenType.OpFatArrow
			       or TokenType.OpOpenBrace;
	}
	
	private PropertyNode? ParseProperty(ref int index, Token identifier, DeclarationModifiers modifiers)
	{
		RejectWriteRestriction(modifiers, "properties");
		if (!Match(ref index, out var keyword, _memberContextualKeywords, TokenType.KeywordProp))
			return ParseAccessor(ref index, null, [], null) is { } accessor
				? new(identifier, modifiers.Tokens, null, null, [accessor]) { Visibility = modifiers.Visibility }
				: null;
		
		var type = ParseValueType(ref index);
		var accessors = new List<FunctionNode>();
		if (Match(ref index, out var openBrace, TokenType.OpOpenBrace))
		{
			int? errorsBefore = null;
			while (!Match(ref index, TokenType.OpCloseBrace))
			{
				if (AtEnd(index))
				{
					ReportUnclosed(openBrace);
					break;
				}
				
				if (!SeparateMember(ref index, ref errorsBefore, "accessor"))
					continue;
				
				if (ParsePropertyAccessor(ref index, type, modifiers) is not { } accessor)
					return null;
				
				accessors.Add(accessor);
			}
		}
		
		var restricted = accessors.Where(static accessor => accessor.Visibility is not null).ToList();
		if (restricted.Count > 1)
		{
			foreach (var accessor in restricted)
				Report(accessor.Visibility!.Value, "Cannot restrict both accessors");
		}
		
		return new(identifier, modifiers.Tokens, keyword, type, accessors) { Visibility = modifiers.Visibility };
	}
	
	private FunctionNode? ParsePropertyAccessor(ref int index, ITypeNode type, DeclarationModifiers property)
	{
		var keywords = new List<Token>();
		while (Match(ref index, out var keyword, _memberContextualKeywords, _visibilityKeywords))
			keywords.Add(keyword);
		
		var visibility = CheckVisibility(keywords, null, true);
		if (keywords is [{ Type: not TokenType.KeywordPub } narrowed] && property.Visibility is { } outer &&
		    !IsNarrower(narrowed, outer))
			Report(narrowed, $"Cannot use '{narrowed.Text}' in '{outer.Text}' properties");
		
		if (StartsConstant(index, IsAccessorKeyword))
		{
			if (property.Tokens.Any(static token => token.Type == TokenType.KeywordConst))
				Diagnostics.Add(DiagnosticFix.Redundant(Tokens[index].SourceLocation));
			
			keywords.Add(Tokens[index++]);
		}
		
		return ParseAccessor(ref index, type, keywords, visibility);
	}
	
	private bool IsAccessorKeyword(int index) => Match(ref index, _memberContextualKeywords, _accessorKeywords);
	
	private FunctionNode? ParseAccessor(ref int index, ITypeNode? propertyType, List<Token> modifiers,
		Token? visibility)
	{
		if (!Match(ref index, out var keyword, _memberContextualKeywords, _accessorKeywords))
		{
			ReportExpected(index, "'get' or 'set'");
			return null;
		}
		
		if (ParseAccessorParameters(ref index, propertyType) is not var (receiver, parameters))
			return null;
		
		var isGetter = keyword.Type == TokenType.KeywordGet;
		var returnType = Match(ref index, TokenType.OpArrow) ? ParseRecoveredType(ref index) : null;
		if (isGetter && parameters.Count > 0)
			Report(parameters[0].SourceLocation, "Getters cannot take parameters");
		else if (!isGetter && parameters.Count != 1)
			Report(parameters.Count > 1 ? parameters[1].SourceLocation : keyword.SourceLocation,
				"Setters must take one parameter");
		
		if (!isGetter && returnType is not null)
			Report(returnType.SourceLocation, "Setters cannot return values");
		else if (isGetter && returnType is null && propertyType is null)
			ReportExpected(index, "'->' and a type");
		
		var resultType = isGetter ? returnType ?? propertyType : null;
		RejectWhen(ref index, isGetter ? "getters" : "setters");
		IStatementNode? body;
		Token? arrow = null;
		if (MatchOnLine(ref index, TokenType.OpFatArrow))
		{
			arrow = Tokens[index - 1];
			body = ParseExpressionBody(ref index, resultType is null);
		}
		else if (Match(ref index, out var openBrace, TokenType.OpOpenBrace))
			body = ParseBlockStatement(ref index, openBrace);
		else
		{
			if (!allowsMissingBodies)
			{
				ReportExpected(IsOnSameLine(index) ? index : index - 1, "'=>' or '{'");
				if (!EndsDeclaration(index))
					return null;
			}
			
			var bodiless = new FunctionNode(keyword, modifiers, receiver, parameters, resultType, null, false)
			{
				Extent = Span(keyword, Tokens[index - 1]),
				Visibility = visibility
			};
			
			if (!allowsMissingBodies)
				_missingBodies.Add(bodiless);
			
			return bodiless;
		}
		
		return body is null
			? null
			: new(keyword, modifiers, receiver, parameters, resultType, body, false)
			{
				Extent = Span(keyword, Tokens[index - 1]),
				Visibility = visibility,
				BodyArrow = arrow
			};
	}
	
	private (ReceiverNode? Receiver, List<ParameterNode> Parameters)? ParseAccessorParameters(ref int index,
		ITypeNode? propertyType)
	{
		var parameters = new List<ParameterNode>();
		if (!Match(ref index, out var openParen, TokenType.OpOpenParen))
			return (null, parameters);
		
		var receiver = ParseReceiver(ref index);
		if (Match(ref index, TokenType.OpCloseParen))
			return (receiver, parameters);
		
		if (EndsParameterLine(index))
		{
			ReportExpected(index - 1, "',' or ')'", openParen);
			return (receiver, parameters);
		}
		
		if (receiver is not null && !Match(ref index, TokenType.OpComma))
		{
			ReportExpected(index, "',' or ')'", openParen);
			return null;
		}
		
		if (receiver is not null && RejectTrailingComma(index, Tokens[index - 1], TokenType.OpCloseParen) &&
		    Match(ref index, TokenType.OpCloseParen))
			return (receiver, parameters);
		
		do
		{
			if (!IsOnSameLine(index))
			{
				ReportMissing(index, "a parameter name");
				return (receiver, parameters);
			}
			
			if (!Match(ref index, out var name, TokenType.Identifier))
			{
				if (IsReservedWord(index))
					Report(Tokens[index], DescribeReservedWord(Tokens[index]));
				else
					ReportExpected(index, "a parameter name");
				
				return null;
			}
			
			var errors = Diagnostics.ErrorCount;
			if (Match(ref index, TokenType.OpColon))
				parameters.Add(new(name, ParseRecoveredType(ref index), null));
			else if (propertyType is not null)
				parameters.Add(new(name, propertyType, null));
			else
			{
				ReportMissing(index, "':' and a type");
				parameters.Add(new(name, MissingType(index), null));
			}
			
			SkipBrokenParameter(ref index, errors);
		} while (MatchSeparator(ref index, TokenType.OpCloseParen));
		
		if (Match(ref index, TokenType.OpCloseParen))
			return (receiver, parameters);
		
		if (!IsOnSameLine(index))
		{
			ReportExpected(index - 1, "',' or ')'", openParen);
			return (receiver, parameters);
		}
		
		ReportExpected(index, "',' or ')'", openParen);
		return null;
	}
	
	private (SourceLocation Location, string Message)? FindMisplacedFieldModifier(int index)
	{
		if (AtEnd(index + 1) || !IsOnSameLine(index + 1))
			return null;
		
		var token = Tokens[index];
		var next = Tokens[index + 1];
		if (token.Text == "set" && StartsMemberType(index + 1))
			return (token.SourceLocation, "Expected 'pvt' or 'mod' before 'set'");
		
		if (token.Text != "req")
			return null;
		
		var following = index + 1;
		if (next.Text is "pvt" or "mod" or "pub")
			return (next.SourceLocation, $"Cannot use '{next.Text}' after 'req'");
		
		if (next.Text == "req")
			return (next.SourceLocation, "Cannot repeat 'req'");
		
		if (_bindingKeywords.Contains(next.Type))
			return (token.SourceLocation, "Cannot declare required static fields");
		
		if (LookAhead(() => Match(ref following, _memberContextualKeywords, TokenType.KeywordOp)))
			return (token.SourceLocation, "Cannot declare required operators");
		
		return StartsProperty(index + 1) ? (token.SourceLocation, "Cannot declare required properties") : null;
	}
	
	private List<Token> ParseFieldModifiers(ref int index)
	{
		var modifiers = new List<Token>();
		if (StartsType(index + 1) && Tokens[index + 1].Line == Tokens[index].Line &&
		    Match(ref index, out var reqToken, _memberContextualKeywords, TokenType.KeywordReq))
			modifiers.Add(reqToken);
		
		return modifiers;
	}
	
	private IDeclarationNode? ParseLifecycleMember(ref int index, Token keyword, Token? block)
	{
		if (!RejectTypeParameters(ref index, DescribeLifecycle(keyword)))
			return null;
		
		return keyword.Type == TokenType.KeywordNew
			? ParseConstructor(ref index, keyword, block)
			: ParseDestructor(ref index, keyword, block);
	}
	
	private static string DescribeLifecycle(Token keyword) =>
		keyword.Type == TokenType.KeywordNew ? "constructors" : "destructors";
	
	private IDeclarationNode? ParseConstructor(ref int index, Token newKeyword, Token? block)
	{
		// Caller is expected to resync in case of errors
		
		var isConversion = StartsConversion(index);
		if (!Match(ref index, TokenType.OpColon))
		{
			Report(Tokens[index], $"Expected ':' after '{newKeyword.Text}'");
			return null;
		}
		
		var modifiers = ParseMemberModifiers(ref index, block);
		RejectWriteRestriction(modifiers, isConversion ? "operators" : "constructors");
		MatchConstant(ref index, modifiers, IsOperatorKeyword);
		if (!Match(ref index, _memberContextualKeywords, TokenType.KeywordOp))
		{
			ReportExpected(index, "'op'");
			return null;
		}
		
		if (isConversion)
			return ParseFunction(ref index, newKeyword, modifiers, false, []);
		
		var parametersStart = index;
		var errorsBefore = Diagnostics.ErrorCount;
		if (ParseParameters(ref index) is not { } parameters)
			return null;
		
		var parameterErrors = Diagnostics.ErrorCount - errorsBefore;
		ReportEmptyParentheses(parametersStart, index);
		RejectReturnType(ref index, "Constructors");
		RejectWhen(ref index, "constructors");
		if ((parameters.Count == 0 || Peek(index + 1, TokenType.KeywordDefault)) &&
		    MatchOnLine(ref index, TokenType.OpEqual))
			return ParseDefaultConstructor(ref index, newKeyword, modifiers, parameters);
		
		if (!StartsLifecycleBody(index))
		{
			if (!allowsMissingBodies)
			{
				if (parameterErrors == 0)
					ReportExpected(index, "'=>' or '{'");
				
				if (!EndsDeclaration(index))
					return null;
			}
			
			return new ConstructorNode(newKeyword, modifiers.Tokens, parameters, null, newKeyword.SourceLocation)
			{
				Visibility = modifiers.Visibility
			};
		}
		
		if (ParseLifecycleBody(ref index) is not { } body)
			return null;
		
		var (source, range) = newKeyword.SourceLocation;
		range = range.Join(body.SourceLocation.Range);
		
		return new ConstructorNode(newKeyword, modifiers.Tokens, parameters, body, new(source, range))
		{
			Visibility = modifiers.Visibility
		};
	}
	
	private ConstructorNode? ParseDefaultConstructor(ref int index, Token newKeyword, DeclarationModifiers modifiers,
		List<ParameterNode> parameters)
	{
		if (!Match(ref index, out var defaultKeyword, TokenType.KeywordDefault))
		{
			ReportExpected(index, "'default'");
			return null;
		}
		
		if (parameters.Count > 0)
		{
			Report(defaultKeyword, "Cannot use 'default' on constructors with parameters");
			return null;
		}
		
		var (source, range) = newKeyword.SourceLocation;
		var location = new SourceLocation(source, range.Join(defaultKeyword.SourceLocation.Range));
		return new ConstructorNode(newKeyword, modifiers.Tokens, parameters, new BlockStatementNode(location, []),
			location)
		{
			Visibility = modifiers.Visibility,
			Default = defaultKeyword
		};
	}
	
	private void RejectExternalBody(ref int index)
	{
		if (!IsOnSameLine(index) || !Peek(index, TokenType.OpFatArrow) && !Peek(index, TokenType.OpOpenBrace))
			return;
		
		Report(Tokens[index], "Cannot declare bodies for 'ext' functions");
		if (Peek(index, TokenType.OpOpenBrace))
		{
			var depth = 0;
			do
			{
				if (Peek(index, TokenType.OpOpenBrace))
					depth++;
				else if (Peek(index, TokenType.OpCloseBrace))
					depth--;
				
				index++;
			} while (depth > 0 && !AtEnd(index));
			
			return;
		}
		
		do
			index++;
		while (IsOnSameLine(index));
	}
	
	private void RejectReturnType(ref int index, string kind)
	{
		if (!IsOnSameLine(index) || !Match(ref index, out var arrow, TokenType.OpArrow))
			return;
		
		Report(arrow, $"{kind} cannot return values");
		ParseRecoveredType(ref index);
	}
	
	private void RejectWhen(ref int index, string kind)
	{
		if (!IsOnSameLine(index) || !Match(ref index, out var whenKeyword, TokenType.KeywordWhen))
			return;
		
		Report(whenKeyword, $"Cannot use 'when' on {kind}");
		ParseCondition(ref index);
	}
	
	private bool StartsConversion(int index)
	{
		if (!Match(ref index, TokenType.OpColon))
			return false;
		
		while (Match(ref index, _memberContextualKeywords, _visibilityKeywords) ||
		       Match(ref index, _memberContextualKeywords, TokenType.KeywordSet))
		{
		}
		
		Match(ref index, TokenType.KeywordConst);
		if (!Match(ref index, _memberContextualKeywords, TokenType.KeywordOp) ||
		    !Match(ref index, TokenType.OpOpenParen))
			return false;
		
		Match(ref index, TokenSets.ReceiverModes);
		return Peek(index, TokenType.KeywordSelf);
	}
	
	private DestructorNode? ParseDestructor(ref int index, Token dropKeyword, Token? block)
	{
		if (!Match(ref index, TokenType.OpColon))
		{
			Report(Tokens[index], $"Expected ':' after '{dropKeyword.Text}'");
			return null;
		}
		
		var modifiers = ParseMemberModifiers(ref index, block);
		RejectWriteRestriction(modifiers, "destructors");
		if (modifiers.Visibility is { Type: not TokenType.KeywordPub } visibility)
			Report(modifiers.Tokens.Contains(visibility) ? visibility : dropKeyword,
				$"Cannot declare '{visibility.Text}' destructors");
		
		if (StartsConstant(index, IsOperatorKeyword))
			Report(Tokens[index++], "Cannot declare 'const' destructors");
		
		if (!Match(ref index, _memberContextualKeywords, TokenType.KeywordOp))
		{
			ReportExpected(index, "'op'");
			return null;
		}
		
		var parametersStart = index;
		if (ParseParameters(ref index, false, true, out _, out var receiver) is not { } parameters)
			return null;
		
		ReportEmptyParentheses(parametersStart, index);
		if (receiver is not null)
			Report(receiver.Self, "Destructors cannot take parameters");
		else if (parameters.Count > 0)
			Report(parameters[0].SourceLocation, "Destructors cannot take parameters");
		
		RejectReturnType(ref index, "Destructors");
		RejectWhen(ref index, "destructors");
		if (!StartsLifecycleBody(index))
		{
			if (!allowsMissingBodies)
			{
				ReportExpected(index, "'=>' or '{'");
				if (!EndsDeclaration(index))
					return null;
			}
			
			return new(dropKeyword, null, dropKeyword.SourceLocation);
		}
		
		if (ParseLifecycleBody(ref index) is not { } body)
			return null;
		
		var (source, range) = dropKeyword.SourceLocation;
		range = range.Join(body.SourceLocation.Range);
		
		return new(dropKeyword, body, new(source, range));
	}
	
	private bool StartsLifecycleBody(int index) =>
		Peek(index, TokenType.OpOpenBrace) || IsOnSameLine(index) && Peek(index, TokenType.OpFatArrow);
	
	private IStatementNode? ParseLifecycleBody(ref int index)
	{
		if (Match(ref index, out var openBraceToken, TokenType.OpOpenBrace))
			return ParseBlockStatement(ref index, openBraceToken);
		
		index++;
		return ParseExpressionBody(ref index, true);
	}
	
	private FieldNode? ParseField(ref int index, Token identifier, DeclarationModifiers modifiers)
	{
		var tokens = modifiers.Tokens.Concat(ParseFieldModifiers(ref index));
		var type = ParseValueType(ref index);
		if (IsOnSameLine(index) && Peek(index, TokenType.OpEqual))
		{
			Report(Tokens[index], "Cannot give fields initial values");
			return null;
		}
		
		return new(identifier, type, tokens)
		{
			Visibility = modifiers.Visibility,
			WriteVisibility = modifiers.WriteVisibility
		};
	}
}