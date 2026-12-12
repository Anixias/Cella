using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Cella.Bindings;

internal enum CursorKind
{
	Struct = 2,
	Union = 3,
	Enum = 5,
	EnumConstant = 7,
	Function = 8,
	Variable = 9,
	Typedef = 20,
	Macro = 501
}

internal enum ClangTypeKind
{
	Void = 2,
	Bool = 3,
	CharUnsigned = 4,
	UnsignedChar = 5,
	UnsignedShort = 8,
	UnsignedInt = 9,
	UnsignedLong = 10,
	UnsignedLongLong = 11,
	CharSigned = 13,
	SignedChar = 14,
	Short = 16,
	Int = 17,
	Long = 18,
	LongLong = 19,
	Float = 21,
	Double = 22,
	LongDouble = 23,
	Pointer = 101,
	Record = 105,
	Enum = 106,
	Typedef = 107,
	FunctionWithoutPrototype = 110,
	Function = 111,
	Array = 112,
	IncompleteArray = 114,
	Elaborated = 119
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ClangString
{
	private readonly nint _data;
	private readonly uint _flags;
	
	public override string ToString()
	{
		var text = Marshal.PtrToStringUTF8(Clang.clang_getCString(this)) ?? "";
		Clang.clang_disposeString(this);
		return text;
	}
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ClangRange
{
	private readonly nint _first;
	private readonly nint _second;
	private readonly uint _begin;
	private readonly uint _end;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ClangLocation
{
	private readonly nint _first;
	private readonly nint _second;
	private readonly uint _offset;
	
	public string? File
	{
		get
		{
			Clang.clang_getExpansionLocation(this, out var file, out _, out _, out _);
			return file == 0 ? null : Clang.clang_getFileName(file).ToString();
		}
	}
	
	public int Line
	{
		get
		{
			Clang.clang_getExpansionLocation(this, out _, out var line, out _, out _);
			return (int)line;
		}
	}
	
	public bool IsInMainFile => Clang.clang_Location_isFromMainFile(this) != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct Cursor
{
	private readonly int _kind;
	private readonly int _data;
	private readonly nint _first;
	private readonly nint _second;
	private readonly nint _third;
	
	public CursorKind Kind => (CursorKind)_kind;
	public string Name => Clang.clang_getCursorSpelling(this).ToString();
	public string Id => Clang.clang_getCursorUSR(this).ToString();
	public ClangType Type => Clang.clang_getCursorType(this);
	public ClangType Underlying => Clang.clang_getTypedefDeclUnderlyingType(this);
	public ClangLocation Location => Clang.clang_getCursorLocation(this);
	public bool IsUnnamed => Clang.clang_Cursor_isAnonymous(this) != 0;
	public bool IsDefinition => Clang.clang_isCursorDefinition(this) != 0;
	public bool IsFunctionMacro => Clang.clang_Cursor_isMacroFunctionLike(this) != 0;
	public bool HasMacroBody => Clang.CountTokens(this) > 1;
	public bool IsBitField => Clang.clang_Cursor_isBitField(this) != 0;
	public long BitOffset => Clang.clang_Cursor_getOffsetOfField(this);
	public int BitWidth => Clang.clang_getFieldDeclBitWidth(this);
	public ClangType EnumType => Clang.clang_getEnumDeclIntegerType(this);
	public long EnumValue => Clang.clang_getEnumConstantDeclValue(this);
	public bool IsInline => Clang.clang_Cursor_isFunctionInlined(this) != 0;
	public bool IsStatic => Clang.clang_Cursor_getStorageClass(this) == Clang.StaticStorage;
	
	public IReadOnlyList<Cursor> Children
	{
		get
		{
			var children = new List<Cursor>();
			var handle = GCHandle.Alloc(children);
			Clang.clang_visitChildren(this, &AddChild, GCHandle.ToIntPtr(handle));
			handle.Free();
			return children;
		}
	}
	
	public string GetParameterName(int index) => Clang.clang_Cursor_getArgument(this, (uint)index).Name;
	
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static int AddChild(Cursor cursor, Cursor parent, nint children)
	{
		((List<Cursor>)GCHandle.FromIntPtr(children).Target!).Add(cursor);
		return Clang.ContinueVisit;
	}
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct ClangType
{
	private readonly int _kind;
	private readonly nint _first;
	private readonly nint _second;
	
	public ClangTypeKind Kind => (ClangTypeKind)_kind;
	public string Name => Clang.clang_getTypeSpelling(this).ToString();
	public ClangType Canonical => Clang.clang_getCanonicalType(this);
	public ClangType Pointee => Clang.clang_getPointeeType(this);
	public ClangType Named => Clang.clang_Type_getNamedType(this);
	public ClangType Element => Clang.clang_getArrayElementType(this);
	public ClangType Result => Clang.clang_getResultType(this);
	public Cursor Declaration => Clang.clang_getTypeDeclaration(this);
	public long Length => Clang.clang_getArraySize(this);
	public long Size => Clang.clang_Type_getSizeOf(this);
	public long Alignment => Clang.clang_Type_getAlignOf(this);
	public bool IsConst => Clang.clang_isConstQualifiedType(this) != 0;
	public bool IsVariadic => Clang.clang_isFunctionTypeVariadic(this) != 0;
	
	public IReadOnlyList<ClangType> Parameters
	{
		get
		{
			var parameters = new List<ClangType>();
			for (var i = 0; i < Clang.clang_getNumArgTypes(this); i++)
				parameters.Add(Clang.clang_getArgType(this, (uint)i));
			
			return parameters;
		}
	}
	
	public IReadOnlyList<Cursor> Fields
	{
		get
		{
			var fields = new List<Cursor>();
			var handle = GCHandle.Alloc(fields);
			Clang.clang_Type_visitFields(this, &AddField, GCHandle.ToIntPtr(handle));
			handle.Free();
			return fields;
		}
	}
	
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static int AddField(Cursor cursor, nint fields)
	{
		((List<Cursor>)GCHandle.FromIntPtr(fields).Target!).Add(cursor);
		return Clang.ContinueVisit;
	}
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct UnsavedFile(nint name, nint contents, uint length)
{
	private readonly nint _name = name;
	private readonly nint _contents = contents;
	private readonly uint _length = length;
}