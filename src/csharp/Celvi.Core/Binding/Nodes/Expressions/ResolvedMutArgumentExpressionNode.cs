using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedMutArgumentExpressionNode
(
	IResolvedExpressionNode place,
	PointerType type,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public IResolvedExpressionNode Place { get; } = place;
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
	public string? OnlyMutOperator { get; init; }
}