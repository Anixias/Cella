using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ReadOnlyPointerTypeNode(Token keyword, ITypeNode? target, SourceLocation sourceLocation)
	: ITypeNode
{
	public Token Keyword { get; } = keyword;
	public ITypeNode? Target { get; } = target;
	public SourceLocation SourceLocation { get; } = sourceLocation;
}