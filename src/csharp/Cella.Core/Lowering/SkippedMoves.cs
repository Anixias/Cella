using System.Collections.Immutable;
using System.Numerics;
using Cella.Core.Analysis;
using Cella.Core.Binding;
using Cella.Core.Binding.Conversions;
using Cella.Core.Binding.Operations;
using Cella.Core.Symbols;

namespace Cella.Core.Lowering;

public readonly record struct Branch(IBlockTerminator Terminator, BasicBlock Target)
{
	public IBlockTerminator Redirect(BasicBlock taken, BasicBlock other)
	{
		var target = Target;
		return Terminator switch
		{
			ConditionalBranchTerminator t => new ConditionalBranchTerminator(t.Condition, Pick(t.TrueTarget),
				Pick(t.FalseTarget), t.SourceLocation),
			SwitchTerminator t => new SwitchTerminator(t.Value, Pick(t.DefaultTarget),
				[..t.Cases.Select(c => (c.Value, Pick(c.Target)))], t.SourceLocation),
			var terminator => terminator
		};
		
		BasicBlock Pick(BasicBlock original) => original == target ? taken : other;
	}
}

public sealed record SkippedMove(Value Place, IReadOnlyList<Branch> Guards);

public sealed class SkippedMoves
{
	private readonly TypePool _typePool;
	private readonly EventLinearizer _linearizer;
	private readonly BasicBlock _entry;
	private readonly List<BasicBlock> _blocks;
	private readonly Dictionary<BasicBlock, ImmutableList<Branch>> _paths = [];
	private readonly Dictionary<VariableSymbol, Value> _initializers = [];
	private readonly HashSet<VariableSymbol> _written;
	
	public SkippedMoves(LoweredFunction function, BasicBlock entry, IEnumerable<BasicBlock> others, TypePool typePool)
	{
		_typePool = typePool;
		_linearizer = new(function);
		_entry = entry;
		HashSet<BasicBlock> region = [entry, ..others];
		_blocks = CfgUtils.GetReversePostorder(entry).Where(region.Contains).ToList();
		_written = _blocks.SelectMany(_linearizer.Linearize).OfType<WriteEvent>().Select(static e => e.Place.Root)
			.ToHashSet();
		
		foreach (var local in _blocks.SelectMany(static block => block.Instructions).OfType<LocalVarInstruction>())
			_initializers[local.Symbol] = local.Initializer;
	}
	
	public List<SkippedMove> Find()
	{
		foreach (var block in _blocks)
			_paths[block] = block == _entry
				? []
				: block.GetPredecessors().Where(_paths.ContainsKey).Select(from => Extend(from, block))
					.Aggregate(GetSharedPath);
		
		return _blocks.SelectMany(block => _linearizer.Linearize(block).OfType<AccessEvent>()
				.Where(IsDroppable)
				.Select(move => GetGuards(_paths[block]) is { } guards ? new SkippedMove(move.Moved!, guards) : null))
			.OfType<SkippedMove>()
			.Reverse()
			.ToList();
	}
	
	private ImmutableList<Branch> Extend(BasicBlock from, BasicBlock to) =>
		from.Terminator is BranchTerminator ? _paths[from] : _paths[from].Add(new(from.Terminator, to));
	
	private static ImmutableList<Branch> GetSharedPath(ImmutableList<Branch> first, ImmutableList<Branch> second) =>
		[..first.Zip(second).TakeWhile(static pair => pair.First == pair.Second).Select(static pair => pair.First)];
	
	private bool IsDroppable(AccessEvent access) => access.Moved is { } moved && _typePool.NeedsDrop(moved.Type) &&
	                                                !IsChanged(access.Place.Root) && access.Place.Path.All(projection =>
		                                                projection switch
		                                                {
			                                                DerefProjection => false,
			                                                IndexProjection { Index: null, Source: { } index } =>
				                                                IsUnchanged(index),
			                                                _ => true
		                                                });
	
	private bool IsUnchanged(Value index) => _linearizer.Linearize(new ExpressionInstruction(index))
		.All(e => e is AccessEvent read && !IsChanged(read.Place.Root));
	
