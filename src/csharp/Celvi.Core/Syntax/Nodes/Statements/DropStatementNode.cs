using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class DropStatementNode(IExpressionNode target, SourceLocation sourceLocation)
	: IStatementNode
{
	public IExpressionNode Target { get; } = target;
	public SourceLocation SourceLocation { get; } = sourceLocation;
}