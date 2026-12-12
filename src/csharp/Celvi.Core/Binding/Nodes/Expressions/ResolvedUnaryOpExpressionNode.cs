using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedUnaryOpExpressionNode
(
	IResolvedExpressionNode operand,
	OperationImpl? operation,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = operation?.ReturnType ?? NativeSymbols.Invalid;
	public IResolvedExpressionNode Operand { get; } = operand;
	public OperationImpl? Operation { get; } = operation;
	public IExpressionNode Syntax { get; } = syntax;
}