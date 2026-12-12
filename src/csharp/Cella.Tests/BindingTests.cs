using System.Diagnostics;
using Cella.Bindings;
using Xunit;

namespace Cella.Tests;

public sealed class BindingTests : IDisposable
{
	private static readonly string _caseDirectory =
		Path.Combine(GoldenTests.GetSourceDirectory(), "Cases", "run", "generated_bindings");
	
	private readonly string _directory = TestDirectory.Create("bindings");
	
	static BindingTests() => Clang.UseLibrary(null);
	
	public void Dispose() => Directory.Delete(_directory, true);
	
	private static CancellationToken Token => TestContext.Current.CancellationToken;
	
	private static IReadOnlyList<LibraryBindings> Read(LibraryConfig config, string include)
	{
		if (!Clang.IsAvailable)
			Assert.Skip("Reading C headers needs libclang");
		
		return HeaderReader.Read(config, [include]);
	}
	
	private LibraryConfig Configure(string settings)
	{
		var path = Path.Combine(_directory, "library.toml");
		File.WriteAllText(path, settings);
		return LibraryConfig.Load(path);
	}
	
	private string ReportFor(string header, string settings = "")
	{
		File.WriteAllText(Path.Combine(_directory, "library.h"), header);
		var config = Configure($"Module = \"library\"\nHeaders = [\"library.h\"]\nPrefixes = [\"LIB_\"]\n{settings}");
		return Assert.Throws<BindingException>(() => Read(config, _directory)).Message;
	}
	
	[Fact]
	public void MatchesCheckedInBindings()
	{
		var config = LibraryConfig.Load(Path.Combine(_caseDirectory, "shapes.toml"));
		var bindings = Read(config, _caseDirectory);
		Assert.Equal(File.ReadAllText(Path.Combine(_caseDirectory, "shapes.ce")).ReplaceLineEndings("\n"),
			BindingWriter.Write(config, bindings));
		
		Assert.Equal(File.ReadAllText(Path.Combine(_caseDirectory, "shapes-wrappers.c")).ReplaceLineEndings("\n"),
			WrapperLibrary.WriteSource(config, bindings));
	}
	
	[Fact]
	public void StandInHeadersMatchTheRealOnes()
	{
		File.WriteAllText(Path.Combine(_directory, "library.h"), """
		                                                         #include <assert.h>
		                                                         #include <ctype.h>
		                                                         #include <errno.h>
		                                                         #include <inttypes.h>
		                                                         #include <malloc.h>
		                                                         #include <math.h>
		                                                         #include <memory.h>
		                                                         #include <setjmp.h>
		                                                         #include <signal.h>
		                                                         #include <stdarg.h>
		                                                         #include <stdbool.h>
		                                                         #include <stdio.h>
		                                                         #include <stdlib.h>
		                                                         #include <string.h>
		                                                         #include <sys/types.h>
		                                                         #include <time.h>
		                                                         #include <wchar.h>
		                                                         #include <wctype.h>
		                                                         #ifdef _WIN32
		                                                         #include <process.h>
		                                                         #include <sal.h>
		                                                         #include <winapifamily.h>
		                                                         #define LIB_IS_DESKTOP WINAPI_FAMILY_PARTITION(WINAPI_PARTITION_DESKTOP)
		                                                         #define LIB_IS_APP WINAPI_FAMILY_PARTITION(WINAPI_PARTITION_APP)
		                                                         #define LIB_FAMILY WINAPI_FAMILY
		                                                         #define LIB_THREAD_SIZE sizeof(_beginthreadex(0, 0, 0, 0, 0, 0))
		                                                         int LIB_Write(_In_reads_(count) const char *text, _In_range_(0, 9) int count, _Out_opt_ int *written);
		                                                         #else
		                                                         #include <alloca.h>
		                                                         #include <endian.h>
		                                                         #include <strings.h>
		                                                         ssize_t LIB_Read(pid_t process);
		                                                         #define LIB_LITTLE_ENDIAN (__BYTE_ORDER == __LITTLE_ENDIAN)
		                                                         #endif
		                                                         typedef struct LIB_Entry
		                                                         {
		                                                         	time_t modified;
		                                                         	clock_t used;
		                                                         	off_t start;
		                                                         	dev_t device;
		                                                         	ino_t node;
		                                                         	wchar_t letter;
		                                                         	wint_t next;
		                                                         	wctype_t category;
		                                                         	size_t size;
		                                                         	ptrdiff_t offset;
		                                                         	intmax_t largest;
		                                                         	FILE *file;
		                                                         	struct tm *date;
		                                                         	struct timespec *elapsed;
		                                                         } LIB_Entry;
		                                                         #define LIB_DATE_SIZE sizeof(struct tm)
		                                                         #define LIB_ELAPSED_SIZE sizeof(struct timespec)
		                                                         #define LIB_JUMP_SIZE sizeof(jmp_buf)
		                                                         """);
		
		var config = Configure("Module = \"library\"\nHeaders = [\"library.h\"]\nPrefixes = [\"LIB_\"]\n");
		var host = config.Targets.Single(static target => target.IsHost);
		Assert.Equal(Write(host), Write(host with { IsHost = false }));
		return;
		
		string Write(BindingTarget target)
		{
			var single = config with { Targets = [target] };
			return BindingWriter.Write(single, Read(single, _directory));
		}
	}
	
