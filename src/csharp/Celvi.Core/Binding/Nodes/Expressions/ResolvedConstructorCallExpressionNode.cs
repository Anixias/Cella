using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedConstructorCallExpressionNode
(
	FunctionInfo function,
	IEnumerable<IResolvedExpressionNode> arguments,
	TypeSymbol type,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public FunctionInfo Function { get; } = function;
	public ImmutableArray<IResolvedExpressionNode> Arguments { get; } = arguments.ToImmutableArray();
	public TypeSymbol Type { get; } = type; // Constructors always return void, bypass
	public IExpressionNode Syntax { get; } = syntax;
}