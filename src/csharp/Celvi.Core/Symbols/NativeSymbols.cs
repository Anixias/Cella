using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Text;

namespace Celvi.Core.Symbols;

public enum PrimitiveTypeKind
{
	Void,
	Int8,
	Int16,
	Int32,
	Int64,
	Int128,
	IntSize,
	UInt8,
	UInt16,
	UInt32,
	UInt64,
	UInt128,
	UIntSize,
	Float32,
	Float64,
	Char,
	Bool,
	Str,
	CStr,
	Pointer,
	Array,
}

public static class NativeSymbols
{
	public static InvalidType Invalid => InvalidType.Instance;
	public static UntypedIntegerType UntypedInteger => UntypedIntegerType.Instance;
	public static UntypedIntegerType UntypedUnsignedInteger => UntypedIntegerType.Unsigned;
	public static UntypedFloatType UntypedFloat => UntypedFloatType.Instance;
	public static UntypedNullType UntypedNull => UntypedNullType.Instance;
	public static UntypedStringType UntypedString => UntypedStringType.Instance;
	public static NeverType Never => NeverType.Instance;
	public static PointerType VoidPtr => PointerType.VoidPtr;
	public static PointerType ReadOnlyVoidPtr => PointerType.ReadOnlyVoidPtr;
	public static PrimitiveType Void { get; } = new("void", PrimitiveTypeKind.Void);
	public static IntegerType Int8 { get; } = new("i8", PrimitiveTypeKind.Int8, true);
	public static IntegerType Int16 { get; } = new("i16", PrimitiveTypeKind.Int16, true);
	public static IntegerType Int32 { get; } = new("i32", PrimitiveTypeKind.Int32, true);
	public static IntegerType Int64 { get; } = new("i64", PrimitiveTypeKind.Int64, true);
	public static IntegerType Int128 { get; } = new("i128", PrimitiveTypeKind.Int128, true);
	public static IntegerType IntSize { get; } = new("isize", PrimitiveTypeKind.IntSize, true);
	public static IntegerType UInt8 { get; } = new("u8", PrimitiveTypeKind.UInt8, false);
	public static IntegerType UInt16 { get; } = new("u16", PrimitiveTypeKind.UInt16, false);
	public static IntegerType UInt32 { get; } = new("u32", PrimitiveTypeKind.UInt32, false);
	public static IntegerType UInt64 { get; } = new("u64", PrimitiveTypeKind.UInt64, false);
	public static IntegerType UInt128 { get; } = new("u128", PrimitiveTypeKind.UInt128, false);
	public static IntegerType UIntSize { get; } = new("usize", PrimitiveTypeKind.UIntSize, false);
	public static FloatType Float32 { get; } = new("f32", PrimitiveTypeKind.Float32);
	public static FloatType Float64 { get; } = new("f64", PrimitiveTypeKind.Float64);
	public static CharType Char { get; } = new();
	public static PrimitiveType Bool { get; } = new("bool", PrimitiveTypeKind.Bool);
	public static StringType Str { get; } = new("str", PrimitiveTypeKind.Str);
	public static StringType CStr { get; } = new("cstr", PrimitiveTypeKind.CStr);
	
	public static ImmutableArray<TypeSymbol> PrimitiveTypes { get; } =
	[
		Int8, Int16, Int32, Int64, Int128, IntSize,
		UInt8, UInt16, UInt32, UInt64, UInt128, UIntSize,
		Float32, Float64,
		Char, Bool, Str, CStr, VoidPtr, ReadOnlyVoidPtr
	];
	
	private static readonly ImmutableDictionary<string, TypeSymbol> _primitiveTypes =
		PrimitiveTypes.ToImmutableDictionary(static s => s.Name);
	
	public static ImmutableArray<IntegerType> PureIntegerTypes { get; } =
	[
		Int8,
		UInt8,
		Int16,
		UInt16,
		Int32,
		UInt32,
		Int64,
		UInt64,
		Int128,
		UInt128,
		IntSize,
		UIntSize
	];
	
	public static ImmutableArray<FloatType> FloatTypes { get; } =
	[
		Float32,
		Float64
	];
	
	public static BuiltinGenericSymbol GenericArray { get; } = new("array", BuiltinGenericKind.Array,
	[
		new("T", []),
		new("length", []) { IsValue = true, ValueType = UIntSize }
	]);
	
	public static BuiltinGenericSymbol GenericPointer { get; } =
		new("ptr", BuiltinGenericKind.Pointer, [new("T", [])]);
	
	public static BuiltinGenericSymbol GenericReadOnlyPointer { get; } =
		new("imm", BuiltinGenericKind.ReadOnlyPointer, [new("T", [])]);
	