	[Fact]
	public void ReportsWhatItSkips()
	{
		var config = LibraryConfig.Load(Path.Combine(_caseDirectory, "shapes.toml"));
		var bindings = Read(config, _caseDirectory);
		Skipped[] shared =
		[
			new("fields of SHP_Lines", "aligned to 64 bytes"),
			new("SHP_ReadLines", "uses 'SHP_Lines' by value (fields unknown)"),
			new("SHP_ORIGIN", "variable defined in the header")
		];
		
		Assert.Equal(["windows-x64", "linux-x64"], bindings.Select(static entry => entry.Target.Name));
		Assert.Equal(shared, bindings[0].Skipped);
		Assert.Equivalent(shared.Append(new Skipped("SHP_ReadPackedValue", "passes 'SHP_Packed' by value (packed)")),
			bindings[1].Skipped, true);
		
		Assert.Equal(["SHP_MAX", "SHP_UNUSED"], bindings[0].FunctionMacros);
		var withoutWrappers = Read(config with { Wrappers = null, Macros = new Dictionary<string, string>() },
			_caseDirectory);
		
		Assert.Contains(new Skipped("SHP_Twice", "defined in the header"), withoutWrappers[0].Skipped);
		Assert.Contains("SHP_PACK", withoutWrappers[0].FunctionMacros);
	}
	
	[Fact]
	public void BuildsWrapperLibraries()
	{
		var config = LibraryConfig.Load(Path.Combine(_caseDirectory, "shapes.toml"));
		WrapperLibrary.Build(_directory, config, [_caseDirectory], Read(config, _caseDirectory));
		Assert.Equal(["libshapes-wrappers.a", "shapes-wrappers.c", "shapes-wrappers.lib"],
			Directory.GetFiles(_directory).Select(static path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
	}
	
	[Fact]
	public void ReportsMacrosWithoutSignatures() => Assert.Equal(
		"'LIB_ADD' in [Macros] needs a C signature, such as \"int (int a, int b)\"",
		ReportFor("#define LIB_ADD(a, b) ((a) + (b))\n", "Wrappers = \"w\"\n[Macros]\nLIB_ADD = \"int\"\n"));
	
	[Fact]
	public async Task LayoutsMatchC()
	{
		var config = LibraryConfig.Load(Path.Combine(_caseDirectory, "shapes.toml"));
		LayoutTest.Write(_directory, config, Read(config, _caseDirectory));
		var compiler = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "cella.exe" : "cella");
		var start = new ProcessStartInfo(compiler, ["run"])
		{
			RedirectStandardOutput = true,
			WorkingDirectory = _directory
		};
		
		using var process = Process.Start(start)!;
		var output = await process.StandardOutput.ReadToEndAsync(Token);
		await process.WaitForExitAsync(Token);
		Assert.Equal("31 checks, 0 failed\n", output.ReplaceLineEndings("\n"));
		Assert.Equal(0, process.ExitCode);
	}
	
	[Fact]
	public void ReportsNamesThatClash() => Assert.Equal(
		"'LIB_log' and 'LIB_Log' share the name 'log'\nRename them in [Rename] or list them in 'Skip'.",
		ReportFor("double LIB_log(double x);\nvoid LIB_Log(const char *text);\n"));
	
	[Fact]
	public void ReportsCasesThatClash() => Assert.Equal(
		"Two cases of 'LIB_Mode' are both named 'on'. Rename one in [Rename].",
		ReportFor("typedef enum LIB_Mode { LIB_MODE_ON, LIB_MODE_On } LIB_Mode;\n"));
	
	[Fact]
	public void ReportsErrorsInHeaders() =>
		Assert.Contains("unknown type name 'Missing'", ReportFor("void LIB_Draw(Missing *shape);\n"));
	
	[Fact]
	public void ReportsMissingHeaders()
	{
		var config = Configure("Module = \"library\"\nHeaders = [\"missing.h\"]\n");
		Assert.Equal("Cannot find 'missing.h' in the include folders",
			Assert.Throws<BindingException>(() => Read(config, _directory)).Message);
	}
	
	[Theory]
	[InlineData("Headers = [\"a.h\"]", "Missing 'Module'")]
	[InlineData("Module = \"a\"", "Missing 'Headers'")]
	[InlineData("Module = \"a\"\nHeaders = \"a.h\"", "'Headers' must be a list of strings")]
	[InlineData("Module = 1\nHeaders = [\"a.h\"]", "'Module' must be a string")]
	[InlineData("Modul = \"a\"", "Unknown setting 'Modul'")]
	[InlineData("Module = \"a\"\nHeaders = [\"a.h\"]\nTargets = [\"mac\"]", "Unknown target 'mac'")]
	[InlineData("Module = \"a\"\nHeaders = [\"a.h\"]\n[Macros]\nA = \"int (int a)\"", "[Macros] needs 'Wrappers'")]
	[InlineData("Module = \"a\"\nHeaders = [\"a.h\"]\n[Rename]\na = 1", "'a' in [Rename] must be a string")]
	public void ReportsInvalidSettings(string settings, string expected) =>
		Assert.Equal(expected, Assert.Throws<BindingException>(() => Configure(settings)).Message);
	
	[Theory]
	[InlineData("SDL_CreateGPUDevice", "createGpuDevice")]
	[InlineData("SDL_WINDOW_HIGH_PIXEL_DENSITY", "windowHighPixelDensity")]
	[InlineData("SDL_Direct3D9GetAdapterIndex", "direct3D9GetAdapterIndex")]
	[InlineData("SDL_3D", "sdl3D")]
	[InlineData("SDL_match", "matchValue")]
	[InlineData("SDL_str", "strValue")]
	[InlineData("SDLK_RETURN", "sdlkReturn")]
	[InlineData("SDL_GetRGBA", "getRgba")]
	public void NamesValuesInCellaStyle(string source, string expected)
	{
		var config = Configure("Module = \"sdl\"\nHeaders = [\"a.h\"]\nPrefixes = [\"SDL_\"]");
		Assert.Equal(expected, new Names(config).GetValueName(source));
	}
}