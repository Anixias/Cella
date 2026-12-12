namespace Cella.Bindings;

internal sealed class UnsupportedException(string reason) : Exception(reason);

internal sealed class TypeMapper
(
	Names names,
	BindingTarget target,
	Func<Cursor, bool> isInLibrary,
	List<Declaration> declarations,
	List<Skipped> skipped
)
{
	private sealed record RecordType(string Source, string Name, bool IsUnion, ClangType Type)
	{
		public bool IsRead { get; set; }
		public bool IsIncomplete { get; set; }
		public string? ValueProblem { get; set; }
	}
	
	private const string UnnamedType = "(unnamed";
	private const string VariableArguments = "va_list";
	private const int LargestAlignment = 16;
	private static readonly NamedType _cString = new("cstr");
	private static readonly PointerType _untypedPointer = new(null, false);
	
	private static readonly Dictionary<string, string> _sizedTypes = new()
	{
		["int8_t"] = "i8",
		["uint8_t"] = "u8",
		["int16_t"] = "i16",
		["uint16_t"] = "u16",
		["int32_t"] = "i32",
		["uint32_t"] = "u32",
		["int64_t"] = "i64",
		["uint64_t"] = "u64",
		["size_t"] = "usize",
		["uintptr_t"] = "usize",
		["ssize_t"] = "isize",
		["ptrdiff_t"] = "isize",
		["intptr_t"] = "isize"
	};
	
	private readonly Dictionary<string, string> _typedefNames = [];
	private readonly Dictionary<string, RecordType> _records = [];
	
	public void NameTypedef(Cursor cursor)
	{
		var type = Unwrap(cursor.Underlying);
		if (type.Kind is ClangTypeKind.Record or ClangTypeKind.Enum)
			_typedefNames.TryAdd(type.Declaration.Id, cursor.Name);
	}
	
	public string? GetSourceName(ClangType type)
	{
		if (_typedefNames.TryGetValue(type.Declaration.Id, out var name))
			return name;
		
		var spelling = type.Canonical.Name;
		return spelling.Contains(UnnamedType, StringComparison.Ordinal)
			? null
			: spelling[(spelling.LastIndexOf(' ') + 1)..];
	}
	
	public void ReadRecord(ClangType type) => ReadRecord(FindRecord(type));
	
	public BindingType MapParameter(ClangType type)
	{
		if (IsVariableArguments(type))
			return _untypedPointer;
		
		var unwrapped = Unwrap(type);
		return unwrapped.Kind switch
		{
			ClangTypeKind.Array or ClangTypeKind.IncompleteArray => MapPointer(unwrapped.Element),
			ClangTypeKind.Function or ClangTypeKind.FunctionWithoutPrototype => MapCallback(unwrapped),
			_ => MapValue(type)
		};
	}
	
	public BindingType? MapResult(ClangType type) =>
		Unwrap(type).Kind == ClangTypeKind.Void ? null : MapValue(type);
	
	public BindingType MapField(ClangType type, string nestedName)
	{
		var unwrapped = Unwrap(type);
		switch (unwrapped.Kind)
		{
			case ClangTypeKind.Array:
				return new ArrayType(MapField(unwrapped.Element, nestedName), unwrapped.Length);
			
			case ClangTypeKind.IncompleteArray:
				return new ArrayType(MapField(unwrapped.Element, nestedName), 0);
			
			case ClangTypeKind.Record:
				var isNested = GetSourceName(unwrapped) is null;
				return new NamedType(MapRecord(unwrapped, isNested ? nestedName : null).Name);
			
			default:
				return MapValue(type);
		}
	}
	
	private RecordType FindRecord(ClangType type, string? nestedName = null)
	{
		var declaration = type.Declaration;
		if (_records.TryGetValue(declaration.Id, out var record))
			return record;
		
		var source = nestedName ?? GetSourceName(type) ?? throw new UnsupportedException("unnamed type");
		record = new RecordType(source, nestedName ?? names.GetTypeName(source),
			declaration.Kind == CursorKind.Union, type.Canonical);
		
		_records.Add(declaration.Id, record);
		return record;
	}
	
	private void ReadRecord(RecordType record)
	{
		if (record.IsRead)
			return;
		
		record.IsRead = true;
		IReadOnlyList<Field> fields = [];
		Storage? storage = null;
		if (record.Type.Size < 0)
		{
			record.IsIncomplete = true;
		}
		else
		{
			try
			{
				fields = ReadFields(record);
				if (!HasNaturalLayout(record, fields))
					storage = CreateStorage(record, fields);
			}
			catch (UnsupportedException exception)
			{
				fields = [];
				record.IsIncomplete = true;
				skipped.Add(new Skipped($"fields of {record.Source}", exception.Message));
			}
		}
		
		declarations.Add(new RecordDeclaration(record.Source, record.Name, record.IsUnion, fields, record.Type.Size,
			storage));
	}
	
	private List<Field> ReadFields(RecordType record)
	{
		var fields = new List<Field>();
		foreach (var cursor in record.Type.Fields)
		{
			var isUnnamed = cursor.IsUnnamed || cursor.Name.Length == 0;
			if (cursor.IsBitField && isUnnamed)
				continue;
			
			var type = cursor.Type;
			var name = isUnnamed ? $"unnamed{fields.Count}" : cursor.Name;
			var mapped = MapField(type, Names.Combine(record.Name, name));
			fields.Add(new Field(Names.GetMemberName(name), mapped, cursor.BitOffset / 8, Math.Max(type.Size, 0),
				cursor.IsBitField ? ReadBitField(cursor) : null));
		}
		
		return fields;
	}
	
	private static BitField ReadBitField(Cursor cursor)
	{
		var type = Unwrap(cursor.Type);
		var isEnum = type.Kind == ClangTypeKind.Enum;
		var kind = isEnum ? type.Declaration.EnumType.Canonical.Kind : type.Kind;
		return new BitField((int)cursor.BitOffset, cursor.BitWidth, kind switch
		{
			ClangTypeKind.Bool => BitFieldKind.Bool,
			>= ClangTypeKind.CharUnsigned and <= ClangTypeKind.UnsignedLongLong => BitFieldKind.Unsigned,
			_ => BitFieldKind.Signed
		}, isEnum);
	}
	
	private static bool HasNaturalLayout(RecordType record, IReadOnlyList<Field> fields)
	{
		var cursors = record.Type.Fields;
		if (cursors.Any(static cursor => cursor.IsBitField))
			return false;
		
		var end = 0L;
		var alignment = 1L;
		foreach (var (field, cursor) in fields.Zip(cursors))
		{
			var fieldAlignment = cursor.Type.Alignment;
			var start = record.IsUnion ? 0 : Align(end, fieldAlignment);
			if (start != field.Offset)
				return false;
			
			end = Math.Max(end, start + field.Size);
			alignment = Math.Max(alignment, fieldAlignment);
		}
		
		return Align(end, alignment) == record.Type.Size && alignment == Math.Max(record.Type.Alignment, 1);
	}
	
	private Storage CreateStorage(RecordType record, IReadOnlyList<Field> fields)
	{
		var alignment = record.Type.Alignment;
		if (alignment > LargestAlignment)
			throw new UnsupportedException($"aligned to {alignment} bytes");
		
		if (!target.IsWindows)
			record.ValueProblem = FindValueProblem(record.Type);
		
		var name = fields.Any(static field => field.Name == "storage") ? "rawStorage" : "storage";
		return new Storage(name, (int)alignment * 8, record.Type.Size / alignment);
	}
	
	private static string? FindValueProblem(ClangType type)
	{
		foreach (var cursor in type.Fields)
		{
			var field = Unwrap(cursor.Type);
			while (field.Kind == ClangTypeKind.Array)
				field = Unwrap(field.Element);
			
			if (!cursor.IsBitField && cursor.BitOffset / 8 % field.Alignment != 0)
				return "packed";
			
			if (field.Kind is >= ClangTypeKind.Float and <= ClangTypeKind.LongDouble)
				return "unusual layout with floats";
			
			if (field.Kind == ClangTypeKind.Record && FindValueProblem(field) is { } problem)
				return problem;
		}
		
		return null;
	}
	
	private static long Align(long offset, long alignment) => (offset + alignment - 1) / alignment * alignment;
	
	private BindingType MapValue(ClangType type)
	{
		if (IsVariableArguments(type))
			throw new UnsupportedException($"stores a '{VariableArguments}'");
		
		if (FindSizedType(type) is { } sized)
			return sized;
		
		type = Unwrap(type);
		return type.Kind switch
		{
			ClangTypeKind.Pointer => MapPointer(type.Pointee),
			ClangTypeKind.Record => MapRecordValue(type),
			ClangTypeKind.Enum when isInLibrary(type.Declaration) && GetSourceName(type) is { } source =>
				new NamedType(names.GetTypeName(source)),
			ClangTypeKind.Enum => new NamedType("i32"),
			_ => MapScalar(type)
		};
	}
	
	private NamedType MapRecordValue(ClangType type)
	{
		var record = MapRecord(type);
		return record.ValueProblem is null
			? new NamedType(record.Name)
			: throw new UnsupportedException($"passes '{record.Source}' by value ({record.ValueProblem})");
	}
	
	private RecordType MapRecord(ClangType type, string? nestedName = null)
	{
		if (!isInLibrary(type.Declaration))
			throw new UnsupportedException($"uses '{type.Name}' from another library");
		
		var record = FindRecord(type, nestedName);
		ReadRecord(record);
		return record.IsIncomplete
			? throw new UnsupportedException($"uses '{record.Source}' by value (fields unknown)")
			: record;
	}
	
	private static NamedType MapScalar(ClangType type) => new(type.Kind switch
	{
		ClangTypeKind.Bool => "bool",
		ClangTypeKind.UnsignedChar => "u8",
		ClangTypeKind.CharSigned or ClangTypeKind.CharUnsigned or ClangTypeKind.SignedChar => "i8",
		ClangTypeKind.Float or ClangTypeKind.Double => $"f{type.Size * 8}",
		>= ClangTypeKind.UnsignedShort and <= ClangTypeKind.UnsignedLongLong => $"u{type.Size * 8}",
		>= ClangTypeKind.Short and <= ClangTypeKind.LongLong => $"i{type.Size * 8}",
		_ => throw new UnsupportedException($"uses '{type.Name}'")
	});
	
	private BindingType MapPointer(ClangType pointee)
	{
		if (IsVariableArguments(pointee))
			return _untypedPointer;
		
		if (FindSizedType(pointee) is { } sized)
			return new PointerType(sized, pointee.IsConst);
		
		var type = Unwrap(pointee);
		var isReadOnly = pointee.IsConst || type.IsConst;
		switch (type.Kind)
		{
			case ClangTypeKind.Void:
				return new PointerType(null, isReadOnly);
			
			case ClangTypeKind.CharSigned or ClangTypeKind.CharUnsigned when isReadOnly:
				return _cString;
			
			case ClangTypeKind.Function or ClangTypeKind.FunctionWithoutPrototype:
				return MapCallback(type);
			
			case ClangTypeKind.Record when !isInLibrary(type.Declaration):
				return new PointerType(null, isReadOnly);
			
			case ClangTypeKind.Record:
				var record = FindRecord(type);
				if (record.Type.Size < 0)
					ReadRecord(record);
				
				return new PointerType(new NamedType(record.Name), isReadOnly);
			
			case ClangTypeKind.Array:
				return new PointerType(new ArrayType(MapValue(type.Element), type.Length), isReadOnly);
			
			default:
				return new PointerType(MapValue(pointee), isReadOnly);
		}
	}
	
	private CallbackType MapCallback(ClangType type) => type is { IsVariadic: true, Kind: ClangTypeKind.Function }
		? throw new UnsupportedException("variadic callback")
		: new CallbackType([..type.Parameters.Select(MapParameter)], MapResult(type.Result));
	
	private static bool IsVariableArguments(ClangType type) =>
		GetTypedefs(type).Any(static name => name.Contains(VariableArguments, StringComparison.Ordinal));
	
	private static NamedType? FindSizedType(ClangType type) => GetTypedefs(type)
		.Select(static name => _sizedTypes.GetValueOrDefault(name))
		.OfType<string>()
		.Select(static name => new NamedType(name))
		.FirstOrDefault();
	
	private static IEnumerable<string> GetTypedefs(ClangType type)
	{
		while (true)
		{
			switch (type.Kind)
			{
				case ClangTypeKind.Elaborated:
					type = type.Named;
					break;
				
				case ClangTypeKind.Typedef:
					yield return type.Declaration.Name;
					type = type.Declaration.Underlying;
					break;
				
				default:
					yield break;
			}
		}
	}
	
	private static ClangType Unwrap(ClangType type) => type.Kind switch
	{
		ClangTypeKind.Elaborated => Unwrap(type.Named),
		ClangTypeKind.Typedef => Unwrap(type.Declaration.Underlying),
		_ when Enum.IsDefined(type.Kind) => type,
		_ => type.Canonical
	};
}