using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedArrayExpressionNode : IResolvedExpressionNode
{
	public ImmutableArray<IResolvedExpressionNode> Values { get; }
	public TypeSymbol Type { get; }
	public IExpressionNode Syntax { get; }
	
	public ResolvedArrayExpressionNode(TypeSymbol type, IEnumerable<IResolvedExpressionNode> values,
		IExpressionNode syntax)
	{
		Values = values.ToImmutableArray();
		Type = type;
		Syntax = syntax;
	}
}