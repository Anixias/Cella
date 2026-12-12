using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class QualifiedTypeNode(SourceLocation sourceLocation, IEnumerable<Token> parts) : ITypeNode
{
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public ImmutableArray<Token> Parts { get; } = parts.ToImmutableArray();
}