using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class IncompleteHeaderNode(Token identifier, IEnumerable<TypeParameterNode> typeParameters)
{
	public Token Identifier { get; } = identifier;
	public ImmutableArray<TypeParameterNode> TypeParameters { get; } = typeParameters.ToImmutableArray();
}