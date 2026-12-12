using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class SpreadExpressionNode(IExpressionNode value, SourceLocation sourceLocation) : IExpressionNode
{
	public IExpressionNode Value { get; } = value;
	
	public SourceLocation SourceLocation { get; } = sourceLocation;
	
	public bool IsContained => false;
}