using Celvi.Core.Collections;
using Celvi.Core.Symbols;

namespace Celvi.Core.Binding.Conversions;

public sealed class ConversionTable
{
	private readonly Dictionary<(TypeSymbol From, TypeSymbol To), Conversion> _conversions = [];
	
	public Action<TypeSymbol>? Completer { get; set; }
	public Func<TypeSymbol, TypeSymbol>? RemoveNarrowing { get; set; }
	
	internal void Save(StateSnapshot snapshot)
	{
		snapshot.Save(_conversions);
		snapshot.SaveValue(() => Completer, value => Completer = value);
		snapshot.SaveValue(() => RemoveNarrowing, value => RemoveNarrowing = value);
	}
	
	public void Add(Conversion conversion) => _conversions[(conversion.From, conversion.To)] = conversion;
	
	public Conversion? FindImplicit(TypeSymbol from, TypeSymbol to)
	{
		Complete(from, to);
		return _conversions.TryGetValue((from, to), out var conversion)
			? conversion.Kind == ConversionKind.Implicit ? conversion : null
			: FindNarrowedConversion(from, to) ?? FindFunctionConversion(from, to);
	}
	
	private Conversion? FindNarrowedConversion(TypeSymbol from, TypeSymbol to)
	{
		if (from == to || RemoveNarrowing is not { } remove || remove(from) != remove(to))
			return null;
		
		var conversion = new FreeConversion(from, to, ConversionKind.Implicit);
		Add(conversion);
		return conversion;
	}
	
	public Conversion? FindExplicit(TypeSymbol from, TypeSymbol to)
	{
		Complete(from, to);
		return from == to
			? ConstructsItself(from) ? new IdentityConversion(from) : null
			: _conversions.GetValueOrDefault((from, to)) ?? FindFunctionConversion(from, to) ??
			FindPointerConversion(from, to);
	}
	
	private void Complete(TypeSymbol from, TypeSymbol to)
	{
		Completer?.Invoke(from);
		Completer?.Invoke(to);
	}
	
	public static bool ConstructsItself(TypeSymbol type) =>
		type is IntegerStorageType or FloatType or StringType or PointerType or ArrayType || type == NativeSymbols.Bool;
	
	private Conversion? FindPointerConversion(TypeSymbol from, TypeSymbol to)
	{
		if (!IsThinTypedPointer(from) || !IsThinTypedPointer(to))
			return null;
		
		var conversion = new NativeConversion(from, to, ConversionKind.Explicit, 0);
		Add(conversion);
		return conversion;
	}
	
	private static bool IsThinTypedPointer(TypeSymbol type) =>
		type is PointerType { BaseType: not DynType } && type != PointerType.VoidPtr;
	
	private Conversion? FindFunctionConversion(TypeSymbol from, TypeSymbol to)
	{
		if (from is not FunctionType source || to is not FunctionType { Lambda: null } target || source == target)
			return null;
		
		Conversion? conversion = FunctionType.CanStandIn(source, target)
			? FindStandIn(source, target)
			: source.IsExternal && !target.IsExternal && FunctionType.SignatureStandsIn(source, target)
				? new ExternalFunctionConversion(source, target)
				: null;
		
		if (conversion is not null)
			Add(conversion);
		
		return conversion;
	}
	
	private static Conversion FindStandIn(FunctionType source, FunctionType target) =>
		FunctionType.DiscardsResult(source, target)
			? new DiscardConversion(source, target)
			: new FreeConversion(source, target, ConversionKind.Implicit);
	
