using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Syntax;

public sealed partial class FileParser
{
	private List<TypeParameterNode>? ParseTypeParameters(ref int index, bool startsDeclaration = false) =>
		ParseTypeParameters(ref index, startsDeclaration, out var isPartial) is { } parameters && !isPartial
			? parameters
			: null;
	
	private List<TypeParameterNode>? ParseTypeParameters(ref int index, bool startsDeclaration, out bool isPartial)
	{
		isPartial = false;
		var parameters = new List<TypeParameterNode>();
		if (!startsDeclaration && !IsOnSameLine(index) ||
		    !Match(ref index, out var openBracket, TokenType.OpOpenBracket))
			return parameters;
		
		do
		{
			var isValue = Match(ref index, TokenType.KeywordConst);
			if (!Match(ref index, out var name, TokenType.Identifier))
			{
				if (IsReservedWord(index))
					Report(Tokens[index], DescribeReservedWord(Tokens[index]));
				else
					ReportExpected(index, "a type parameter name");
				
				isPartial = !IsOnSameLine(index);
				return isPartial ? parameters : null;
			}
			
			if (IsOnSameLine(index) && Peek(index, TokenType.OpOpenBracket))
			{
				if (ParseTypeParameters(ref index, false, out var nestedPartial) is not { } nested)
					return null;
				
				parameters.Add(new(name, [], [], []) { Nested = [..nested] });
				if (nestedPartial)
				{
					isPartial = true;
					return parameters;
				}
				
				continue;
			}
			
			var keywords = new List<Token>();
			var traits = new List<ITypeNode>();
			var constantTraits = new List<ITypeNode>();
			var constructors = new List<ConstructorConstraintNode>();
			var declared = new List<TypeParameterNode>();
			var enumTags = new List<ITypeNode>();
			ITypeNode? valueType = null;
			var hasConstraints = Match(ref index, TokenType.OpColon);
			if (isValue && !hasConstraints)
			{
				ReportExpected(index, "':'");
				if (IsOnSameLine(index))
					return null;
				
				isPartial = true;
				return parameters;
			}
			
			if (isValue
				    ? (valueType = ParseConstraintType(ref index)) is null
				    : hasConstraints && !ParseConstraints(ref index, keywords, traits, constructors, enumTags, false,
					    declared, constantTraits))
			{
				if (IsOnSameLine(index))
					return null;
				
				parameters.Add(new(name, keywords, traits, constructors)
				{
					Declared = [..declared],
					ConstantTraits = [..constantTraits],
					EnumTag = enumTags.FirstOrDefault()
				});
				
				isPartial = true;
				return parameters;
			}
			
			ITypeNode? defaultType = null;
			IExpressionNode? defaultValue = null;
			var hasDefault = Match(ref index, TokenType.OpEqual);
			if (hasDefault && EndsListItem(index, TokenType.OpCloseBracket))
			{
				ReportExpected(index - 1, valueType is null ? "a type" : "an expression");
				hasDefault = false;
			}
			
			if (hasDefault &&
			    (valueType is null && (defaultType = ParseConstraintType(ref index)) is null ||
			     valueType is not null && (defaultValue = ParseDefaultValue(ref index)) is null))
			{
				if (IsOnSameLine(index))
					return null;
				
				parameters.Add(new(name, keywords, traits, constructors)
				{
					ValueType = valueType,
					Declared = [..declared],
					ConstantTraits = [..constantTraits],
					EnumTag = enumTags.FirstOrDefault()
				});
				
				isPartial = true;
				return parameters;
			}
			
			parameters.Add(new(name, keywords, traits, constructors)
			{
				ValueType = valueType,
				DefaultType = defaultType,
				DefaultValue = defaultValue,
				Declared = [..declared],
				ConstantTraits = [..constantTraits],
				EnumTag = enumTags.FirstOrDefault()
			});
		} while (MatchSeparator(ref index, TokenType.OpCloseBracket));
		
		if (Match(ref index, TokenType.OpCloseBracket))
			return parameters;
		
		ReportExpected(index, "',' or ']'", openBracket);
		isPartial = !IsOnSameLine(index);
		return isPartial ? parameters : null;
	}
	
