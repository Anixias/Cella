using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class MissingExpressionNode(SourceLocation sourceLocation) : IExpressionNode
{
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}