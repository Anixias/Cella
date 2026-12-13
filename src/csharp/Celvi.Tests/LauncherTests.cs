using Celvi.Launcher;
using Xunit;

namespace Celvi.Tests;

public sealed class LauncherTests : IDisposable
{
	private readonly string _directory = TestDirectory.Create("launcher");
	
	public void Dispose() => Directory.Delete(_directory, true);
	
	private string Write(string relativePath, string text)
	{
		var path = Path.Combine(_directory, relativePath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
		return path;
	}
	
	[Fact]
	public void FindsTheHighestPinBelowAFolder()
	{
		var first = Write("app/app.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.2.0\"\n");
		Write("lib/lib.celp", "OutputType = \"StaticLibrary\"\nCelviVersion = '0.10.0'\n");
		Write("tool/tool.celp", "OutputType = \"Executable\"\n\n[When.debug]\nCelviVersion = \"9.0.0\"\n");
		
		Assert.Equal("0.10.0", Pins.FindHighest(_directory)?.ToString());
		Assert.Equal("0.2.0", Pins.FindHighest(first)?.ToString());
	}
	
	[Fact]
	public void ReadsThePinsASolutionLists()
	{
		Write("app/app.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.2.0\"\n");
		Write("other/other.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.10.0\"\n");
		var solution = Write("All.cels", "Projects = ['app/app.celp', 'missing.celp', 'app', 4]\n");
		Assert.Equal("0.2.0", Pins.FindHighest(_directory)?.ToString());
		Assert.Equal("0.2.0", Pins.FindHighest(solution)?.ToString());
		Assert.Equal("0.10.0", Pins.FindHighest(Path.Combine(_directory, "other"))?.ToString());
		
		Write("All.cels", "Projects = [");
		Assert.Null(Pins.FindHighest(_directory));
	}
	
	[Fact]
	public void IgnoresProjectsWithoutAValidPin()
	{
		Write("app/app.celp", "OutputType = \"Executable\"\n");
		Write("bad/bad.celp", "OutputType = \"Executable\"\nCelviVersion = \"1.2\"\n");
		Assert.Null(Pins.FindHighest(_directory));
		Assert.Null(Pins.FindHighest(Path.Combine(_directory, "missing")));
	}
	
	[Fact]
	public void ReadsPinsAsTheCompilerDoes()
	{
		var quoted = Write("quoted/quoted.celp", "OutputType = \"Executable\"\n\"CelviVersion\" = \"0.4.0\"\n");
		var tripled = Write("tripled/tripled.celp", "OutputType = \"Executable\"\nCelviVersion = \"\"\"0.5.0\"\"\"\n");
		var text = Write("text/text.celp",
			"OutputType = \"Executable\"\nAssemblyName = \"\"\"\nCelviVersion = \"9.0.0\"\n\"\"\"\nCelviVersion = \"0.6.0\"\n");
		
		Assert.Equal("0.4.0", Pins.FindHighest(quoted)?.ToString());
		Assert.Equal("0.5.0", Pins.FindHighest(tripled)?.ToString());
		Assert.Equal("0.6.0", Pins.FindHighest(text)?.ToString());
	}
	
	[Fact]
	public void FindsTheProjectPathAmongArguments()
	{
		var project = Write("app/app.celp", "OutputType = \"Executable\"\n");
		Assert.Equal(project, Pins.FindProjectPath(["--release", "--target", "linux-x64", project]));
		Assert.Equal("missing.celp", Pins.FindProjectPath(["--release", "missing.celp"]));
		Assert.Null(Pins.FindProjectPath(["--flag", _directory]));
		Assert.Equal(project, Pins.FindProjectPath(["--flag", _directory, project, "--", "other"]));
	}
}