	public static ConversionTable CreateNative()
	{
		var table = new ConversionTable();
		
		// Create types sorted by size (ascending)
		var intTypes = new (IntegerType S, IntegerType U)[]
		{
			(NativeSymbols.Int8, NativeSymbols.UInt8),
			(NativeSymbols.Int16, NativeSymbols.UInt16),
			(NativeSymbols.Int32, NativeSymbols.UInt32),
			(NativeSymbols.Int64, NativeSymbols.UInt64),
			(NativeSymbols.Int128, NativeSymbols.UInt128)
		};
		
		// Integer widening
		for (var i = 0; i < intTypes.Length - 1; i++)
		{
			for (var j = i + 1; j < intTypes.Length; j++)
			{
				var distance = j - i;
				table.Add(new IntegerConversion(intTypes[i].S, intTypes[j].S, ConversionKind.Implicit, 1)
				{
					Distance = distance
				});
				
				table.Add(new IntegerConversion(intTypes[i].U, intTypes[j].U, ConversionKind.Implicit, 1)
				{
					Distance = distance
				});
				
				table.Add(new IntegerConversion(intTypes[i].S, intTypes[j].U, ConversionKind.Explicit, 1));
				table.Add(new IntegerConversion(intTypes[i].U, intTypes[j].S, ConversionKind.Implicit, 1)
				{
					Distance = distance
				});
			}
		}
		
		// Integer narrowing
		for (var i = intTypes.Length - 1; i > 0; i--)
		{
			for (var j = 0; j < i; j++)
			{
				// Always explicit and costs more than widening
				table.Add(new IntegerConversion(intTypes[i].S, intTypes[j].S, ConversionKind.Explicit, 2));
				table.Add(new IntegerConversion(intTypes[i].U, intTypes[j].U, ConversionKind.Explicit, 2));
				table.Add(new IntegerConversion(intTypes[i].S, intTypes[j].U, ConversionKind.Explicit, 2));
				table.Add(new IntegerConversion(intTypes[i].U, intTypes[j].S, ConversionKind.Explicit, 2));
			}
		}
		
		// Integer sign changing
		for (var i = 0; i < intTypes.Length; i++)
		{
			// Sign change
			// Always explicit, no cost due to no runtime overhead
			table.Add(new IntegerConversion(intTypes[i].S, intTypes[i].U, ConversionKind.Explicit, 0));
			table.Add(new IntegerConversion(intTypes[i].U, intTypes[i].S, ConversionKind.Explicit, 0));
			
			// Any integer type -> char
			table.Add(new IntegerConversion(intTypes[i].U, NativeSymbols.Char, ConversionKind.Explicit, 1));
			table.Add(new IntegerConversion(intTypes[i].S, NativeSymbols.Char, ConversionKind.Explicit, 1));
		}
		
		// Integer native size conversions
		var sizeTypes = new (IntegerType Size, IntegerType Narrowest, IntegerType Widest)[]
		{
			(NativeSymbols.IntSize, NativeSymbols.Int32, NativeSymbols.Int64),
			(NativeSymbols.UIntSize, NativeSymbols.UInt32, NativeSymbols.UInt64)
		};
		
		foreach (var (size, narrowest, widest) in sizeTypes)
		{
			foreach (var type in intTypes.SelectMany(static pair => new[] { pair.S, pair.U }))
			{
				table.Add(IsLossless(type, narrowest)
					? new IntegerConversion(type, size, ConversionKind.Implicit, type.IsSigned == size.IsSigned ? 1 : 2)
					: new IntegerConversion(type, size, ConversionKind.Explicit, 1));
				
				table.Add(IsLossless(widest, type)
					? new IntegerConversion(size, type, ConversionKind.Implicit, 5)
					: new IntegerConversion(size, type, ConversionKind.Explicit, 1));
			}
		}
		
		table.Add(new IntegerConversion(NativeSymbols.IntSize, NativeSymbols.UIntSize, ConversionKind.Explicit, 0));
		table.Add(new IntegerConversion(NativeSymbols.UIntSize, NativeSymbols.IntSize, ConversionKind.Explicit, 0));
		
		// char -> Any integer type
		// Explicit if dest smaller than char (u32) or isize
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.Int8, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.UInt8, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.Int16, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.UInt16, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.Int32, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.UInt32, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.Int64, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.UInt64, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.Int128, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.UInt128, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.IntSize, ConversionKind.Explicit, 1));
		table.Add(new IntegerConversion(NativeSymbols.Char, NativeSymbols.UIntSize, ConversionKind.Explicit, 1));
		
		foreach (var type in NativeSymbols.PureIntegerTypes)
			table.Add(new NativeConversion(NativeSymbols.Bool, type, ConversionKind.Explicit, 1));
		
		table.Add(new FloatConversion(NativeSymbols.Float32, NativeSymbols.Float64, ConversionKind.Implicit, 1));
		table.Add(new FloatConversion(NativeSymbols.Float64, NativeSymbols.Float32, ConversionKind.Explicit, 2));
		
		var floatPrecisions = new (FloatType Type, int SignificandBits)[]
		{
			(NativeSymbols.Float32, 24),
			(NativeSymbols.Float64, 53)
		};
		
		foreach (var (floatType, significandBits) in floatPrecisions)
		{
			var distance = floatType == NativeSymbols.Float32 ? 0 : 1;
			for (var i = 0; i < intTypes.Length; i++)
			{
				AddFloatConversions(intTypes[i].S, floatType, (8 << i) - 1 <= significandBits, distance);
				AddFloatConversions(intTypes[i].U, floatType, 8 << i <= significandBits, distance);
			}
			
			AddFloatConversions(NativeSymbols.IntSize, floatType, false, distance);
			AddFloatConversions(NativeSymbols.UIntSize, floatType, false, distance);
		}
		
		// cstr <-> ptr
		table.Add(new FreeConversion(NativeSymbols.CStr, NativeSymbols.VoidPtr, ConversionKind.Explicit));
		table.Add(new FreeConversion(NativeSymbols.VoidPtr, NativeSymbols.CStr, ConversionKind.Explicit));
		table.Add(new FreeConversion(NativeSymbols.CStr, PointerType.ReadOnlyVoidPtr, ConversionKind.Implicit));
		table.Add(new FreeConversion(PointerType.ReadOnlyVoidPtr, NativeSymbols.CStr, ConversionKind.Explicit));
		
		return table;
		
		bool IsLossless(IntegerType from, IntegerType to) => from == to || table.FindImplicit(from, to) is not null;
		
		void AddFloatConversions(IntegerType integer, FloatType floating, bool isExact, int distance)
		{
			var kind = isExact ? ConversionKind.Implicit : ConversionKind.Explicit;
			table.Add(new FloatConversion(integer, floating, kind, 2) { Distance = distance });
			table.Add(new FloatConversion(floating, integer, ConversionKind.Explicit, 2));
		}
	}
}