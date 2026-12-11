using Cella.Core.Lowering;
using Cella.Core.Symbols;
using Cella.Core.Text;

namespace Cella.Core.Analysis;

public enum AccessKind
{
	Read,
	ReadAddress,
	Address,
	Move
}

public enum DefineKind
{
	Value,
	Default,
	Undef
}

public abstract record MemoryEvent(SourceLocation Location);

public sealed record AccessEvent(Place Place, AccessKind Kind, SourceLocation Location) : MemoryEvent(Location)
{
	public SourceLocation? CopyWrite { get; init; }
	public Value? Moved { get; init; }
	public bool IsSkipped { get; init; }
}

public sealed record WriteEvent(Place Place, SourceLocation Location) : MemoryEvent(Location);

public sealed record DefineEvent(LocalVariableSymbol Local, DefineKind Kind, SourceLocation Location)
	: MemoryEvent(Location);

public sealed record DropEvent(Place Place, DropInstruction Instruction) : MemoryEvent(Instruction.SourceLocation);
public sealed record StorageDeadEvent(LocalVariableSymbol Local, SourceLocation Location) : MemoryEvent(Location);