	private bool IsChanged(VariableSymbol symbol) => _written.Contains(symbol) || _initializers.ContainsKey(symbol);
	
	private List<Branch>? GetGuards(ImmutableList<Branch> path)
	{
		var guards = new List<Branch>();
		foreach (var branch in path)
		{
			if (Repeat(branch.Terminator) is { } repeated)
				guards.Add(branch with { Terminator = repeated });
			else if (branch.Terminator is ConditionalBranchTerminator { Condition: var condition } &&
			         !DependsOnWork(condition))
				return null;
		}
		
		return guards;
	}
	
	private IBlockTerminator? Repeat(IBlockTerminator terminator) => terminator switch
	{
		ConditionalBranchTerminator t => Repeat(t.Condition) is { } condition
			? new ConditionalBranchTerminator(condition, t.TrueTarget, t.FalseTarget, t.SourceLocation)
			: null,
		SwitchTerminator t => Repeat(t.Value) is { } value
			? new SwitchTerminator(value, t.DefaultTarget, t.Cases, t.SourceLocation)
			: null,
		_ => null
	};
	
	private Value? Repeat(Value value) => value switch
	{
		ConstantValue => value,
		VariableValue { Variable.Symbol: var symbol } when _written.Contains(symbol) => null,
		VariableValue { Variable.Symbol: var symbol } when _initializers.TryGetValue(symbol, out var initializer) =>
			Repeat(initializer),
		VariableValue => _typePool.IsCopy(value.Type) ? value : null,
		AccessValue { Member: FieldSymbol } v => Repeat(v.Target) is { } target
			? new AccessValue(v.Type, target, v.Member, v.SourceLocation)
			: null,
		EnumTagValue { Type: IntegerType type } v => Repeat(v.Target) is { } target
			? new EnumTagValue(type, target, v.SourceLocation)
			: null,
		UnaryOpValue { Op: UnaryOperation.LogicalNot or UnaryOperation.Identity } v =>
			Repeat(v.Operand) is { } operand ? new UnaryOpValue(v.Type, operand, v.Op, v.SourceLocation) : null,
		BinOpValue v => FindUntrappedOperation(v) is { } op && Repeat(v.Left) is { } left &&
		                Repeat(v.Right) is { } right
			? new BinOpValue(v.Type, left, right, op, v.SourceLocation)
			: null,
		ConversionValue { Conversion: IdentityConversion or IntegerConversion { Kind: ConversionKind.Implicit } } v =>
			Repeat(v.Source) is { } source ? new ConversionValue(source, v.Conversion, v.SourceLocation) : null,
		_ => null
	};
	
	private static BinaryOperation? FindUntrappedOperation(BinOpValue value) => value.Op switch
	{
		_ when value.Type is not IntegerStorageType => value.Op,
		BinaryOperation.Addition => BinaryOperation.WrappingAddition,
		BinaryOperation.Subtraction => BinaryOperation.WrappingSubtraction,
		BinaryOperation.Multiplication => BinaryOperation.WrappingMultiplication,
		BinaryOperation.Division or BinaryOperation.Modulo
			when value.Right is not ConstantValue { Value: BigInteger { Sign: > 0 } } => null,
		BinaryOperation.ShiftLeft or BinaryOperation.ShiftRight => null,
		_ => value.Op
	};
	
	private bool DependsOnWork(Value value) => value switch
	{
		ConstantValue => false,
		VariableValue { Variable.Symbol: var symbol } => !_written.Contains(symbol) &&
		                                                 _initializers.TryGetValue(symbol, out var initializer) &&
		                                                 DependsOnWork(initializer),
		BinOpValue { Op: BinaryOperation.LogicalAnd or BinaryOperation.LogicalOr } v =>
			DependsOnWork(v.Left) && DependsOnWork(v.Right),
		BinOpValue v => DependsOnWork(v.Left) || DependsOnWork(v.Right),
		UnaryOpValue { Op: not (UnaryOperation.AddressOf or UnaryOperation.Dereference) } v =>
			DependsOnWork(v.Operand),
		ConversionValue v => DependsOnWork(v.Source),
		_ => true
	};
}