	public static BuiltinGenericSymbol GenericFStr { get; } = new("fstr", BuiltinGenericKind.FStr,
		[new("K", [new Token(TokenType.KeywordTrait, SourceLocation.None)])]);
	
	private static readonly ImmutableArray<BuiltinGenericSymbol> _genericTypes =
		[GenericArray, GenericPointer, GenericReadOnlyPointer, GenericFStr];
	
	private static readonly ImmutableDictionary<string, BuiltinGenericSymbol> _generics =
		_genericTypes.ToImmutableDictionary(static s => s.Name);
	
	public static Symbol? Resolve(string name) => _primitiveTypes.GetValueOrDefault(name);
	
	public static BuiltinGenericSymbol? FindGeneric(string name) => _generics.GetValueOrDefault(name);
	
	public static IEnumerable<string> GenericNames => _genericTypes.Select(static s => s.Name);
	
	public const string SelfName = "Self";
	
	public static IEnumerable<string> BuiltInNames =>
		_primitiveTypes.Keys.Concat(GenericNames).Append(SelfName).Append(Never.Name);
	
	public static bool IsBuiltInName(string name) =>
		IsBuiltInTypeName(name) || name == SelfName || name == Never.Name;
	
	public static bool IsBuiltInTypeName(string name) =>
		_primitiveTypes.ContainsKey(name) || _generics.ContainsKey(name);
}

public enum BuiltinGenericKind
{
	Array,
	Pointer,
	ReadOnlyPointer,
	FStr
}

public sealed class BuiltinGenericSymbol
(
	string name,
	BuiltinGenericKind kind,
	ImmutableArray<TypeParameterSymbol> typeParameters
) : Symbol(name)
{
	public BuiltinGenericKind Kind { get; } = kind;
	public ImmutableArray<TypeParameterSymbol> TypeParameters { get; } = typeParameters;
}

public readonly record struct StrValue(ulong Length, byte[] Bytes);
public interface ISize;

public static class StorageSize
{
	public static PointerSize Ptr => default;
	public static ConstSize Const(int bytes) => new(bytes);
	public static SumSize Sum(params IEnumerable<ISize> sizes) => new(sizes);
	public static MaxSize Max(params IEnumerable<ISize> sizes) => new(sizes);
	public static ProductSize Product(ISize size, BigInteger count) => new(size, count);
	
	extension(ISize size)
	{
		public BigInteger CountBits(uint pointerSize) => size switch
		{
			ConstSize s => s.Value * 8,
			PointerSize => pointerSize,
			SumSize s => CountSumBits(s.Sizes, pointerSize),
			MaxSize s => Align(s.Sizes.Max(s => s.CountBits(pointerSize)), CountMaxAlignmentBits(s.Sizes, pointerSize)),
			ProductSize s => s.Count * s.Size.CountBits(pointerSize),
			_ => BigInteger.Zero
		};
		
		public uint CountAlignmentBits(uint pointerSize) => size switch
		{
			ConstSize { Value: > 0 } s => (uint)s.Value * 8,
			PointerSize => pointerSize,
			SumSize s => CountMaxAlignmentBits(s.Sizes, pointerSize),
			MaxSize s => CountMaxAlignmentBits(s.Sizes, pointerSize),
			ProductSize s => s.Size.CountAlignmentBits(pointerSize),
			_ => 8u
		};
	}
	
	private static BigInteger CountSumBits(ImmutableArray<ISize> sizes, uint pointerSize)
	{
		var offset = BigInteger.Zero;
		foreach (var size in sizes)
			offset = Align(offset, size.CountAlignmentBits(pointerSize)) + size.CountBits(pointerSize);
		
		return Align(offset, CountMaxAlignmentBits(sizes, pointerSize));
	}
	
	private static uint CountMaxAlignmentBits(ImmutableArray<ISize> sizes, uint pointerSize) =>
		sizes.Aggregate(8u, (alignment, size) => Math.Max(alignment, size.CountAlignmentBits(pointerSize)));
	
	private static BigInteger Align(BigInteger bits, uint alignment) => (bits + alignment - 1) / alignment * alignment;
}

public readonly record struct ConstSize(int Value) : ISize;
public readonly record struct PointerSize : ISize;
public readonly record struct ProductSize(ISize Size, BigInteger Count) : ISize;

public readonly record struct SumSize : ISize
{
	public ImmutableArray<ISize> Sizes { get; init; }
	public SumSize(IEnumerable<ISize> sizes) => Sizes = sizes.ToImmutableArray();
}

public readonly record struct MaxSize : ISize
{
	public ImmutableArray<ISize> Sizes { get; init; }
	public MaxSize(IEnumerable<ISize> sizes) => Sizes = sizes.ToImmutableArray();
}