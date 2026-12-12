using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedPackExpressionNode
(
	TypeSymbol type,
	TypeSymbol elementType,
	IEnumerable<IResolvedExpressionNode> values,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = type;
	public TypeSymbol ElementType { get; } = elementType;
	public ImmutableArray<IResolvedExpressionNode> Values { get; } = values.ToImmutableArray();
	public IExpressionNode Syntax { get; } = syntax;
}