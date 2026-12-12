using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class MissingTypeNode(SourceLocation sourceLocation) : ITypeNode
{
	public SourceLocation SourceLocation { get; } = sourceLocation;
}