	private bool ParseConstraints(ref int index, List<Token> keywords, List<ITypeNode> traits,
		List<ConstructorConstraintNode> constructors, List<ITypeNode> enumTags, bool isOnOneLine,
		List<TypeParameterNode>? declared = null, List<ITypeNode>? constantTraits = null,
		List<TemplateNode>? templates = null)
	{
		do
		{
			if (templates is not null && StartsTemplate(index))
			{
				if (ParseRequirementTemplate(ref index) is not { } template)
					return false;
				
				templates.Add(template);
			}
			else if (constantTraits is not null && Match(ref index, TokenType.KeywordConst))
			{
				if (ParseConstraintType(ref index, declared) is not { } constant)
					return false;
				
				traits.Add(constant);
				constantTraits.Add(constant);
			}
			else if (Match(ref index, out var newKeyword, TokenType.KeywordNew))
			{
				if (ParseConstructorConstraint(ref index, newKeyword) is not { } constructor)
					return false;
				
				constructors.Add(constructor);
			}
			else if (Match(ref index, out var enumKeyword, _constraintKeywords, TokenType.KeywordEnum))
			{
				keywords.Add(enumKeyword);
				if (Peek(index, TokenType.OpOpenParen) && !ParseEnumTag(ref index, enumTags))
					return false;
			}
			else if (!StartsExternalFunctionType(index) &&
			         (Match(ref index, out var keyword, _constraintKeywords, _constraintTypes) ||
			          Match(ref index, out keyword, TokenType.KeywordNull) ||
			          Match(ref index, out keyword, TokenType.KeywordAtomic)))
			{
				keywords.Add(keyword);
				if (keyword.Type == TokenType.KeywordDrop && Peek(index, TokenType.OpOpenParen) &&
				    Peek(index + 1, TokenType.OpCloseParen))
				{
					index += 2;
					ReportEmptyParentheses(index - 2, index);
				}
			}
			else if (Peek(index, TokenType.KeywordDyn))
			{
				Report(Tokens[index], "Cannot use 'dyn' types as constraints");
				return false;
			}
			else if (!Peek(index, TokenType.Identifier) && !Peek(index, TokenType.KeywordFun))
			{
				ReportExpected(index, "a constraint");
				return Peek(index, TokenType.OpCloseBracket) || Peek(index, TokenType.OpComma);
			}
			else if (ParseConstraintType(ref index, declared) is { } trait)
				traits.Add(trait);
			else
				return false;
		} while (isOnOneLine ? MatchOnLine(ref index, TokenType.OpPlus) : Match(ref index, TokenType.OpPlus));
		
		return true;
	}
	
	private bool ParseEnumTag(ref int index, List<ITypeNode> enumTags)
	{
		var openParen = Tokens[index++];
		if (Match(ref index, TokenType.OpCloseParen))
		{
			ReportEmptyParentheses(index - 2, index);
			return true;
		}
		
		if (!StartsType(index))
		{
			ReportExpected(index, "a type");
			return false;
		}
		
		if (ParseConstraintType(ref index) is not { } tag)
			return false;
		
		enumTags.Add(tag);
		if (Match(ref index, TokenType.OpCloseParen))
			return true;
		
		ReportExpected(index, "')'", openParen);
		return false;
	}
	
	private ConstructorConstraintNode? ParseConstructorConstraint(ref int index, Token keyword)
	{
		var types = new List<ITypeNode>();
		if (!Match(ref index, out var openParen, TokenType.OpOpenParen))
			return new(keyword, types, keyword);
		
		if (Match(ref index, out var closeParen, TokenType.OpCloseParen))
		{
			ReportEmptyParentheses(index - 2, index);
			return new(keyword, types, closeParen);
		}
		
		do
		{
			if (!StartsType(index))
			{
				ReportExpected(index, "a type");
				return null;
			}
			
			if (ParseConstraintType(ref index) is not { } type)
				return null;
			
			types.Add(type);
		} while (MatchSeparator(ref index, TokenType.OpCloseParen));
		
		if (Match(ref index, out closeParen, TokenType.OpCloseParen))
			return new(keyword, types, closeParen);
		
		ReportExpected(index, "',' or ')'", openParen);
		return null;
	}
	
