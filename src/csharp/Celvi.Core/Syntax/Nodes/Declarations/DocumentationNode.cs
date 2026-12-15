using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed record DocumentationNode
(
	SourceLocation SourceLocation,
	Token Target,
	ImmutableArray<DocumentationSection> Sections
);

public sealed record DocumentationSection(Token? Label, ImmutableArray<DocumentationPart> Parts);
public sealed record DocumentationPart(string Text, DocumentationLink? Link = null, Token? Label = null);

public sealed record DocumentationLink
(
	SourceLocation SourceLocation,
	ImmutableArray<Token> Path,
	ImmutableArray<Token> Signature
);