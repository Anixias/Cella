using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class NameOfExpressionNode(IExpressionNode name, SourceLocation sourceLocation)
	: IExpressionNode
{
	public IExpressionNode Name { get; } = name;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}