using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedErasedCallExpressionNode(ResolvedFunctionCallExpressionNode call) : IResolvedExpressionNode
{
	public ResolvedFunctionCallExpressionNode Call { get; } = call;
	public TypeSymbol Type => Call.Type;
	public IExpressionNode Syntax => Call.Syntax;
}