using System.Collections.Immutable;

namespace Celvi.Core.Text;

public enum TokenType
{
	// Special
	Invalid = -1,
	EndOfFile,
	Identifier,
	
	// Filtered
	Whitespace,
	Newline,
	LineComment,
	BlockComment,
	DocumentationComment,
	
	// Literals
	IntegerLiteral,
	FloatLiteral,
	StringLiteral,
	InterpolatedStringLiteral,
	CharLiteral,
	
	// Literal keywords
	KeywordTrue,
	KeywordFalse,
	KeywordNull,
	KeywordUndef,
	KeywordSizeOf,
	KeywordAlignOf,
	KeywordNameOf,
	KeywordTypeOf,
	KeywordModOf,
	
	// Global keywords
	KeywordRet,
	KeywordVar,
	KeywordVal,
	KeywordConst,
	KeywordIf,
	KeywordElse,
	KeywordFor,
	KeywordIn,
	KeywordLoop,
	KeywordWhile,
	KeywordDo,
	KeywordBreak,
	KeywordCont,
	KeywordMatch,
	KeywordIs,
	KeywordMut,
	KeywordOwn,
	KeywordSelf,
	KeywordFun,
	KeywordDyn,
	KeywordAtomic,
	KeywordWhen,
	KeywordNew,
	KeywordDefault,
	KeywordDrop,
	KeywordDefer,
	KeywordPanic,
	
	// Contextual Keywords
	KeywordMod,
	KeywordUse,
	KeywordPub,
	KeywordExt,
	KeywordRec,
	KeywordEnum,
	KeywordUnion,
	KeywordOp,
	KeywordReq,
	KeywordWeak,
	KeywordPvt,
	KeywordSet,
	KeywordGet,
	KeywordProp,
	KeywordCopy,
	KeywordTrait,
	KeywordImpl,
	KeywordAs,
	KeywordRelaxed,
	KeywordAcquire,
	KeywordRelease,
	
	// Operators
	OpLessLessLessEqual,
	OpGreaterGreaterGreaterEqual,
	OpLessLessLess,
	OpGreaterGreaterGreater,
	OpLessLessEqual,
	OpGreaterGreaterEqual,
	OpPlusPercentEqual,
	OpMinusPercentEqual,
	OpStarPercentEqual,
	OpDotDotDot,
	OpDotDotEqual,
	OpDotDot,
	OpArrow,
	OpFatArrow,
	OpPlusEqual,
	OpMinusEqual,
	OpStarEqual,
	OpSlashEqual,
	OpPercentEqual,
	OpPlusPercent,
	OpMinusPercent,
	OpStarPercent,
	OpEqualEqual,
	OpBangEqual,
	OpGreaterEqual,
	OpLessEqual,
	OpAmpersandEqual,
	OpBarEqual,
	OpHatEqual,
	OpLessLess,
	OpGreaterGreater,
	OpAmpersandAmpersand,
	OpBarBar,
	OpColon,
	OpOpenParen,
	OpCloseParen,
	OpOpenBracket,
	OpCloseBracket,
	OpOpenBrace,
	OpCloseBrace,
	OpPlus,
	OpMinus,
	OpStar,
	OpSlash,
	OpPercent,
	OpDot,
	OpComma,
	OpEqual,
	OpBang,
	OpTilde,
	OpQuestion,
	OpAmpersand,
	OpBar,
	OpHat,
	OpGreater,
	OpLess,
	OpAt,
	OpHash,
}

public static class TokenTypeInfo
{
	private sealed record TokenMetadata
	(
		string Representation,
		bool IsKeyword = false,
		bool IsContextual = false,
		bool IsOperator = false,
		bool IsFiltered = false
	);
	
	private static readonly ImmutableDictionary<TokenType, TokenMetadata> _metadata;
	private static readonly ImmutableDictionary<string, TokenType> _keywords;
	private static readonly ImmutableDictionary<string, TokenType> _contextualKeywords;
	private static readonly ImmutableDictionary<string, TokenType> _operators;
	private static readonly int _longestOperator;
	
