using System.Numerics;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.Core.Analysis;

public sealed class EventLinearizer
{
	private readonly Dictionary<int, List<LocalVariableSymbol>> _scopeLocals = [];
	private List<MemoryEvent> events = [];
	
	public Func<Place, Value, BigInteger?>? ResolveIndex { get; set; }
	
	public EventLinearizer(LoweredFunction function)
	{
		foreach (var block in function.Blocks)
		{
			foreach (var instruction in block.Instructions)
			{
				if (instruction is LocalVarInstruction local)
					_scopeLocals.GetOrAdd(local.ScopeId).Add(local.Symbol);
			}
		}
	}
	
	public static OrderedDictionary<BasicBlock, List<MemoryEvent>> Linearize(LoweredFunction function)
	{
		var linearizer = new EventLinearizer(function);
		return new(function.Blocks.Select(block => KeyValuePair.Create(block, linearizer.Linearize(block))));
	}
	
	public List<MemoryEvent> Linearize(BasicBlock block) =>
		[..block.Instructions.SelectMany(Linearize), ..Linearize(block.Terminator)];
	
	public List<MemoryEvent> Linearize(IInstruction instruction)
	{
		events = [];
		AddInstruction(instruction);
		return events;
	}
	
	public List<MemoryEvent> Linearize(IBlockTerminator terminator)
	{
		events = [];
		switch (terminator)
		{
			case ConditionalBranchTerminator conditional:
				AddValue(conditional.Condition);
				break;
			
			case SwitchTerminator branch:
				AddValue(branch.Value);
				break;
			
			case ReturnTerminator { Value: { } value }:
				AddValue(value);
				break;
		}
		
		return events;
	}
	
	private void AddInstruction(IInstruction instruction)
	{
		switch (instruction)
		{
			case LocalVarInstruction i:
				AddValue(i.Initializer);
				events.Add(new DefineEvent(i.Symbol, i.Initializer switch
				{
					UndefValue => DefineKind.Undef,
					DefaultValue => DefineKind.Default,
					_ => DefineKind.Value
				}, i.SourceLocation));
				
				break;
			
			case ExpressionInstruction i:
				AddValue(i.Value);
				break;
			
			case DropInstruction i:
				AddOperands(i.Value);
				if (FindPlace(i.Value) is not { } place)
					break;
				
				events.Add(new DropEvent(place, i));
				if (i.LeavesEmpty)
					events.Add(new AccessEvent(place, AccessKind.Move, i.SourceLocation)
					{
						Moved = i.Value,
						IsSkipped = true
					});
				
				break;
			
			case EndScopeInstruction i when _scopeLocals.TryGetValue(i.ScopeId, out var locals):
				foreach (var local in locals)
					events.Add(new StorageDeadEvent(local, i.SourceLocation));
				
				break;
		}
	}
	
	private void AddValue(Value value)
	{
		while (true)
		{
			switch (value)
			{
				case MoveValue v:
					AddAccess(v.Place, AccessKind.Move, v.CopyWrite);
					break;
				
				case AssignValue v:
					AddValue(v.Right);
					AddOperands(v.Left);
					if (FindPlace(v.Left) is { } target)
						events.Add(new WriteEvent(target, v.Left.SourceLocation));
					
					break;
				
				case UnaryOpValue
				{
					Op: UnaryOperation.AddressOf,
					Operand: VariableValue { Variable.Symbol: LocalVariableSymbol { IsFilledInPlace: true } }
				}:
					break;
				
				case UnaryOpValue { Op: UnaryOperation.AddressOf } v:
					AddAccess(v.Operand,
						v is { IsRaw: true, Type: PointerType { IsReadOnly: false } }
							? AccessKind.Address
							: AccessKind.ReadAddress);
					
					break;
				
				case AccessValue { Member: not FieldSymbol } v:
					value = v.Target;
					continue;
				
				case VariableValue or GlobalValue or AccessValue or IndexerValue or EnumPayloadValue or
					UnaryOpValue { Op: UnaryOperation.Dereference }:
					AddAccess(value, AccessKind.Read);
					break;
				
				case EnumTagValue v:
					value = v.Target;
					continue;
				
				case CallValue
				{
					Function.Symbol.Kind: FunctionKind.Constructor,
					Arguments: [UnaryOpValue { Op: UnaryOperation.AddressOf, Operand: var self }, ..]
				} v:
					AddArguments([..v.Arguments.Skip(1)]);
					AddOperands(self);
					if (FindPlace(self) is { } constructed)
						events.Add(new WriteEvent(constructed, self.SourceLocation));
					
					break;
				
				case CallValue v:
					AddArguments(v.Arguments);
					break;
				
				case IndirectCallValue v:
					AddValue(v.Target);
					AddArguments(v.Arguments);
					break;
				
				case ClosureValue v:
					AddValues(v.Captures);
					break;
				
				case ConversionValue v:
					value = v.Source;
					continue;
				
				case UnaryOpValue v:
					value = v.Operand;
					continue;
				
				case BinOpValue v:
					AddValue(v.Left);
					value = v.Right;
					continue;
				
				case PointerOffsetValue v:
					AddValue(v.Pointer);
					value = v.Offset;
					continue;
				
				case PointerDifferenceValue v:
					AddValue(v.Left);
					value = v.Right;
					continue;
				
				case EnumValue v:
					AddValues(v.Payload);
					break;
				
				case ArrayValue v:
					AddValues(v.Elements);
					break;
				
				case FStrValue v:
					if (v.Text is { } text)
						AddValue(text);
					
					if (v.Values is { } values)
						AddValue(values);
					
					break;
				
				case FStrPartValue v:
					AddValue(v.Target);
					value = v.Index;
					continue;
				
				case AtomicValue v:
					AddValues([v.Pointer, v.Expected, v.Operand]);
					break;
			}
			
			break;
		}
	}
	
