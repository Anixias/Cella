using Cella.Core.Syntax.Nodes;

namespace Cella.Core.Binding.Nodes;

public sealed class ResolvedDeferStatementNode(IResolvedStatementNode body, IStatementNode syntax)
	: IResolvedStatementNode
{
	public IResolvedStatementNode Body { get; } = body;
	public IStatementNode Syntax { get; } = syntax;
}
