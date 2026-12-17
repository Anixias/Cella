using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed record DocumentationNode
(
	ImmutableArray<Token> Lines,
	Token Target,
	ImmutableArray<DocumentationSection> Sections,
	ImmutableArray<SourceLocation> Tags
)
{
	public SourceLocation SourceLocation => Lines[0].SourceLocation;
}

public sealed record DocumentationSection(Token? Label, ImmutableArray<DocumentationPart> Parts);

public sealed record DocumentationPart
(
	string Text,
	DocumentationLink? Link = null,
	Token? Label = null,
	Token? Keyword = null
);

public sealed record DocumentationLink
(
	SourceLocation SourceLocation,
	ImmutableArray<Token> Path,
	ImmutableArray<Token> Signature
);