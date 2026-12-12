using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public interface ISyntaxNode
{
	SourceLocation SourceLocation { get; }
}