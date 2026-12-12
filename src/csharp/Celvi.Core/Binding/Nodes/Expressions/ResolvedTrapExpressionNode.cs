using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedTrapExpressionNode(IExpressionNode syntax) : IResolvedExpressionNode
{
	public TypeSymbol Type => NativeSymbols.Never;
	public IExpressionNode Syntax { get; } = syntax;
}