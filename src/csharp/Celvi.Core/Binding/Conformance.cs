using System.Collections.Immutable;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed class Conformance
(
	TraitSymbol trait,
	ImmutableArray<TypeSymbol> arguments,
	TypeSymbol target,
	ImmutableArray<TypeParameterSymbol> parameters,
	ImplSymbol? impl,
	SourceLocation location
)
{
	private readonly OrderedDictionary<FunctionSymbol, Witness> _witnesses = [];
	private readonly OrderedDictionary<GlobalSymbol, GlobalSymbol> _constantWitnesses = [];
	
	public TraitSymbol Trait { get; } = trait;
	public ImmutableArray<TypeSymbol> Arguments { get; } = arguments;
	public TypeSymbol Target { get; } = target;
	public ImmutableArray<TypeParameterSymbol> Parameters { get; } = parameters;
	public ImplSymbol? Impl { get; } = impl;
	public SourceLocation Location { get; } = location;
	public bool IsImplied { get; init; }
	public bool IsConstant { get; init; }
	public Conformance? Template { get; init; }
	public ImmutableArray<TypeSymbol> FreeArguments { get; init; } = [];
	public bool IsTemplate => Template is null && Impl is { FreeParameters.IsEmpty: false };
	public OrderedDictionary<FunctionSymbol, Witness> Witnesses => Template?._witnesses ?? _witnesses;
	
	public OrderedDictionary<GlobalSymbol, GlobalSymbol> ConstantWitnesses =>
		Template?._constantWitnesses ?? _constantWitnesses;
	
	public ErrorContainment.Owner Owner { get; set; }
}

public abstract record Witness;
public sealed record FunctionWitness(FunctionSymbol Function, FunctionInfo Info) : Witness;
public sealed record NativeWitness(OperationImpl Operation, bool IsCompound = false) : Witness;
public sealed record MemberwiseWitness : Witness;
public sealed record DefaultWitness : Witness;
public sealed record ConversionWitness(Conversion Conversion) : Witness;
public sealed record SelfConversionWitness(Conversion Conversion) : Witness;