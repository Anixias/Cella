using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedUndefExpressionNode(TypeSymbol type, IExpressionNode syntax) : IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
}