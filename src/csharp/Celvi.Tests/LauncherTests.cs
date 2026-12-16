using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Celvi.Compiler.Projects;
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
	
	[Theory]
	[InlineData(null, null)]
	[InlineData("0.3.0+dev", "0.3.0+dev")]
	[InlineData("0.3.0", "0.4.1")]
	[InlineData("0.2.1", "0.2.4")]
	[InlineData("0.6.0", "0.6.0")]
	[InlineData("0.4.2", "0.4.2")]
	[InlineData("0.1.0", "0.1.0")]
	public void ChoosesTheNewestServerThatReadsThePin(string? pin, string? expected)
	{
		var oldestRead = new Dictionary<string, string>
		{
			["0.2.4"] = "0.2.0",
			["0.3.1"] = "0.3.0",
			["0.4.1"] = "0.3.0",
			["0.5.0+dev"] = "0.2.0",
			["0.6.0"] = "0.6.0"
		};
		
		var chosen = Pins.ChooseServer(pin is null ? null : SemanticVersion.Parse(pin),
			oldestRead.Keys.Select(static version => SemanticVersion.Parse(version)!.Value),
			version => SemanticVersion.Parse(oldestRead[version.ToString()])!.Value);
		
		Assert.Equal(expected, chosen?.ToString());
	}
	
	[Fact]
	public void FindsTheHighestPinBelowAFolder()
	{
		var first = Write("app/app.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.2.0\"\n");
		Write("lib/lib.celp", "OutputType = \"StaticLibrary\"\nCelviVersion = '0.10.0'\n");
		Write("tool/tool.celp", "OutputType = \"Executable\"\n\n[When.debug]\nCelviVersion = \"9.0.0\"\n");
		
		Assert.Equal("0.10.0", ProjectPin.FindHighest(_directory)?.ToString());
		Assert.Equal("0.2.0", ProjectPin.FindHighest(first)?.ToString());
	}
	
	[Fact]
	public void ReadsThePinsASolutionLists()
	{
		Write("app/app.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.2.0\"\n");
		Write("other/other.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.10.0\"\n");
		var solution = Write("All.cels", "Projects = ['app/app.celp', 'missing.celp', 'app', 4]\n");
		Assert.Equal("0.2.0", ProjectPin.FindHighest(_directory)?.ToString());
		Assert.Equal("0.2.0", ProjectPin.FindHighest(solution)?.ToString());
		Assert.Equal("0.10.0", ProjectPin.FindHighest(Path.Combine(_directory, "other"))?.ToString());
		
		Write("All.cels", "Projects = [");
		Assert.Null(ProjectPin.FindHighest(_directory));
	}
	
	[Fact]
	public void IgnoresProjectsWithoutAValidPin()
	{
		Write("app/app.celp", "OutputType = \"Executable\"\n");
		Write("bad/bad.celp", "OutputType = \"Executable\"\nCelviVersion = \"1.2\"\n");
		Assert.Null(ProjectPin.FindHighest(_directory));
		Assert.Null(ProjectPin.FindHighest(Path.Combine(_directory, "missing")));
	}
	
	[Fact]
	public void ReadsPinsAsTheCompilerDoes()
	{
		var quoted = Write("quoted/quoted.celp", "OutputType = \"Executable\"\n\"CelviVersion\" = \"0.4.0\"\n");
		var tripled = Write("tripled/tripled.celp", "OutputType = \"Executable\"\nCelviVersion = \"\"\"0.5.0\"\"\"\n");
		var text = Write("text/text.celp",
			"OutputType = \"Executable\"\nAssemblyName = \"\"\"\nCelviVersion = \"9.0.0\"\n\"\"\"\nCelviVersion = \"0.6.0\"\n");
		
		Assert.Equal("0.4.0", ProjectPin.FindHighest(quoted)?.ToString());
		Assert.Equal("0.5.0", ProjectPin.FindHighest(tripled)?.ToString());
		Assert.Equal("0.6.0", ProjectPin.FindHighest(text)?.ToString());
	}
	
	[Fact]
	public void SkipsFoldersAndProjectsItCannotRead()
	{
		var app = Path.GetFullPath(Write("app/app.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.2.0\"\n"));
		var source = Path.GetFullPath(Write("app/main.ce", ""));
		Write("app/sealed/hidden.ce", "");
		Write("sealed/lib.celp", "OutputType = \"StaticLibrary\"\nCelviVersion = \"0.9.0\"\n");
		var tool = Path.GetFullPath(Write("tool/tool.celp", "OutputType = \"Executable\"\nCelviVersion = \"0.8.0\"\n"));
		string[] denied = [Path.Combine(_directory, "app", "sealed"), Path.Combine(_directory, "sealed"), tool];
		
		try
		{
			foreach (var path in denied)
				SetReadable(path, false);
			
			Assert.Equal([app, tool], ProjectSearch.FindProjects(_directory));
			Assert.Equal([source], CelviProject.FindSourceFiles(Path.GetDirectoryName(app)!));
			Assert.Equal("0.2.0", ProjectPin.FindHighest(_directory)?.ToString());
			Assert.Null(ProjectPin.FindHighest(denied[1]));
			Assert.Null(ProjectPin.FindHighest(tool));
		}
		finally
		{
			foreach (var path in denied)
				SetReadable(path, true);
		}
	}
	
	private static void SetReadable(string path, bool readable)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path,
				readable
					? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
					: UnixFileMode.None);
			
			return;
		}
		
		var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData,
			AccessControlType.Deny);
		
		if (Directory.Exists(path))
		{
			var folder = new DirectoryInfo(path);
			var security = folder.GetAccessControl();
			ChangeRule(security, rule, readable);
			folder.SetAccessControl(security);
		}
		else
		{
			var file = new FileInfo(path);
			var security = file.GetAccessControl();
			ChangeRule(security, rule, readable);
			file.SetAccessControl(security);
		}
	}
	
	[SupportedOSPlatform("windows")]
	private static void ChangeRule(FileSystemSecurity security, FileSystemAccessRule rule, bool remove)
	{
		if (remove)
			security.RemoveAccessRule(rule);
		else
			security.AddAccessRule(rule);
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
	
	[Fact]
	public void SkipsReleaseListEntriesItCannotRead()
	{
		using var document = JsonDocument.Parse("""
		                                        {
		                                          "launcher": {
		                                            "version": "0.2.0",
		                                            "hosts": { "win-x64": { "url": "https://x/l", "sha256": "ab", "size": 3 } }
		                                          },
		                                          "bind": { "version": "soon" },
		                                          "channels": { "stable": "0.1.0" },
		                                          "versions": {
		                                            "0.1.0": { "hosts": {}, "llvm": {}, "toolchains": {} },
		                                            "0.2.0": {
		                                              "hosts": { "win-x64": { "url": "https://x/c", "sha256": "cd", "size": 5 } },
		                                              "llvm": { "win-x64": { "version": "22.1.8-1", "url": "https://x/m", "sha256": "ef", "size": 7 } },
		                                              "toolchains": { "linux-x64-gnu": { "version": "2.34-1", "url": "https://x/g", "sha256": "01", "size": 9 } },
		                                              "oldestLauncher": "0.2.0"
		                                            },
		                                            "0.3.0": { "hosts": [], "llvm": {}, "toolchains": {} },
		                                            "0.4.0": { "files": {} },
		                                            "0.5.0-rc.1": { "hosts": {}, "llvm": {}, "toolchains": {} },
		                                            "later": { "hosts": {}, "llvm": {}, "toolchains": {} }
		                                          }
		                                        }
		                                        """);
		
		var index = ReleaseIndex.Parse(document.RootElement);
		Assert.Equal(["0.1.0", "0.2.0", "0.5.0-rc.1"],
			index.Releases.Keys.Order().Select(static version => version.ToString()));
		
		Assert.Equal("0.2.0", index.Latest?.ToString());
		var release = index.Releases[SemanticVersion.Parse("0.2.0")!.Value];
		Assert.Equal("0.2.0", release.OldestLauncher?.ToString());
		Assert.Equal(new DownloadFile("https://x/c", "cd", 5), release.Hosts["win-x64"]);
		Assert.Equal(new Component("22.1.8-1", new DownloadFile("https://x/m", "ef", 7)), release.Llvm["win-x64"]);
		Assert.Equal(("2.34-1", 9L), (release.Toolchains["linux-x64-gnu"].Version,
			release.Toolchains["linux-x64-gnu"].File.Size));
		
		Assert.Equal("https://x/l", index.Launcher?.Hosts["win-x64"].Url);
		Assert.Equal("ab", index.Launcher?.Hosts["win-x64"].Sha256);
		Assert.Equal("0.2.0", index.Launcher?.Version.ToString());
		Assert.Null(index.Bind);
	}
	
	[Fact]
	public void KeepsTheLauncherWhenNothingElseCanBeRead()
	{
		using var document = JsonDocument.Parse("""
		                                        {
		                                          "launcher": { "version": "0.3.0", "hosts": {} },
		                                          "versions": 5
		                                        }
		                                        """);
		
		var index = ReleaseIndex.Parse(document.RootElement);
		Assert.Empty(index.Releases);
		Assert.Null(index.Latest);
		Assert.Equal("0.3.0", index.Launcher?.Version.ToString());
	}
}