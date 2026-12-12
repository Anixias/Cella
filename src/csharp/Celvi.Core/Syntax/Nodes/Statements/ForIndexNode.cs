using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ForIndexNode(Token name) : ISyntaxNode
{
	public Token Name { get; } = name;
	public SourceLocation SourceLocation => Name.SourceLocation;
}