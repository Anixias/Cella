using System.Collections.Immutable;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedBlockStatementNode(IEnumerable<IResolvedStatementNode> statements, IStatementNode syntax)
	: IResolvedStatementNode
{
	public ImmutableArray<IResolvedStatementNode> Statements { get; } = statements.ToImmutableArray();
	public IStatementNode Syntax { get; } = syntax;
}