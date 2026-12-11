using System.Collections.Immutable;
using Cella.Core.Symbols;
using Cella.Core.Syntax.Nodes;

namespace Cella.Core.Binding.Nodes;

public sealed class ResolvedClosureExpressionNode
(
	FunctionInfo function,
	IEnumerable<IResolvedExpressionNode> captures,
	ClosureType type,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public FunctionInfo Function { get; } = function;
	public ImmutableArray<IResolvedExpressionNode> Captures { get; } = captures.ToImmutableArray();
	public ClosureType Type { get; } = type;
	TypeSymbol IResolvedExpressionNode.Type => Type;
	public IExpressionNode Syntax { get; } = syntax;
}