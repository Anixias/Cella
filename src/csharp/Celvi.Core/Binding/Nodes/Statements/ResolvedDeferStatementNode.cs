using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedDeferStatementNode(IResolvedStatementNode body, IStatementNode syntax)
	: IResolvedStatementNode
{
	public IResolvedStatementNode Body { get; } = body;
	public IStatementNode Syntax { get; } = syntax;
}