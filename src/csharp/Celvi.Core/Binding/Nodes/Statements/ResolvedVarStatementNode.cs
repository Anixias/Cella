using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedVarStatementNode
(
	LocalVariableSymbol symbol,
	IResolvedExpressionNode? initializer,
	IStatementNode syntax
) : IResolvedStatementNode
{
	public LocalVariableSymbol Symbol { get; } = symbol;
	public IResolvedExpressionNode? Initializer { get; } = initializer;
	public IStatementNode Syntax { get; } = syntax;
}