using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Cella.Core.Lowering;
using Cella.Core.Symbols;

namespace Cella.Core.Analysis;

public abstract record Projection;
public sealed record FieldProjection(FieldSymbol Field) : Projection;

public sealed record IndexProjection(BigInteger? Index) : Projection
{
	public Value? Source { get; init; }
	
	public bool Equals(IndexProjection? other) => other is not null && Index == other.Index;
	
	public override int GetHashCode() => Index.GetHashCode();
}

[SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global", Justification = "Compared by record equality")]
public sealed record PayloadProjection(EnumCaseSymbol Case, int Index) : Projection;

public sealed record DerefProjection : Projection;
public sealed record CaptureProjection : Projection;

public sealed record Place(VariableSymbol Root, ImmutableArray<Projection> Path)
{
	public Place Project(Projection projection) => this with { Path = Path.Add(projection) };
	
	public Place AddressedStorage => Path.FirstOrDefault(static projection => projection is IndexProjection) is
		{ } element
		? this with { Path = Path[..Path.IndexOf(element)] }
		: this;
}