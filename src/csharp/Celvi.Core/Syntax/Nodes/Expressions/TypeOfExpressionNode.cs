using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class TypeOfExpressionNode(ITypeNode target, SourceLocation sourceLocation) : IExpressionNode
{
	public ITypeNode Target { get; } = target;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}