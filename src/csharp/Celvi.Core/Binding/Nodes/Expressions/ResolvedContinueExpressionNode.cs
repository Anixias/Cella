using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedContinueExpressionNode(LabelSymbol? label, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public TypeSymbol Type => NativeSymbols.Never;
	public LabelSymbol? Label { get; } = label;
	public IExpressionNode Syntax { get; } = syntax;
}