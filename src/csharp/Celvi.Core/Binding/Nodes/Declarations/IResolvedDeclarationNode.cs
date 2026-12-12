using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public interface IResolvedDeclarationNode : IResolvedNode
{
	IDeclarationNode Syntax { get; }
}

[TreeVisitor<IResolvedDeclarationNode>]
public partial interface IResolvedDeclarationNodeVisitor;