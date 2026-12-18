using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class IsExpressionNode
(
	IExpressionNode value,
	PatternNode pattern,
	SourceLocation sourceLocation
) : IExpressionNode
{
	public IExpressionNode Value { get; } = value;
	public PatternNode Pattern { get; } = pattern;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => false;
}

public enum PatternKind
{
	Case,
	Type,
	Binding,
	Value,
	Range,
	Relational
}

public sealed class PatternNode
{
	private PatternNode(PatternKind kind, SourceLocation sourceLocation)
	{
		Kind = kind;
		SourceLocation = sourceLocation;
	}
	
	public PatternKind Kind { get; }
	public SourceLocation SourceLocation { get; }
	public ImmutableArray<Token> TypePath { get; private init; } = [];
	public Token CaseName { get; private init; }
	public ImmutableArray<PatternNode> Elements { get; private init; } = [];
	public bool HasParentheses { get; private init; }
	public ITypeNode? Type { get; private init; }
	public Token? Mode { get; private init; }
	public IExpressionNode? Value { get; private init; }
	public IExpressionNode? Upper { get; private init; }
	public Token? Operator { get; private init; }
	public Token? Field { get; private init; }
	public PatternNode? Binding { get; private init; }
	public Token? Constant { get; private init; }
	public ImmutableArray<TypeParameterNode> Declared { get; private init; } = [];
	
	public bool IsInclusive => Operator?.Type == TokenType.OpDotDotEqual;
	
	public IEnumerable<Token> BoundNames => Elements
		.Prepend(Binding)
		.OfType<PatternNode>()
		.SelectMany(static part => part.BoundNames)
		.Concat(Kind == PatternKind.Binding ? [CaseName] : []);
	
	public static PatternNode CreateCase(IEnumerable<Token> typePath, Token caseName, IEnumerable<PatternNode> elements,
		bool hasParentheses, SourceLocation sourceLocation) => new(PatternKind.Case, sourceLocation)
	{
		TypePath = [..typePath],
		CaseName = caseName,
		Elements = [..elements],
		HasParentheses = hasParentheses
	};
	
	public static PatternNode CreateType(IEnumerable<Token> typePath, Token caseName, ITypeNode type,
		SourceLocation sourceLocation, IEnumerable<TypeParameterNode>? declared = null) =>
		new(PatternKind.Type, sourceLocation)
		{
			TypePath = [..typePath],
			CaseName = caseName,
			Type = type,
			Declared = [..declared ?? []]
		};
	
	public static PatternNode CreateBinding(Token? mode, Token name)
	{
		var (source, range) = (mode ?? name).SourceLocation;
		return new PatternNode(PatternKind.Binding, new(source, range.Join(name.SourceLocation.Range)))
		{
			Mode = mode,
			CaseName = name
		};
	}
	
	public static PatternNode CreateValue(IExpressionNode value) =>
		new(PatternKind.Value, value.SourceLocation) { Value = value };
	
	public static PatternNode CreateRange(IExpressionNode lower, Token op, IExpressionNode upper)
	{
		var (source, range) = lower.SourceLocation;
		return new PatternNode(PatternKind.Range, new(source, range.Join(upper.SourceLocation.Range)))
		{
			Value = lower,
			Operator = op,
			Upper = upper
		};
	}
	
	public static PatternNode CreateRelational(Token op, IExpressionNode value)
	{
		var (source, range) = op.SourceLocation;
		return new PatternNode(PatternKind.Relational, new(source, range.Join(value.SourceLocation.Range)))
		{
			Operator = op,
			Value = value
		};
	}
	
	public bool IsDestructuring => HasParentheses &&
	                               Elements.Any(static element => element.Field is not null ||
	                                                              element.Kind == PatternKind.Binding ||
	                                                              element.Binding is not null);
	
	public PatternNode WithValue(IExpressionNode value) => Copy(value, Field, Binding, Constant);
	public PatternNode WithField(Token field) => Copy(Value, field, Binding, Constant);
	public PatternNode WithBinding(PatternNode binding) => Copy(Value, Field, binding, Constant);
	public PatternNode WithConstant(Token constant) => Copy(Value, Field, Binding, constant);
	
	private PatternNode Copy(IExpressionNode? value, Token? field, PatternNode? binding, Token? constant) =>
		new(Kind, SourceLocation)
		{
			TypePath = TypePath,
			CaseName = CaseName,
			Elements = Elements,
			HasParentheses = HasParentheses,
			Type = Type,
			Declared = Declared,
			Mode = Mode,
			Value = value,
			Upper = Upper,
			Operator = Operator,
			Field = field,
			Binding = binding,
			Constant = constant
		};
}