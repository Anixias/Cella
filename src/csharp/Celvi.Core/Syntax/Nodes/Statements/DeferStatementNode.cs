using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class DeferStatementNode(IStatementNode body, SourceLocation sourceLocation) : IStatementNode
{
	public IStatementNode Body { get; } = body;
	public SourceLocation SourceLocation { get; } = sourceLocation;
}