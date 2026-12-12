namespace Cella.Bindings;

internal static class StorageWriter
{
	private sealed record Part(long Index, int Start, int Width, int ValueStart);
	
	public static string Write(Storage storage, IReadOnlyList<Field> fields)
	{
		var properties = fields.Select(field => WriteProperty(storage, field)).Select(Variants.Indent);
		return $"\t{storage.Name}: array[u{storage.UnitBits}, {storage.Count}]\n\n{string.Join('\n', properties)}";
	}
	
	private static string WriteProperty(Storage storage, Field field)
	{
		var accessors = field.Bits is { } bits
			? WriteBitAccessors(storage, field.Type.Write(), bits)
			: WriteByteAccessors(storage, field);
		
		return $"{field.Name}: prop {field.Type.Write()}\n{{\n{Variants.Indent(accessors)}}}\n";
	}
	
	private static string WriteByteAccessors(Storage storage, Field field)
	{
		var bytes = $"array[u8, {field.Size}]";
		var start = $"@self.{storage.Name}[0]";
		return $$"""
		         get(self)
		         {
		         	var value: {{field.Type.Write()}} = undef
		         	*ptr[{{bytes}}](@value) = *imm[{{bytes}}](imm[u8]({{start}}) + {{field.Offset}})
		         	ret value
		         }
		         
		         set(mut self, value)
		         {
		         	*ptr[{{bytes}}](ptr[u8]({{start}}) + {{field.Offset}}) = *imm[{{bytes}}](@value)
		         }
		         
		         """.ReplaceLineEndings("\n");
	}
	
	private static string WriteBitAccessors(Storage storage, string type, BitField bits)
	{
		var parts = FindParts(storage.UnitBits, bits).ToArray();
		var reads = parts.Select(part =>
		{
			var value = ShiftRight($"u128(self.{storage.Name}[{part.Index}])", part.Start);
			return ShiftLeft($"({value} & {Mask(part.Width)})", part.ValueStart);
		}).ToArray();
		
		var raw = reads is [var read] ? read : $"({string.Join(" | ", reads)})";
		
		var writes = parts.Select(part =>
		{
			var unit = $"self.{storage.Name}[{part.Index}]";
			var kept = Hex(GetMask(storage.UnitBits) & ~(GetMask(part.Width) << part.Start));
			var written = ShiftLeft($"({ShiftRight("bits", part.ValueStart)} & {Mask(part.Width)})", part.Start);
			return $"\t{unit} = ({unit} & {kept}) | u{storage.UnitBits}({written})\n";
		});
		
		return $"get(self) => {Decode(raw, type, bits)}\n\n" +
		       $"set(mut self, value)\n{{\n\tval bits = {Encode(bits)}\n{string.Concat(writes)}}}\n";
	}
	
	private static IEnumerable<Part> FindParts(int unitBits, BitField bits)
	{
		var end = bits.Offset + bits.Width;
		for (var index = bits.Offset / unitBits; index * unitBits < end; index++)
		{
			var start = Math.Max(bits.Offset, index * unitBits);
			var width = Math.Min(end, (index + 1) * unitBits) - start;
			yield return new Part(index, start - index * unitBits, width, start - bits.Offset);
		}
	}
	
	private static string Decode(string raw, string type, BitField bits)
	{
		if (bits.Kind == BitFieldKind.Bool)
			return $"{raw} != 0";
		
		var sign = Hex(UInt128.One << (bits.Width - 1));
		var number = bits.Kind == BitFieldKind.Signed ? $"i128({raw} ^ {sign}) - {sign}" : raw;
		return bits.IsEnum ? $"{type}(i32({number}))" : $"{type}({number})";
	}
	
	private static string Encode(BitField bits)
	{
		var number = bits.IsEnum ? "i32(value)" : "value";
		return bits.Kind == BitFieldKind.Signed || bits.IsEnum
			? $"u128(i128({number}) & {Mask(bits.Width)})"
			: $"u128({number}) & {Mask(bits.Width)}";
	}
	
	private static string ShiftLeft(string value, int count) => count == 0 ? value : $"({value} << {count})";
	
	private static string ShiftRight(string value, int count) => count == 0 ? value : $"({value} >> {count})";
	
	private static UInt128 GetMask(int width) => width == 128 ? UInt128.MaxValue : (UInt128.One << width) - 1;
	
	private static string Mask(int width) => Hex(GetMask(width));
	
	private static string Hex(UInt128 value) => $"0x{value:X}";
}