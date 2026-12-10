using Cella.Core.Text;

namespace Cella.Core.Syntax.Nodes;

public sealed class DeferStatementNode(IStatementNode body, SourceLocation sourceLocation) : IStatementNode
{
	public IStatementNode Body { get; } = body;
	public SourceLocation SourceLocation { get; } = sourceLocation;
}
