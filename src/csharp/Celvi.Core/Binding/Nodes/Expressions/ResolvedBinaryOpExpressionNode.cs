using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedBinaryOpExpressionNode
(
	IResolvedExpressionNode left,
	IResolvedExpressionNode right,
	OperationImpl? operation,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = operation?.ReturnType ?? NativeSymbols.Invalid;
	public IExpressionNode Syntax { get; } = syntax;
	public IResolvedExpressionNode Left { get; } = left;
	public IResolvedExpressionNode Right { get; } = right;
	public OperationImpl? Operation { get; } = operation;
}