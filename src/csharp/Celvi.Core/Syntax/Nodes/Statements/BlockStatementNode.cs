using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class BlockStatementNode(SourceLocation sourceLocation, ImmutableArray<IStatementNode> statementNodes)
	: IStatementNode
{
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public ImmutableArray<IStatementNode> StatementNodes { get; } = statementNodes;
}