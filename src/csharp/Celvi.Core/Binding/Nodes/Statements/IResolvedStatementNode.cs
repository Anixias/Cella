using System.Collections.Immutable;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public interface IResolvedStatementNode : IResolvedNode
{
	IStatementNode Syntax { get; }
}

[TreeVisitor<IResolvedStatementNode>]
public partial interface IResolvedStatementNodeVisitor;

public sealed class ResolvedInvalidStatementNode(IStatementNode syntax) : IResolvedStatementNode
{
	public IStatementNode Syntax { get; } = syntax;
	public ImmutableArray<object> Parts { get; init; } = [];
}