	private void AddArguments(IReadOnlyList<Value> arguments)
	{
		AddValues(arguments);
		foreach (var lent in arguments.SkipLast(1).SelectMany(FindLent))
		{
			if (FindPlace(lent) is { } place)
				events.Add(new AccessEvent(place, AccessKind.Read, lent.SourceLocation));
		}
	}
	
	private static IEnumerable<Value> FindLent(Value argument) => argument switch
	{
		UnaryOpValue { Op: UnaryOperation.AddressOf } v => [v.Operand],
		ConversionValue v => FindLent(v.Source),
		_ => []
	};
	
	private void AddValues(IEnumerable<Value?> values)
	{
		foreach (var value in values)
		{
			if (value is not null)
				AddValue(value);
		}
	}
	
	private void AddAccess(Value place, AccessKind kind, SourceLocation? copyWrite = null)
	{
		AddOperands(place);
		if (FindPlace(place) is { } target)
			events.Add(new AccessEvent(target, kind, place.SourceLocation)
			{
				CopyWrite = copyWrite,
				Moved = kind == AccessKind.Move ? place : null
			});
	}
	
	private void AddOperands(Value place)
	{
		switch (place)
		{
			case AccessValue v:
				AddBase(v.Target);
				break;
			
			case IndexerValue { Target.Type: StringType } v:
				AddValue(v.Target);
				AddValue(v.Index);
				break;
			
			case IndexerValue v:
				AddBase(v.Target);
				AddValue(v.Index);
				break;
			
			case EnumPayloadValue v:
				AddBase(v.Target);
				break;
			
			case UnaryOpValue { Op: UnaryOperation.Dereference } v when FindPlace(v) is null:
				AddValue(v.Operand);
				break;
		}
	}
	
	private void AddBase(Value target)
	{
		if (IsPlace(target))
			AddOperands(target);
		else
			AddValue(target);
	}
	
	private static bool IsPlace(Value value) => value switch
	{
		VariableValue or GlobalValue or UnaryOpValue { Op: UnaryOperation.Dereference } => true,
		AccessValue v => IsPlace(v.Target),
		IndexerValue { Target.Type: StringType } => true,
		IndexerValue v => IsPlace(v.Target),
		EnumPayloadValue v => IsPlace(v.Target),
		_ => false
	};
	
	internal static Place? GetPlace(Value value) => GetPlace(value, null);
	
	private Place? FindPlace(Value value) => GetPlace(value, ResolveIndex);
	
	private static Place? GetPlace(Value value, Func<Place, Value, BigInteger?>? resolve) => value switch
	{
		VariableValue v => new(v.Variable.Symbol, []),
		GlobalValue v => new(v.Global.Symbol, []),
		UnaryOpValue
			{
				Op: UnaryOperation.Dereference, Operand: VariableValue { Variable.Symbol: var symbol } operand
			} =>
			symbol switch
			{
				ParameterSymbol { Mode: ParameterMode.Mut } => new(symbol, []),
				LocalVariableSymbol { IsAlias: true } => new(symbol, [new DerefProjection()]),
				ParameterSymbol { Mode: ParameterMode.Value } or LocalVariableSymbol { Captured: null }
					when operand.Type is PointerType => new(symbol, [new DerefProjection()]),
				_ => null
			},
		AccessValue { Target.Type: RecordSymbol { IsUnion: true } } v => GetPlace(v.Target, resolve),
		AccessValue { Member: FieldSymbol field } v => GetPlace(v.Target, resolve)?.Project(new FieldProjection(field)),
		IndexerValue { Target.Type: StringType } => null,
		IndexerValue v => GetPlace(v.Target, resolve) is { } target
			? target.Project(new IndexProjection(GetConstantIndex(v.Index) ?? resolve?.Invoke(target, v.Index))
			{
				Source = v.Index
			})
			: null,
		EnumPayloadValue v => GetPlace(v.Target, resolve)?.Project(new PayloadProjection(v.Case, v.Index)),
		_ => null
	};
	
	private static BigInteger? GetConstantIndex(Value index) =>
		index is ConstantValue { Value: BigInteger value } ? value : null;
}