	static TokenTypeInfo()
	{
		_metadata = new Dictionary<TokenType, TokenMetadata>
		{
			[TokenType.EndOfFile] = new("end of file"),
			[TokenType.Invalid] = new("invalid"),
			[TokenType.Identifier] = new("identifier"),
			
			[TokenType.Whitespace] = new("whitespace", IsFiltered: true),
			[TokenType.Newline] = new("newline", IsFiltered: true),
			[TokenType.LineComment] = new("line comment", IsFiltered: true),
			[TokenType.BlockComment] = new("block comment", IsFiltered: true),
			[TokenType.DocumentationComment] = new("///", IsFiltered: true),
			
			[TokenType.IntegerLiteral] = new("integer literal"),
			[TokenType.FloatLiteral] = new("float literal"),
			[TokenType.StringLiteral] = new("string literal"),
			[TokenType.InterpolatedStringLiteral] = new("interpolated string literal"),
			[TokenType.CharLiteral] = new("char literal"),
			
			[TokenType.KeywordTrue] = new("true", IsKeyword: true),
			[TokenType.KeywordFalse] = new("false", IsKeyword: true),
			[TokenType.KeywordNull] = new("null", IsKeyword: true),
			[TokenType.KeywordUndef] = new("undef", IsKeyword: true),
			[TokenType.KeywordSizeOf] = new("sizeOf", IsKeyword: true),
			[TokenType.KeywordAlignOf] = new("alignOf", IsKeyword: true),
			[TokenType.KeywordNameOf] = new("nameOf", IsKeyword: true),
			[TokenType.KeywordTypeOf] = new("typeOf", IsKeyword: true),
			[TokenType.KeywordModOf] = new("modOf", IsKeyword: true),
			
			[TokenType.KeywordRet] = new("ret", IsKeyword: true),
			[TokenType.KeywordVar] = new("var", IsKeyword: true),
			[TokenType.KeywordVal] = new("val", IsKeyword: true),
			[TokenType.KeywordConst] = new("const", IsKeyword: true),
			[TokenType.KeywordIf] = new("if", IsKeyword: true),
			[TokenType.KeywordElse] = new("else", IsKeyword: true),
			[TokenType.KeywordFor] = new("for", IsKeyword: true),
			[TokenType.KeywordIn] = new("in", IsKeyword: true),
			[TokenType.KeywordLoop] = new("loop", IsKeyword: true),
			[TokenType.KeywordWhile] = new("while", IsKeyword: true),
			[TokenType.KeywordDo] = new("do", IsKeyword: true),
			[TokenType.KeywordBreak] = new("break", IsKeyword: true),
			[TokenType.KeywordCont] = new("cont", IsKeyword: true),
			[TokenType.KeywordMatch] = new("match", IsKeyword: true),
			[TokenType.KeywordIs] = new("is", IsKeyword: true),
			[TokenType.KeywordMut] = new("mut", IsKeyword: true),
			[TokenType.KeywordOwn] = new("own", IsKeyword: true),
			[TokenType.KeywordSelf] = new("self", IsKeyword: true),
			[TokenType.KeywordFun] = new("fun", IsKeyword: true),
			[TokenType.KeywordDyn] = new("dyn", IsKeyword: true),
			[TokenType.KeywordAtomic] = new("atomic", IsKeyword: true),
			[TokenType.KeywordWhen] = new("when", IsKeyword: true),
			[TokenType.KeywordNew] = new("new", IsKeyword: true),
			[TokenType.KeywordDefault] = new("default", IsKeyword: true),
			[TokenType.KeywordDrop] = new("drop", IsKeyword: true),
			[TokenType.KeywordDefer] = new("defer", IsKeyword: true),
			[TokenType.KeywordPanic] = new("panic", IsKeyword: true),
			[TokenType.KeywordUse] = new("use", IsKeyword: true),
			
			[TokenType.KeywordMod] = new("mod", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordPub] = new("pub", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordExt] = new("ext", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordRec] = new("rec", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordEnum] = new("enum", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordUnion] = new("union", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordOp] = new("op", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordReq] = new("req", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordWeak] = new("weak", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordPvt] = new("pvt", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordSet] = new("set", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordGet] = new("get", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordProp] = new("prop", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordCopy] = new("copy", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordTrait] = new("trait", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordImpl] = new("impl", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordAs] = new("as", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordRelaxed] = new("relaxed", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordAcquire] = new("acquire", IsKeyword: true, IsContextual: true),
			[TokenType.KeywordRelease] = new("release", IsKeyword: true, IsContextual: true),
			
			[TokenType.OpLessLessLessEqual] = new("<<<=", IsOperator: true),
			[TokenType.OpGreaterGreaterGreaterEqual] = new(">>>=", IsOperator: true),
			[TokenType.OpLessLessLess] = new("<<<", IsOperator: true),
			[TokenType.OpGreaterGreaterGreater] = new(">>>", IsOperator: true),
			[TokenType.OpLessLessEqual] = new("<<=", IsOperator: true),
			[TokenType.OpGreaterGreaterEqual] = new(">>=", IsOperator: true),
			[TokenType.OpPlusPercentEqual] = new("+%=", IsOperator: true),
			[TokenType.OpMinusPercentEqual] = new("-%=", IsOperator: true),
			[TokenType.OpStarPercentEqual] = new("*%=", IsOperator: true),
			[TokenType.OpDotDotDot] = new("...", IsOperator: true),
			[TokenType.OpDotDotEqual] = new("..=", IsOperator: true),
			[TokenType.OpDotDot] = new("..", IsOperator: true),
			[TokenType.OpArrow] = new("->", IsOperator: true),
			[TokenType.OpFatArrow] = new("=>", IsOperator: true),
			[TokenType.OpPlusEqual] = new("+=", IsOperator: true),
			[TokenType.OpMinusEqual] = new("-=", IsOperator: true),
			[TokenType.OpStarEqual] = new("*=", IsOperator: true),
			[TokenType.OpSlashEqual] = new("/=", IsOperator: true),
			[TokenType.OpPercentEqual] = new("%=", IsOperator: true),
			[TokenType.OpPlusPercent] = new("+%", IsOperator: true),
			[TokenType.OpMinusPercent] = new("-%", IsOperator: true),
			[TokenType.OpStarPercent] = new("*%", IsOperator: true),
			[TokenType.OpEqualEqual] = new("==", IsOperator: true),
			[TokenType.OpBangEqual] = new("!=", IsOperator: true),
			[TokenType.OpGreaterEqual] = new(">=", IsOperator: true),
			[TokenType.OpLessEqual] = new("<=", IsOperator: true),
			[TokenType.OpAmpersandEqual] = new("&=", IsOperator: true),
			[TokenType.OpBarEqual] = new("|=", IsOperator: true),
			[TokenType.OpHatEqual] = new("^=", IsOperator: true),
			[TokenType.OpLessLess] = new("<<", IsOperator: true),
			[TokenType.OpGreaterGreater] = new(">>", IsOperator: true),
			[TokenType.OpAmpersandAmpersand] = new("&&", IsOperator: true),
			[TokenType.OpBarBar] = new("||", IsOperator: true),
			[TokenType.OpColon] = new(":", IsOperator: true),
			[TokenType.OpOpenParen] = new("(", IsOperator: true),
			[TokenType.OpCloseParen] = new(")", IsOperator: true),
			[TokenType.OpOpenBracket] = new("[", IsOperator: true),
			[TokenType.OpCloseBracket] = new("]", IsOperator: true),
			[TokenType.OpOpenBrace] = new("{", IsOperator: true),
			[TokenType.OpCloseBrace] = new("}", IsOperator: true),
			[TokenType.OpPlus] = new("+", IsOperator: true),
			[TokenType.OpMinus] = new("-", IsOperator: true),
			[TokenType.OpStar] = new("*", IsOperator: true),
			[TokenType.OpSlash] = new("/", IsOperator: true),
			[TokenType.OpPercent] = new("%", IsOperator: true),
			[TokenType.OpDot] = new(".", IsOperator: true),
			[TokenType.OpComma] = new(",", IsOperator: true),
			[TokenType.OpEqual] = new("=", IsOperator: true),
			[TokenType.OpBang] = new("!", IsOperator: true),
			[TokenType.OpTilde] = new("~", IsOperator: true),
			[TokenType.OpQuestion] = new("?", IsOperator: true),
			[TokenType.OpAmpersand] = new("&", IsOperator: true),
			[TokenType.OpBar] = new("|", IsOperator: true),
			[TokenType.OpHat] = new("^", IsOperator: true),
			[TokenType.OpGreater] = new(">", IsOperator: true),
			[TokenType.OpLess] = new("<", IsOperator: true),
			[TokenType.OpAt] = new("@", IsOperator: true),
			[TokenType.OpHash] = new("#", IsOperator: true),
		}.ToImmutableDictionary();
		
		_keywords = _metadata.Where(static kvp => kvp.Value is { IsKeyword: true, IsContextual: false })
			.ToImmutableDictionary(KeySelector, ElementSelector);
		
		_contextualKeywords = _metadata.Where(static kvp => kvp.Value is { IsKeyword: true, IsContextual: true })
			.ToImmutableDictionary(KeySelector, ElementSelector);
		
		_operators = _metadata.Where(static kvp => kvp.Value.IsOperator)
			.ToImmutableDictionary(KeySelector, ElementSelector);
		
		_longestOperator = _operators.Keys.Max(static text => text.Length);
		return;
		
		static string KeySelector(KeyValuePair<TokenType, TokenMetadata> kvp) => kvp.Value.Representation;
		static TokenType ElementSelector(KeyValuePair<TokenType, TokenMetadata> kvp) => kvp.Key;
	}
	
	extension(TokenType t)
	{
		public string Representation => _metadata[t].Representation;
		public bool IsContextual => _metadata[t].IsContextual;
		public bool IsFiltered => _metadata[t].IsFiltered;
		public bool IsOperator => _metadata[t].IsOperator;
		
		public static TokenType? GetKeyword(string text) => _keywords.TryGetValue(text, out var type) ? type : null;
		
		public static TokenType? GetContextualKeyword(string text) =>
			_contextualKeywords.TryGetValue(text, out var type) ? type : null;
		
		public static IEnumerable<string> KeywordNames => _keywords.Keys.Concat(_contextualKeywords.Keys);
		public static TokenType? GetOperator(string text) => _operators.TryGetValue(text, out var type) ? type : null;
		public static int LongestOperator => _longestOperator;
	}
}