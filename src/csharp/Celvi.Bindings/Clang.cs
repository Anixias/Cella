using System.Reflection;
using System.Runtime.InteropServices;

namespace Celvi.Bindings;

internal static unsafe partial class Clang
{
	public const int ContinueVisit = 1;
	public const int StaticStorage = 3;
	
	private const string Library = "libclang";
	private const string PathVariable = "CELVI_LIBCLANG";
	private const int EvaluatedInteger = 1;
	private const int EvaluatedFloat = 2;
	private const int EvaluatedString = 4;
	
	private static string[] candidates = [];
	private static string? libraryFolder;
	
	public static bool IsAvailable => Load() != 0;
	
	public static void UseLibrary(string? path)
	{
		candidates = path is null ? FindCandidates() : [path];
		NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), static (name, _, _) =>
			name == Library ? Load() : 0);
	}
	
	private static nint Load()
	{
		foreach (var candidate in candidates)
		{
			if (!NativeLibrary.TryLoad(candidate, out var handle))
				continue;
			
			libraryFolder = Path.GetDirectoryName(candidate) is { Length: > 0 } folder ? folder : null;
			return handle;
		}
		
		return 0;
	}
	
	private static string[] FindCandidates()
	{
		if (Environment.GetEnvironmentVariable(PathVariable) is { Length: > 0 } configured)
			return [configured];
		
		if (!OperatingSystem.IsWindows())
			return [..FindVersionedLibraries(), "/usr/lib64/libclang.so", "/usr/lib/libclang.so", "libclang.so"];
		
		var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		return [Path.Combine(programs, "LLVM", "bin", "libclang.dll"), "libclang.dll"];
	}
	
	private static IEnumerable<string> FindVersionedLibraries() =>
		new DirectoryInfo("/usr/lib").EnumerateDirectories("llvm-*")
			.OrderByDescending(static folder =>
				int.TryParse(folder.Name["llvm-".Length..], out var version) ? version : 0)
			.ThenBy(static folder => folder.Name, StringComparer.Ordinal)
			.Select(static folder => new DirectoryInfo(Path.Combine(folder.FullName, "lib")))
			.Where(static folder => folder.Exists)
			.SelectMany(static folder => folder.EnumerateFiles("libclang-*.so.1")
				.Select(static file => file.FullName)
				.Order(StringComparer.Ordinal));
	
	public static string? FindResources()
	{
		if (libraryFolder is not { } library)
			return null;
		
		var folder = Path.Combine(library, "..", "lib", "clang");
		return Directory.Exists(folder)
			? Directory.GetDirectories(folder).Select(Path.GetFullPath).Max(StringComparer.Ordinal)
			: null;
	}
	
	public static string FindTool(string name)
	{
		var file = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
		string[] nearby = libraryFolder is { } library
			? [Path.Combine(library, file), Path.Combine(library, "..", "bin", file)]
			: [];
		
		return nearby.FirstOrDefault(File.Exists) ?? name;
	}
	
	public static int CountTokens(Cursor cursor)
	{
		var unit = clang_Cursor_getTranslationUnit(cursor);
		clang_tokenize(unit, clang_getCursorExtent(cursor), out var tokens, out var count);
		clang_disposeTokens(unit, tokens, count);
		return (int)count;
	}
	
	public static object? Evaluate(Cursor cursor)
	{
		var result = clang_Cursor_Evaluate(cursor);
		if (result == 0)
			return null;
		
		try
		{
			return clang_EvalResult_getKind(result) switch
			{
				EvaluatedInteger when clang_EvalResult_isUnsignedInt(result) != 0 =>
					(Int128)clang_EvalResult_getAsUnsigned(result),
				EvaluatedInteger => (Int128)clang_EvalResult_getAsLongLong(result),
				EvaluatedFloat => clang_EvalResult_getAsDouble(result),
				EvaluatedString => Marshal.PtrToStringUTF8(clang_EvalResult_getAsStr(result)),
				_ => null
			};
		}
		finally
		{
			clang_EvalResult_dispose(result);
		}
	}
	
	[LibraryImport(Library)]
	public static partial nint clang_createIndex(int excludeDeclarations, int displayDiagnostics);
	
	[LibraryImport(Library)]
	public static partial void clang_disposeIndex(nint index);
	
	[LibraryImport(Library)]
	public static partial int clang_parseTranslationUnit2(nint index, nint fileName, nint* arguments,
		int argumentCount, UnsavedFile* files, uint fileCount, uint options, out nint unit);
	
	[LibraryImport(Library)]
	public static partial void clang_disposeTranslationUnit(nint unit);
	
	[LibraryImport(Library)]
	public static partial Cursor clang_getTranslationUnitCursor(nint unit);
	
	[LibraryImport(Library)]
	public static partial uint clang_getNumDiagnostics(nint unit);
	
	[LibraryImport(Library)]
	public static partial nint clang_getDiagnostic(nint unit, uint index);
	
	[LibraryImport(Library)]
	public static partial int clang_getDiagnosticSeverity(nint diagnostic);
	
	[LibraryImport(Library)]
	public static partial ClangLocation clang_getDiagnosticLocation(nint diagnostic);
	
	[LibraryImport(Library)]
	public static partial ClangString clang_formatDiagnostic(nint diagnostic, uint options);
	
	[LibraryImport(Library)]
	public static partial void clang_disposeDiagnostic(nint diagnostic);
	
	[LibraryImport(Library)]
	public static partial nint clang_getCString(ClangString text);
	
	[LibraryImport(Library)]
	public static partial void clang_disposeString(ClangString text);
	
	[LibraryImport(Library)]
	public static partial void clang_getExpansionLocation(ClangLocation location, out nint file, out uint line,
		out uint column, out uint offset);
	
	[LibraryImport(Library)]
	public static partial int clang_Location_isFromMainFile(ClangLocation location);
	
	[LibraryImport(Library)]
	public static partial ClangString clang_getFileName(nint file);
	
	[LibraryImport(Library)]
	public static partial uint clang_visitChildren(Cursor parent,
		delegate* unmanaged[Cdecl]<Cursor, Cursor, nint, int> visitor, nint data);
	
	[LibraryImport(Library)]
	public static partial uint clang_Type_visitFields(ClangType type,
		delegate* unmanaged[Cdecl]<Cursor, nint, int> visitor, nint data);
	
	[LibraryImport(Library)]
	public static partial ClangString clang_getCursorSpelling(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial ClangString clang_getCursorUSR(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial ClangLocation clang_getCursorLocation(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial ClangRange clang_getCursorExtent(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial nint clang_Cursor_getTranslationUnit(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial void clang_tokenize(nint unit, ClangRange range, out nint tokens, out uint count);
	
	[LibraryImport(Library)]
	public static partial void clang_disposeTokens(nint unit, nint tokens, uint count);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getCursorType(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getTypedefDeclUnderlyingType(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial uint clang_Cursor_isAnonymous(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial uint clang_isCursorDefinition(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial uint clang_Cursor_isMacroFunctionLike(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial uint clang_Cursor_isBitField(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial long clang_Cursor_getOffsetOfField(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial int clang_getFieldDeclBitWidth(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getEnumDeclIntegerType(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial long clang_getEnumConstantDeclValue(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial uint clang_Cursor_isFunctionInlined(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial int clang_Cursor_getStorageClass(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial Cursor clang_Cursor_getArgument(Cursor cursor, uint index);
	
	[LibraryImport(Library)]
	public static partial ClangString clang_getTypeSpelling(ClangType type);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getCanonicalType(ClangType type);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getPointeeType(ClangType type);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_Type_getNamedType(ClangType type);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getArrayElementType(ClangType type);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getResultType(ClangType type);
	
	[LibraryImport(Library)]
	public static partial Cursor clang_getTypeDeclaration(ClangType type);
	
	[LibraryImport(Library)]
	public static partial long clang_getArraySize(ClangType type);
	
	[LibraryImport(Library)]
	public static partial long clang_Type_getSizeOf(ClangType type);
	
	[LibraryImport(Library)]
	public static partial long clang_Type_getAlignOf(ClangType type);
	
	[LibraryImport(Library)]
	public static partial uint clang_isConstQualifiedType(ClangType type);
	
	[LibraryImport(Library)]
	public static partial uint clang_isFunctionTypeVariadic(ClangType type);
	
	[LibraryImport(Library)]
	public static partial int clang_getNumArgTypes(ClangType type);
	
	[LibraryImport(Library)]
	public static partial ClangType clang_getArgType(ClangType type, uint index);
	
	[LibraryImport(Library)]
	public static partial nint clang_Cursor_Evaluate(Cursor cursor);
	
	[LibraryImport(Library)]
	public static partial int clang_EvalResult_getKind(nint result);
	
	[LibraryImport(Library)]
	public static partial uint clang_EvalResult_isUnsignedInt(nint result);
	
	[LibraryImport(Library)]
	public static partial ulong clang_EvalResult_getAsUnsigned(nint result);
	
	[LibraryImport(Library)]
	public static partial long clang_EvalResult_getAsLongLong(nint result);
	
	[LibraryImport(Library)]
	public static partial double clang_EvalResult_getAsDouble(nint result);
	
	[LibraryImport(Library)]
	public static partial nint clang_EvalResult_getAsStr(nint result);
	
	[LibraryImport(Library)]
	public static partial void clang_EvalResult_dispose(nint result);
}