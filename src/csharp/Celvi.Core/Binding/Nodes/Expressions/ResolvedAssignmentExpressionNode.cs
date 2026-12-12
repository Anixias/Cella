using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedAssignmentExpressionNode
(
	TypeSymbol type,
	IResolvedExpressionNode left,
	Token op,
	IResolvedExpressionNode right,
	OperationImpl? operation,
	IExpressionNode syntax,
	bool isOwnStore
) : IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
	public IResolvedExpressionNode Left { get; } = left;
	public Token Op { get; } = op;
	public IResolvedExpressionNode Right { get; } = right;
	public OperationImpl? Operation { get; } = operation;
	public bool IsOwnStore { get; } = isOwnStore;
}