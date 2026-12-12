using System.Collections.Immutable;

namespace Celvi.Core.Text;

public sealed record InterpolatedString(ImmutableArray<string> Segments, ImmutableArray<InterpolationHole> Holes);

public readonly record struct InterpolationHole
(
	Token Open,
	ImmutableArray<Token> Tokens,
	SourceLocation Close,
	string Spec,
	SourceLocation SpecLocation
);