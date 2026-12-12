using Celvi.Core.Binding.Conversions;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedConversionExpressionNode
(
	IResolvedExpressionNode source,
	Conversion conversion,
	IExpressionNode syntax
) : IResolvedExpressionNode
{
	public IResolvedExpressionNode Source { get; } = source;
	public Conversion Conversion { get; } = conversion;
	public TypeSymbol Type { get; } = conversion.To;
	public IExpressionNode Syntax { get; } = syntax;
}