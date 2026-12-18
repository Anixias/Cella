using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Symbols;

namespace Celvi.Core.Binding.Constants;

internal sealed class Cell(Constant? value)
{
	public Constant? Value { get; set; } = value;
	public bool IsStatic { get; set; }
}

internal sealed record Place(Cell Root, ImmutableArray<PlaceStep> Path)
{
	public Place Then(PlaceStep step) => this with { Path = Path.Add(step) };
}

internal abstract record PlaceStep;
internal sealed record FieldStep(FieldSymbol Field) : PlaceStep;
internal sealed record ElementStep(BigInteger Position) : PlaceStep;
internal sealed record PayloadStep(EnumCaseSymbol Case, int Position) : PlaceStep;

internal sealed class ReferenceConstant(TypeSymbol type, Place place) : Constant(type)
{
	public Place Place { get; } = place;
	
	public bool IsStatic => Place.Root.IsStatic && Place.Path.All(static step => step is not PayloadStep);
}