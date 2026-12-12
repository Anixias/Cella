using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedIndexerExpressionNode
(
	TypeSymbol type,
	IResolvedExpressionNode target,
	IResolvedExpressionNode index,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = type;
	public IResolvedExpressionNode Target { get; } = target;
	public IResolvedExpressionNode Index { get; } = index;
	public IExpressionNode Syntax { get; } = syntax;
}