using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Symbols;

namespace Celvi.Core.Binding.Constants;

public abstract class Constant(TypeSymbol type)
{
	public TypeSymbol Type { get; } = type;
}

public sealed class InvalidConstant : Constant
{
	public static InvalidConstant Instance { get; } = new();
	
	private InvalidConstant() : base(NativeSymbols.Invalid)
	{
	}
}

public sealed class IntegerConstant(TypeSymbol type, BigInteger value) : Constant(type)
{
	public BigInteger Value { get; } = value;
}

public sealed class FloatConstant(TypeSymbol type, double value) : Constant(type)
{
	public double Value { get; } = value;
	public ulong? Bits { get; init; }
}

public sealed class BoolConstant : Constant
{
	public static BoolConstant True { get; } = new(true);
	public static BoolConstant False { get; } = new(false);
	
	public bool Value { get; }
	
	private BoolConstant(bool value) : base(NativeSymbols.Bool)
	{
		Value = value;
	}
	
	public static BoolConstant From(bool value) => value ? True : False;
}

public sealed class NullConstant(TypeSymbol type) : Constant(type);

public sealed class StringConstant(TypeSymbol type, object value) : Constant(type)
{
	public object Value { get; } = value;
	
	public string Text => Value switch
	{
		StrValue text => Encoding.UTF8.GetString(text.Bytes),
		byte[] bytes => Encoding.UTF8.GetString(bytes, 0, bytes.Length - 1),
		_ => (string)Value
	};
}

public sealed class RecordConstant(TypeSymbol type, IEnumerable<Constant> fields) : Constant(type)
{
	public ImmutableArray<Constant> Fields { get; } = fields.ToImmutableArray();
}

public sealed class UnionConstant(TypeSymbol type, IEnumerable<byte> bytes) : Constant(type)
{
	public ImmutableArray<byte> Bytes { get; } = bytes.ToImmutableArray();
}

public sealed class ArrayConstant : Constant
{
	private readonly ImmutableArray<Constant> _given;
	private readonly Constant? _filler;
	
	private readonly ImmutableDictionary<BigInteger, Constant> _changes =
		ImmutableDictionary<BigInteger, Constant>.Empty;
	
	private ImmutableArray<Constant> elements;
	
	public ArrayConstant(ArrayType type, IEnumerable<Constant> elements) : base(type)
	{
		ArrayType = type;
		_given = [..elements];
		this.elements = _given;
	}
	
	public ArrayConstant(ArrayType type, Constant filler) : base(type)
	{
		ArrayType = type;
		_given = [];
		_filler = filler;
	}
	
	private ArrayConstant(ArrayConstant previous, BigInteger index, Constant value) : base(previous.Type)
	{
		ArrayType = previous.ArrayType;
		(_given, _filler, _changes) = previous.elements.IsDefault
			? (previous._given, previous._filler, previous._changes)
			: (previous.elements, null, _changes);
		
		_changes = _changes.SetItem(index, value);
	}
	
	public ArrayType ArrayType { get; }
	
	public ImmutableArray<Constant> Elements
	{
		get
		{
			if (elements.IsDefault)
				elements = BuildElements();
			
			return elements;
		}
	}
	
	public IEnumerable<(Constant Value, BigInteger Count)> Parts => _changes.Values
		.Concat(_given.Where((_, index) => !_changes.ContainsKey(index)))
		.Select(static value => (value, BigInteger.One))
		.Concat(_filler is null ? [] : [(_filler, ArrayType.Length - _changes.Count)]);
	
	public Constant this[BigInteger index] =>
		_changes.TryGetValue(index, out var changed) ? changed : _filler ?? _given[(int)index];
	
	public ArrayConstant With(BigInteger index, Constant value) => new(this, index, value);
	
	private ImmutableArray<Constant> BuildElements()
	{
		var built = _filler is null ? [.._given] : new Constant[(int)ArrayType.Length];
		if (_filler is not null)
			Array.Fill(built, _filler);
		
		foreach (var (index, value) in _changes)
			built[(int)index] = value;
		
		return ImmutableCollectionsMarshal.AsImmutableArray(built);
	}
}

public sealed class FunctionConstant(FunctionInfo function, TypeSymbol type) : Constant(type)
{
	public FunctionInfo Function { get; } = function;
}

public sealed class EnumConstant(TypeSymbol type, EnumCaseSymbol enumCase, IEnumerable<Constant> payload)
	: Constant(type)
{
	public EnumCaseSymbol Case { get; } = enumCase;
	public ImmutableArray<Constant> Payload { get; } = payload.ToImmutableArray();
}

public sealed class EnumTagConstant(TypeSymbol type, BigInteger tag) : Constant(type)
{
	public BigInteger Tag { get; } = tag;
}

public sealed class ZeroConstant(TypeSymbol type) : Constant(type);

public sealed class ParametricConstant(IResolvedExpressionNode value) : Constant(value.Type)
{
	public IResolvedExpressionNode Value { get; } = value;
}