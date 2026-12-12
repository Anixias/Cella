using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedOwnExpressionNode(IResolvedExpressionNode value, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public IResolvedExpressionNode Value { get; } = value;
	public TypeSymbol Type { get; } = value.Type;
	public IExpressionNode Syntax { get; } = syntax;
}