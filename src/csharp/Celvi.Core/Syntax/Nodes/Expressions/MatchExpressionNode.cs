using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class MatchExpressionNode
(
	Token keyword,
	IExpressionNode value,
	IEnumerable<MatchExpressionArmNode> arms,
	SourceLocation sourceLocation
) : IExpressionNode
{
	public Token Keyword { get; } = keyword;
	public IExpressionNode Value { get; } = value;
	public ImmutableArray<MatchExpressionArmNode> Arms { get; } = arms.ToImmutableArray();
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}

public sealed class MatchExpressionArmNode
(
	IEnumerable<PatternNode> patterns,
	IExpressionNode? guard,
	SourceLocation sourceLocation,
	IExpressionNode? value
)
{
	public ImmutableArray<PatternNode> Patterns { get; } = patterns.ToImmutableArray();
	public IExpressionNode? Guard { get; } = guard;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public IExpressionNode? Value { get; } = value;
}