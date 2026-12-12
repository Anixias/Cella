using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedVarExpressionNode(VariableSymbol symbol, TypeSymbol type, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public VariableSymbol Symbol { get; } = symbol;
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
}