	private bool StartsType(int index) => Peek(index, TokenType.Identifier) || Peek(index, TokenType.KeywordDyn) ||
	                                      Peek(index, TokenType.KeywordFun);
	
	private ITypeNode? ParseConstraintType(ref int index, List<TypeParameterNode>? declared = null)
	{
		try
		{
			return declared is null
				? ParseType(ref index)
				: new TypeParser(Tokens, ContextualKeywords)
				{
					ReportRecovered = Diagnostics.Add,
					ParseDeclaredParameter = ParseDeclaredParameter,
					Declared = declared
				}.Parse(ref index);
		}
		catch (ParseException e)
		{
			AddParseError(e);
		}
		
		return null;
	}
	
	private TypeParameterNode ParseConstraintTest(ref int index, Token colon)
	{
		var keywords = new List<Token>();
		var traits = new List<ITypeNode>();
		var constructors = new List<ConstructorConstraintNode>();
		var enumTags = new List<ITypeNode>();
		var constantTraits = new List<ITypeNode>();
		var declared = new List<TypeParameterNode>();
		var reported = Diagnostics.Count;
		if (ParseConstraints(ref index, keywords, traits, constructors, enumTags, true, declared, constantTraits))
			return new(colon, keywords, traits, constructors)
			{
				Declared = [..declared],
				EnumTag = enumTags.FirstOrDefault(),
				ConstantTraits = [..constantTraits]
			};
		
		if (Diagnostics.Count == reported)
			ReportExpected(index, "a constraint");
		
		throw new ParseException(Diagnostics.Last());
	}
	
	private TypeParameterNode ParseQuietDeclaredParameter(ref int index)
	{
		var attempt = new List<Diagnostic>();
		var outer = Diagnostics.Redirect(attempt);
		TypeParameterNode parameter;
		try
		{
			parameter = ParseDeclaredParameter(ref index);
		}
		finally
		{
			Diagnostics.Redirect(outer);
		}
		
		foreach (var diagnostic in attempt)
			Diagnostics.Add(diagnostic);
		
		return parameter;
	}
	
	private TypeParameterNode ParseDeclaredParameter(ref int index)
	{
		var name = Tokens[index];
		index += 2;
		var keywords = new List<Token>();
		var traits = new List<ITypeNode>();
		var constructors = new List<ConstructorConstraintNode>();
		var declared = new List<TypeParameterNode>();
		var enumTags = new List<ITypeNode>();
		var constantTraits = new List<ITypeNode>();
		var reported = Diagnostics.Count;
		if (ParseConstraints(ref index, keywords, traits, constructors, enumTags, false, declared, constantTraits))
			return new(name, keywords, traits, constructors)
			{
				Declared = [..declared],
				EnumTag = enumTags.FirstOrDefault(),
				ConstantTraits = [..constantTraits]
			};
		
		if (Diagnostics.Count == reported)
			ReportExpected(index, "a constraint");
		
		throw new ParseException(Diagnostics.Last());
	}
	
	private IExpressionNode? ParseDefaultValue(ref int index)
	{
		try
		{
			return ParseParameterDefault(ref index);
		}
		catch (ParseException e)
		{
			AddParseError(e);
		}
		
		return null;
	}
	
	private string? DescribeTypeParameterError(int index, bool isExternal)
	{
		if (Match(ref index, _topLevelContextualKeywords, TokenType.KeywordEnum))
			return isExternal ? "Cannot declare type parameters on ext enums" : null;
		
		if (Match(ref index, TokenType.KeywordFun))
			return isExternal ? "Cannot declare type parameters on ext functions" : null;
		
		if (Match(ref index, TokenType.KeywordConst))
			return "Cannot declare type parameters on constants";
		
		return Match(ref index, _bindingKeywords) ? "Cannot declare type parameters on globals" : null;
	}
	
	private bool RejectTypeParameters(ref int index, string kind)
	{
		if (ParseTypeParameters(ref index) is not { } typeParameters)
			return false;
		
		if (typeParameters is [var first, ..])
			Report(first.SourceLocation, $"Cannot declare type parameters on {kind}");
		
		return true;
	}
}