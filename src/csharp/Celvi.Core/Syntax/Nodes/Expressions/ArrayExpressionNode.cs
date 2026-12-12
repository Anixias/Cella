using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ArrayExpressionNode(IEnumerable<IExpressionNode> values, SourceLocation sourceLocation)
	: IExpressionNode
{
	public ImmutableArray<IExpressionNode> Values { get; } = values.ToImmutableArray();
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}