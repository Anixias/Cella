using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class AlignOfExpressionNode(IExpressionNode target, SourceLocation sourceLocation)
	: IExpressionNode
{
	public IExpressionNode Target { get; } = target;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}