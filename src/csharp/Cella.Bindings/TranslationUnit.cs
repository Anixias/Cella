using System.Runtime.InteropServices;
using System.Text;

namespace Cella.Bindings;

internal sealed record ClangError(string Message, int Line, bool IsInMainFile);

internal sealed unsafe class TranslationUnit : IDisposable
{
	private const string FileName = "cella-bindings.c";
	private const uint DetailedPreprocessing = 1;
	private const uint SkipBodies = 0x40;
	private const uint ShowLocation = 1;
	private const int ErrorSeverity = 3;
	
	private readonly nint _index;
	private readonly nint _unit;
	
	public TranslationUnit(string source, IEnumerable<string> arguments)
	{
		_index = Clang.clang_createIndex(0, 0);
		var name = Marshal.StringToCoTaskMemUTF8(FileName);
		var text = Marshal.StringToCoTaskMemUTF8(source);
		var pointers = arguments.Select(Marshal.StringToCoTaskMemUTF8).ToArray();
		var file = new UnsavedFile(name, text, (uint)Encoding.UTF8.GetByteCount(source));
		int result;
		fixed (nint* first = pointers)
			result = Clang.clang_parseTranslationUnit2(_index, name, first, pointers.Length, &file, 1,
				DetailedPreprocessing | SkipBodies, out _unit);
		
		foreach (var pointer in (nint[])[name, text, ..pointers])
			Marshal.FreeCoTaskMem(pointer);
		
		if (result != 0)
			throw new BindingException("libclang couldn't parse the headers");
	}
	
	public Cursor Root => Clang.clang_getTranslationUnitCursor(_unit);
	
	public IReadOnlyList<ClangError> Errors
	{
		get
		{
			var errors = new List<ClangError>();
			for (var i = 0u; i < Clang.clang_getNumDiagnostics(_unit); i++)
			{
				var diagnostic = Clang.clang_getDiagnostic(_unit, i);
				var location = Clang.clang_getDiagnosticLocation(diagnostic);
				if (Clang.clang_getDiagnosticSeverity(diagnostic) >= ErrorSeverity)
					errors.Add(new ClangError(Clang.clang_formatDiagnostic(diagnostic, ShowLocation).ToString(),
						location.Line, location.IsInMainFile));
				
				Clang.clang_disposeDiagnostic(diagnostic);
			}
			
			return errors;
		}
	}
	
	public void Dispose()
	{
		Clang.clang_disposeTranslationUnit(_unit);
		Clang.clang_disposeIndex(_index);
	}
}