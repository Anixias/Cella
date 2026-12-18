using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class ModOfExpressionNode(ImmutableArray<Token> path, SourceLocation sourceLocation) : IExpressionNode
{
	public ImmutableArray<Token> Path { get; } = path;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public bool IsContained => true;
}