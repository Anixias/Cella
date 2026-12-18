using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ConstraintTestExpressionNode
(
	IExpressionNode subject,
	TypeParameterNode constraints,
	SourceLocation sourceLocation
) : IExpressionNode
{
	public IExpressionNode Subject { get; } = subject;
	public TypeParameterNode Constraints { get; } = constraints;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => false;
}