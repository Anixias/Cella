using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ContinueExpressionNode(SourceLocation sourceLocation, IExpressionNode? label) : IExpressionNode
{
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public IExpressionNode? Label { get; } = label;
	public bool IsContained => false;
}