using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ExpressionStatementNode(IExpressionNode expressionNode)
	: IStatementNode
{
	public IExpressionNode ExpressionNode { get; } = expressionNode;
	public SourceLocation SourceLocation { get; } = expressionNode.SourceLocation;
	public bool DiscardsValue { get; init; }
}