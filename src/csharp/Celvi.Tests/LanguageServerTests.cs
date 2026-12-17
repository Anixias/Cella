using System.IO.Pipes;
using System.Text.Json.Nodes;
using Celvi.Core.Text;
using Celvi.LanguageServer;
using Xunit;

namespace Celvi.Tests;

public sealed partial class LanguageServerTests : IAsyncDisposable
{
	private const string ValidSource = "mod test\n\nmain: fun -> i32 => 0\n";
	private const string InvalidSource = "mod test\n\nmain: fun -> i32 => true\n";
	
	private readonly string _directory = TestDirectory.Create("server");
	
	private readonly AnonymousPipeServerStream _clientOutput = new(PipeDirection.Out);
	private readonly AnonymousPipeServerStream _clientInput = new(PipeDirection.In);
	private readonly MessageConnection _client;
	private readonly Task<int> _server;
	private int nextId;
	
	public LanguageServerTests()
	{
		File.WriteAllText(Path.Combine(_directory, "test.celp"),
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n");
		
		File.WriteAllText(SourcePath, ValidSource);
		
		var serverInput = new AnonymousPipeClientStream(PipeDirection.In, _clientOutput.ClientSafePipeHandle);
		var serverOutput = new AnonymousPipeClientStream(PipeDirection.Out, _clientInput.ClientSafePipeHandle);
		_client = new MessageConnection(_clientInput, _clientOutput);
		_server = Task.Run(() => new Server(serverInput, serverOutput).RunAsync());
	}
	
	public async ValueTask DisposeAsync()
	{
		await _clientOutput.DisposeAsync();
		await _server.WaitAsync(TimeSpan.FromSeconds(30));
		await _clientInput.DisposeAsync();
		Directory.Delete(_directory, true);
	}
	
	private static CancellationToken Token => TestContext.Current.CancellationToken;
	
	private string SourcePath => Path.Combine(_directory, "main.ce");
	
	private string SourceUri => UriOf(SourcePath);
	
	private static string UriOf(string path) => OperatingSystem.IsWindows()
		? $"file:///{char.ToLowerInvariant(path[0])}%3A{path[2..].Replace('\\', '/')}"
		: new Uri(path).AbsoluteUri;
	
	private async Task<int> RequestAsync(string method, JsonObject parameters)
	{
		var id = ++nextId;
		await _client.WriteAsync(new JsonObject
		{
			["jsonrpc"] = "2.0",
			["id"] = id,
			["method"] = method,
			["params"] = parameters
		}, Token);
		
		return id;
	}
	
	private Task NotifyAsync(string method, JsonObject parameters) =>
		_client.WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters }, Token);
	
	private async Task<JsonObject> ReadUntilAsync(Func<JsonObject, bool> predicate)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
		timeout.CancelAfter(TimeSpan.FromSeconds(60));
		while (await _client.ReadAsync(timeout.Token) is { } message)
		{
			if (predicate(message))
				return message;
		}
		
		throw new EndOfStreamException();
	}
	
	private Task<JsonObject> ReadResponseAsync(int id) =>
		ReadUntilAsync(message => message["id"] is { } received && (int)received == id);
	
	private Task<JsonObject> ReadDiagnosticsAsync(Func<JsonArray, bool> predicate) =>
		ReadUntilAsync(message => (string?)message["method"] == "textDocument/publishDiagnostics" &&
		                          (string?)message["params"]!["uri"] == SourceUri &&
		                          predicate((JsonArray)message["params"]!["diagnostics"]!));
	
	private async Task<JsonObject> InitializeAsync(JsonObject? clientCapabilities = null)
	{
		var id = await RequestAsync("initialize", new JsonObject
		{
			["rootUri"] = new Uri(_directory).AbsoluteUri,
			["capabilities"] = clientCapabilities ?? new JsonObject()
		});
		
		var response = await ReadResponseAsync(id);
		var capabilities = (JsonObject)response["result"]!["capabilities"]!;
		Assert.Equal(1, (int)capabilities["textDocumentSync"]!["change"]!);
		await NotifyAsync("initialized", new JsonObject());
		return capabilities;
	}
	
	private async Task<int> ShutDownAsync()
	{
		await ReadResponseAsync(await RequestAsync("shutdown", new JsonObject()));
		await NotifyAsync("exit", new JsonObject());
		return await _server.WaitAsync(TimeSpan.FromSeconds(30), Token);
	}
	
	[Theory]
	[InlineData("")]
	[InlineData("val half =")]
	[InlineData("missing(")]
	[InlineData("numbers.")]
	[InlineData("missing()")]
	public async Task KeepsOtherErrorsWhileTyping(string line)
	{
		await InitializeAsync();
		await SetTextAsync($"mod test\n\nmain: fun -> i32\n{{\n\tval numbers = [1, 2]\n\t{line}\n" +
		                   "\tval n = 1 / 0\n\tval late: i32\n\tret late\n}\n");
		
		var published = await ReadDiagnosticsAsync(static diagnostics => diagnostics.Count > 0);
		var messages = ((JsonArray)published["params"]!["diagnostics"]!)
			.Select(static diagnostic => (string)diagnostic!["message"]!)
			.ToList();
		
		Assert.Contains("Division by zero", messages);
		Assert.Contains("Cannot use uninitialized values", messages);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClearsDiagnosticsOfCleanOpenFilesOnFirstCheck()
	{
		await InitializeAsync();
		await OpenSourceAsync(ValidSource);
		var published = await ReadDiagnosticsAsync(static _ => true);
		Assert.Empty((JsonArray)published["params"]!["diagnostics"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task PublishesDiagnosticsForEdits()
	{
		await InitializeAsync();
		await OpenSourceAsync(InvalidSource);
		
		var published = await ReadDiagnosticsAsync(static diagnostics => diagnostics.Count > 0);
		var error = Assert.Single((JsonArray)published["params"]!["diagnostics"]!)!;
		Assert.Equal(1, (int)error["severity"]!);
		Assert.Equal(2, (int)error["range"]!["start"]!["line"]!);
		Assert.Equal(20, (int)error["range"]!["start"]!["character"]!);
		Assert.Equal(24, (int)error["range"]!["end"]!["character"]!);
		
		await NotifyAsync("textDocument/didChange", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = SourceUri, ["version"] = 2 },
			["contentChanges"] = new JsonArray(new JsonObject { ["text"] = ValidSource })
		});
		
		await ReadDiagnosticsAsync(static diagnostics => diagnostics.Count == 0);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private string ProjectPath => Path.Combine(_directory, "test.celp");
	
	private async Task OpenSourceAsync(string text)
	{
		await NotifyAsync("textDocument/didOpen", new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["uri"] = SourceUri,
				["languageId"] = "celvi",
				["version"] = 1,
				["text"] = text
			}
		});
	}
	
	private async Task<JsonNode> ReadProjectDiagnosticAsync()
	{
		var published = await ReadUntilAsync(message =>
			(string?)message["method"] == "textDocument/publishDiagnostics" &&
			Protocol.PathComparer.Equals(Protocol.ToPath((string)message["params"]!["uri"]!), ProjectPath));
		
		return Assert.Single((JsonArray)published["params"]!["diagnostics"]!)!;
	}
	
	[Fact]
	public async Task PublishesProjectErrorsAndKeepsChecking()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\nColour = \"blue\"\n", Token);
		
		await InitializeAsync();
		await OpenSourceAsync(InvalidSource);
		
		var error = await ReadProjectDiagnosticAsync();
		Assert.Equal("Unknown setting 'Colour'", (string?)error["message"]);
		Assert.Equal(1, (int)error["severity"]!);
		Assert.Equal(0, (int)error["range"]!["start"]!["line"]!);
		Assert.Equal(0, (int)error["range"]!["start"]!["character"]!);
		Assert.Equal(25, (int)error["range"]!["end"]!["character"]!);
		
		await ReadDiagnosticsAsync(static diagnostics => diagnostics.Count == 1);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task<string> WriteCyclicProjectAsync(string name, string reference)
	{
		var folder = Directory.CreateDirectory(Path.Combine(_directory, name)).FullName;
		await File.WriteAllTextAsync(Path.Combine(folder, $"{name}.ce"),
			$"mod {name}\n\nvalue: pub fun -> i32 => true\n", Token);
		
		var path = Path.Combine(folder, $"{name}.celp");
		await File.WriteAllTextAsync(path,
			$"{LibraryProject}\n[[ProjectReferences]]\nPath = '../{reference}/{reference}.celp'\n", Token);
		
		return path;
	}
	
	private const string LibraryProject = "OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\n";
	
	private async Task<string[]> ReadMessagesAsync(string path, Func<string[], bool> predicate)
	{
		string[] messages = [];
		await ReadUntilAsync(message =>
		{
			if ((string?)message["method"] != "textDocument/publishDiagnostics" ||
			    !Protocol.PathComparer.Equals(Protocol.ToPath((string)message["params"]!["uri"]!), path))
				return false;
			
			messages = [..((JsonArray)message["params"]!["diagnostics"]!).Select(static d => (string)d!["message"]!)];
			return predicate(messages);
		});
		
		return messages;
	}
	
	private async Task<int> CountTokensAsync(string path)
	{
		var response = await ReadResponseAsync(await RequestAsync("textDocument/semanticTokens/full",
			new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = UriOf(path) } }));
		
		return ((JsonArray)response["result"]!["data"]!).Count / 5;
	}
	
	[Fact]
	public async Task ChecksProjectsBesideCycles()
	{
		var first = await WriteCyclicProjectAsync("first", "second");
		var second = await WriteCyclicProjectAsync("second", "first");
		await InitializeAsync();
		await OpenSourceAsync(InvalidSource);
		
		Assert.Equal(["Project references form a cycle: first.celp -> second.celp -> first.celp"],
			await ReadMessagesAsync(first, static messages => messages.Length > 0));
		
		Assert.NotEqual(0, await CountTokensAsync(SourcePath));
		Assert.Equal(0, await CountTokensAsync(Path.ChangeExtension(first, ".ce")));
		
		await NotifyAsync("textDocument/didOpen", new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["uri"] = UriOf(second),
				["languageId"] = "celvi",
				["version"] = 1,
				["text"] = LibraryProject
			}
		});
		
		Assert.Equal(["Cannot convert type 'bool' to 'i32'"],
			await ReadMessagesAsync(Path.ChangeExtension(first, ".ce"), static messages => messages.Length > 0));
		
		Assert.NotEqual(0, await CountTokensAsync(Path.ChangeExtension(first, ".ce")));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task<string> WriteLibraryAsync(string folder, string source)
	{
		Directory.CreateDirectory(folder);
		var name = Path.GetFileName(folder);
		await File.WriteAllTextAsync(Path.Combine(folder, $"{name}.celp"), LibraryProject, Token);
		var path = Path.Combine(folder, $"{name}.ce");
		await File.WriteAllTextAsync(path, $"mod {name}\n\n{source}\n", Token);
		return path;
	}
	
	private Task OpenAsync(string path, string text) => NotifyAsync("textDocument/didOpen", new JsonObject
	{
		["textDocument"] = new JsonObject
		{
			["uri"] = UriOf(path),
			["languageId"] = "celvi",
			["version"] = 1,
			["text"] = text
		}
	});
	
	private async Task<string[]> ListProjectsAsync()
	{
		var response = await ReadResponseAsync(await RequestAsync("celvi/projects", new JsonObject()));
		return [..((JsonArray)response["result"]!).Select(static project => (string)project!["name"]!).Order()];
	}
	
	[Fact]
	public async Task ChecksTheProjectsOfASolution()
	{
		const string invalid = "value: pub fun -> i32 => true";
		var listed = await WriteLibraryAsync(Path.Combine(_directory, "listed"), invalid);
		var unlisted = await WriteLibraryAsync(Path.Combine(_directory, "unlisted"), invalid);
		var outside = await WriteLibraryAsync(Path.Combine(TestDirectory.Create("server"), "outside"), invalid);
		await File.WriteAllTextAsync(Path.Combine(_directory, "All.cels"),
			$"Projects = ['listed/listed.celp', '{Path.ChangeExtension(outside, ".celp")}']\n", Token);
		
		await InitializeAsync();
		Assert.Equal(["Cannot convert type 'bool' to 'i32'"],
			await ReadMessagesAsync(listed, static messages => messages.Length > 0));
		
		Assert.Equal(["Cannot convert type 'bool' to 'i32'"],
			await ReadMessagesAsync(outside, static messages => messages.Length > 0));
		
		Assert.NotEqual(0, await CountTokensAsync(outside));
		Assert.Equal(0, await CountTokensAsync(unlisted));
		Assert.Equal(["listed", "outside"], await ListProjectsAsync());
		
		await OpenAsync(unlisted, await File.ReadAllTextAsync(unlisted, Token));
		Assert.Equal(["Cannot convert type 'bool' to 'i32'"],
			await ReadMessagesAsync(unlisted, static messages => messages.Length > 0));
		
		Assert.NotEqual(0, await CountTokensAsync(unlisted));
		Assert.NotEqual(0, await CountTokensAsync(listed));
		Assert.Equal(["listed", "outside", "unlisted"], await ListProjectsAsync());
		
		await NotifyAsync("textDocument/didClose",
			new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = UriOf(unlisted) } });
		
		await ReadMessagesAsync(unlisted, static messages => messages.Length == 0);
		Assert.Equal(["listed", "outside"], await ListProjectsAsync());
		Assert.Equal(0, await ShutDownAsync());
		Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(outside))!, true);
	}
	
	[Fact]
	public async Task PublishesSolutionProblems()
	{
		var solution = Path.Combine(_directory, "All.cels");
		await File.WriteAllTextAsync(solution, "Projects = [\n\t'test.celp',\n\t'missing.celp',\n]\n", Token);
		await File.WriteAllTextAsync(SourcePath, InvalidSource, Token);
		await InitializeAsync();
		Assert.Equal(["Project 'missing.celp' not found"],
			await ReadMessagesAsync(solution, static messages => messages.Length > 0));
		
		Assert.NotEqual(0, await CountTokensAsync(SourcePath));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task EditsTheProjectsOfASolution()
	{
		var engine = Path.ChangeExtension(await WriteLibraryAsync(Path.Combine(_directory, "engine"), ""), ".celp");
		var tools = Path.ChangeExtension(await WriteLibraryAsync(Path.Combine(_directory, "tools"), ""), ".celp");
		await File.WriteAllTextAsync(ProjectPath, "[[ProjectReferences]]\nPath = 'engine/engine.celp'\n", Token);
		var solution = Path.Combine(_directory, "all.cels");
		const string text = "Projects = [\n\t'test.celp',\n]\n";
		await File.WriteAllTextAsync(solution, text, Token);
		await InitializeAsync();
		
		await OpenAsync(Path.ChangeExtension(tools, ".ce"), "");
		var response = await ReadResponseAsync(await RequestAsync("celvi/projects", new JsonObject()));
		Assert.Equal([("engine", "all.cels", false), ("test", "all.cels", true), ("tools", null, false)],
			((JsonArray)response["result"]!).Select(static project =>
				((string)project!["name"]!, Path.GetFileName((string?)project["solution"]), (bool)project["listed"]!)));
		
		await OpenAsync(solution, text);
		Assert.Equal(1, await CountTokensAsync(solution));
		Assert.Equal("\t'tools/tools.celp',\n", await EditAsync("addProject", tools));
		Assert.Equal("", await EditAsync("removeProject", ProjectPath));
		Assert.Null(await EditAsync("removeProject", engine));
		Assert.Equal(0, await ShutDownAsync());
		
		async Task<string?> EditAsync(string change, string project)
		{
			var edited = await ReadResponseAsync(await RequestAsync("celvi/editProject", new JsonObject
			{
				["textDocument"] = new JsonObject { ["uri"] = UriOf(solution) },
				["edits"] = new JsonArray(new JsonObject { [change] = UriOf(project) })
			}));
			
			return (string?)((JsonArray)edited["result"]!["edits"]!).SingleOrDefault()?["newText"];
		}
	}
	
	[Fact]
	public async Task PublishesProjectSyntaxErrorsOnTheirLine()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n  Colour =\n", Token);
		
		await InitializeAsync();
		await OpenSourceAsync(InvalidSource);
		
		var error = await ReadProjectDiagnosticAsync();
		Assert.Equal(2, (int)error["range"]!["start"]!["line"]!);
		Assert.Equal(2, (int)error["range"]!["start"]!["character"]!);
		Assert.Equal(10, (int)error["range"]!["end"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task AnswersEveryRequestItLists()
	{
		var capabilities = await InitializeAsync();
		var requests = ((JsonArray)capabilities["experimental"]!["requests"]!)
			.Select(static request => (string)request!)
			.ToList();
		
		Assert.Contains("celvi/describe", requests);
		foreach (var request in requests)
		{
			var response = await ReadResponseAsync(await RequestAsync(request, new JsonObject()));
			Assert.NotEqual(-32601, (int?)response["error"]?["code"]);
		}
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("0.2.0", true)]
	[InlineData("0.1.0", false)]
	public async Task SignalsWhenTheHighestPinChanges(string pin, bool signals)
	{
		await File.WriteAllTextAsync(ProjectPath, "OutputType = \"Executable\"\nCelviVersion = \"0.1.0\"\n", Token);
		await InitializeAsync();
		await File.WriteAllTextAsync(ProjectPath, $"OutputType = \"Executable\"\nCelviVersion = \"{pin}\"\n", Token);
		await NotifyAsync("workspace/didChangeWatchedFiles", new JsonObject
		{
			["changes"] = new JsonArray(new JsonObject { ["uri"] = UriOf(ProjectPath), ["type"] = 2 })
		});
		
		var shutdown = await RequestAsync("shutdown", new JsonObject());
		var signaled = false;
		await ReadUntilAsync(message =>
		{
			signaled |= (string?)message["method"] == "celvi/pinChanged";
			return message["id"] is { } received && (int)received == shutdown;
		});
		
		Assert.Equal(signals, signaled);
		await NotifyAsync("exit", new JsonObject());
		Assert.Equal(0, await _server.WaitAsync(TimeSpan.FromSeconds(30), Token));
	}
	
	[Fact]
	public async Task DescribesAndEditsProjects()
	{
		var library = Path.Combine(_directory, "geometry", "geometry.celp");
		Directory.CreateDirectory(Path.GetDirectoryName(library)!);
		await File.WriteAllTextAsync(library, "OutputType = \"StaticLibrary\"\n", Token);
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n\n[When.release]\nBoundsChecks = false\n", Token);
		
		var capabilities = await InitializeAsync();
		var requests = (JsonArray)capabilities["experimental"]!["requests"]!;
		Assert.Contains("celvi/projects", requests.Select(static request => (string?)request));
		
		var listed = await ReadResponseAsync(await RequestAsync("celvi/projects", new JsonObject()));
		var projects = (JsonArray)listed["result"]!;
		Assert.Equal(new[] { "geometry", "test" }, projects.Select(static project => (string)project!["name"]!));
		Assert.Equal("StaticLibrary", (string?)projects[0]!["outputType"]);
		
		var projectUri = UriOf(ProjectPath);
		var added = await ReadResponseAsync(await RequestAsync("celvi/editProject", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = projectUri },
			["edits"] = new JsonArray(
				new JsonObject { ["addReference"] = UriOf(library) },
				new JsonObject { ["setting"] = "DebugInfo", ["condition"] = "release", ["value"] = false })
		}));
		
		var edit = Assert.Single((JsonArray)added["result"]!["edits"]!)!;
		Assert.Equal(5, (int)edit["range"]!["start"]!["line"]!);
		Assert.Equal("DebugInfo = false\n\n[[ProjectReferences]]\nPath = 'geometry/geometry.celp'\n",
			(string?)edit["newText"]);
		
		var described = await ReadResponseAsync(await RequestAsync("celvi/projectSettings", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = projectUri },
			["text"] = "OutputType = \"Executable\"\n\n[When.release]\nBoundsChecks = false\n"
		}));
		
		var settings = (JsonObject)described["result"]!;
		Assert.Equal("Executable", (string?)settings["values"]!["OutputType"]);
		var release = Assert.Single((JsonArray)settings["conditions"]!)!;
		Assert.Equal("release", (string?)release["condition"]);
		Assert.False((bool)release["values"]!["BoundsChecks"]!);
		Assert.Contains((JsonArray)settings["settings"]!, static setting => (string?)setting!["name"] == "OutputType" &&
		                                                                    (string?)setting["kind"] == "choice");
		
		var refused = await ReadResponseAsync(await RequestAsync("celvi/editProject", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = projectUri },
			["edits"] = new JsonArray(new JsonObject
			{
				["setting"] = "StandardLibrary",
				["condition"] = "release",
				["value"] = "Core"
			})
		}));
		
		Assert.Equal("Can't set 'StandardLibrary' here", (string?)refused["error"]!["message"]);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string NavigationSource = """
	                                        mod test
	                                        
	                                        Point: rec
	                                        {
	                                        	x: i32
	                                        	y: i32
	                                        }
	                                        
	                                        sum: fun(point: Point) -> i32 => point.x + point.y
	                                        
	                                        main: fun -> i32
	                                        {
	                                        	val origin = Point(1, 2)
	                                        	ret sum(origin)
	                                        }
	                                        
	                                        """;
	
	private static JsonObject Position(int line, int character) => new()
	{
		["textDocument"] = new JsonObject(),
		["position"] = new JsonObject { ["line"] = line, ["character"] = character }
	};
	
	private async Task<JsonNode?> AskAsync(string method, int line, int character)
	{
		var parameters = Position(line, character);
		parameters["textDocument"]!["uri"] = SourceUri;
		return (await ReadResponseAsync(await RequestAsync(method, parameters)))["result"];
	}
	
	private async Task<string> HoverAsync(int line, int character) =>
		(string)(await AskAsync("textDocument/hover", line, character))!["contents"]!["value"]!;
	
	private async Task<JsonNode?> DefinitionAsync(int line, int character) =>
		(await AskAsync("textDocument/definition", line, character))?[0];
	
	private static string Code(string text) => $"```celvi\n{text}\n```";
	
	[Fact]
	public async Task AnswersHoverAndDefinition()
	{
		await File.WriteAllTextAsync(SourcePath, NavigationSource, Token);
		await InitializeAsync();
		
		Assert.Equal(Code("sum: fun(point: Point) -> i32"), await HoverAsync(13, 6));
		Assert.Equal(Code("val origin: Point"), await HoverAsync(13, 10));
		Assert.Equal(Code("x: i32"), await HoverAsync(8, 39));
		Assert.Equal(Code("Point: rec"), await HoverAsync(8, 17));
		Assert.Equal(Code("Point: rec"), await HoverAsync(12, 15));
		
		var function = await DefinitionAsync(13, 6);
		Assert.Equal(8, (int)function!["range"]!["start"]!["line"]!);
		Assert.Equal(0, (int)function["range"]!["start"]!["character"]!);
		Assert.Equal(3, (int)function["range"]!["end"]!["character"]!);
		
		var type = await DefinitionAsync(12, 15);
		Assert.Equal(2, (int)type!["range"]!["start"]!["line"]!);
		
		var field = await DefinitionAsync(8, 39);
		Assert.Equal(4, (int)field!["range"]!["start"]!["line"]!);
		Assert.Equal(1, (int)field["range"]!["start"]!["character"]!);
		
		Assert.Null(await DefinitionAsync(8, 26));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task DescribesCapturedNames()
	{
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\nmain: fun(step: i32) -> i32\n{\n\tvar count = 0\n\tval next = fun -> i32\n\t{\n" +
			"\t\tcount += step\n\t\tret count\n\t}\n\n\tret next()\n}\n", Token);
		
		await InitializeAsync();
		Assert.Equal(Code("var count: i32"), await HoverAsync(7, 3));
		Assert.Equal(Code("step: i32"), await HoverAsync(7, 12));
		Assert.Equal(Code("val next: fun[-> i32]"), await HoverAsync(11, 6));
		Assert.Equal(4, (int)(await DefinitionAsync(8, 7))!["range"]!["start"]!["line"]!);
		Assert.Equal(2, (int)(await DefinitionAsync(7, 12))!["range"]!["start"]!["line"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversInPlainTextWhenAsked()
	{
		await File.WriteAllTextAsync(SourcePath, NavigationSource, Token);
		await InitializeAsync(new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["hover"] = new JsonObject { ["contentFormat"] = new JsonArray("plaintext") }
			}
		});
		
		var contents = (await AskAsync("textDocument/hover", 13, 14))!["contents"]!;
		Assert.Equal("plaintext", (string)contents["kind"]!);
		Assert.Equal("val origin: Point", (string)contents["value"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LinksTypeParametersInInlinedQuestionBodies()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Sized[T]: enum
		                                         {
		                                         	held(value: T)
		                                         
		                                         	?: op(self) -> usize => sizeOf(T)
		                                         }
		                                         
		                                         first: fun -> usize => Sized.held(40i64)?
		                                         
		                                         main: fun -> i32 => 0
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("T"), await HoverAsync(6, 32));
		var definition = await DefinitionAsync(6, 32);
		Assert.Equal(2, (int)definition!["range"]!["start"]!["line"]!);
		Assert.Equal(6, (int)definition["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LinksNestedImplTypeParameters()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Box[T]: rec { value: T }
		                                         
		                                         Holder[K]: rec { key: K }
		                                         
		                                         Holder[Box[Inner]]: impl
		                                         {
		                                         	size: fun(self) -> usize => sizeOf(Inner)
		                                         }
		                                         
		                                         main: fun -> i32 => 0
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("Inner"), await HoverAsync(8, 36));
		var definition = await DefinitionAsync(8, 36);
		Assert.Equal(6, (int)definition!["range"]!["start"]!["line"]!);
		Assert.Equal(11, (int)definition["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LinksConstraintTypeParameters()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Shows[Q]: trait
		                                         {
		                                         	show: fun(self) -> i32
		                                         }
		                                         
		                                         Pair[T]: rec { first: T }
		                                         
		                                         Pair[T: Shows[Item: copy]]: impl
		                                         {
		                                         	take: fun(self, value: Item) -> i32 => 0
		                                         }
		                                         
		                                         main: fun -> i32 => 0
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("Item"), await HoverAsync(11, 25));
		var definition = await DefinitionAsync(11, 25);
		Assert.Equal(9, (int)definition!["range"]!["start"]!["line"]!);
		Assert.Equal(14, (int)definition["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LinksBareConstraintTypeParameters()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Shows[Q]: trait
		                                         {
		                                         	show: fun(self) -> i32
		                                         }
		                                         
		                                         Pair[T]: rec { first: T }
		                                         
		                                         Pair[T: Shows[Item]]: impl
		                                         {
		                                         	take: fun(self, value: Item) -> i32 => 0
		                                         }
		                                         
		                                         main: fun -> i32 => 0
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("Item"), await HoverAsync(11, 25));
		var definition = await DefinitionAsync(11, 25);
		Assert.Equal(9, (int)definition!["range"]!["start"]!["line"]!);
		Assert.Equal(14, (int)definition["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LinksDerivedTypeParameters()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Holds[T]: trait
		                                         {
		                                         	get: fun(self) -> T
		                                         }
		                                         
		                                         first[H: Holds[Item]]: fun(holder: H) -> Item => holder.get()
		                                         
		                                         Wrapper[H: Holds[Value: copy]]: rec { inner: H }
		                                         
		                                         main: fun -> i32 => 0
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("Item"), await HoverAsync(7, 42));
		var definition = await DefinitionAsync(7, 42);
		Assert.Equal(7, (int)definition!["range"]!["start"]!["line"]!);
		Assert.Equal(15, (int)definition["range"]!["start"]!["character"]!);
		Assert.Equal(Code("Value"), await HoverAsync(9, 18));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task NamesValuesInPatterns()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Point: rec
		                                         {
		                                         	x: i32
		                                         
		                                         	==: op(a: Point, b: Point) -> bool => a.x == b.x
		                                         }
		                                         
		                                         Origin: val Point = Point(0)
		                                         
		                                         where: fun(p: Point) -> i32 => match p
		                                         {
		                                         	Origin => 0
		                                         	else => 1
		                                         }
		                                         
		                                         pick: fun(n: i32, wanted: i32) -> i32 => match n
		                                         {
		                                         	wanted => 1
		                                         	else => 2
		                                         }
		                                         
		                                         main: fun -> i32 => 0
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("Origin: val Point"), await HoverAsync(13, 1));
		Assert.Equal(9, (int)(await DefinitionAsync(13, 1))!["range"]!["start"]!["line"]!);
		Assert.Equal(Code("wanted: i32"), await HoverAsync(19, 1));
		var parameter = await DefinitionAsync(19, 1);
		Assert.Equal(17, (int)parameter!["range"]!["start"]!["line"]!);
		Assert.Equal(18, (int)parameter["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversBodiesOtherFilesCopy()
	{
		var copied = Path.Combine(_directory, "zeta.ce");
		await File.WriteAllTextAsync(copied, """
		                                     mod test
		                                     
		                                     Maybe[T: copy]: enum
		                                     {
		                                     	none
		                                     	some(value: T)
		                                     
		                                     	?: op(own self) -> T => match self
		                                     	{
		                                     		some(val kept) => kept
		                                     		none => panic "none"
		                                     	}
		                                     }
		                                     
		                                     panic: op(message: str, location: str) -> never
		                                     {
		                                     	loop
		                                     	{
		                                     	}
		                                     }
		                                     """, Token);
		
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\nfind: fun -> Maybe[i32] => some(5)\nmain: fun -> i32 => find()?\n", Token);
		
		await InitializeAsync();
		Assert.Equal(Code("val kept: T"), await HoverAtAsync(9, 12));
		Assert.Equal(Code("panic: op(message: str, location: str) -> never"), await HoverAtAsync(14, 1));
		Assert.Equal(0, await ShutDownAsync());
		
		async Task<string> HoverAtAsync(int line, int character)
		{
			var parameters = Position(line, character);
			parameters["textDocument"]!["uri"] = UriOf(copied);
			var hover = await ReadResponseAsync(await RequestAsync("textDocument/hover", parameters));
			return (string)hover["result"]!["contents"]!["value"]!;
		}
	}
	
	[Fact]
	public async Task AnswersForTheLatestTextWhileTyping()
	{
		await InitializeAsync();
		var name = "";
		for (var letter = 'a'; letter <= 'z'; letter++)
		{
			name += letter;
			await SetTextAsync($"mod test\n\nmain: fun -> i32\n{{\n\tval {name} = {name.Length}\n\tret missing\n}}\n");
		}
		
		await ReadUntilAsync(message => (string?)message["method"] == "textDocument/publishDiagnostics" &&
		                                (string?)message["params"]!["uri"] == SourceUri &&
		                                (int?)message["params"]!["version"] == documentVersion &&
		                                message["params"]!["diagnostics"] is JsonArray { Count: > 0 });
		
		Assert.Equal(Code($"val {name}: i32"), await HoverAsync(4, 6));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task NamesQuestionOperatorUses()
	{
		Assert.Contains("12:6:1 method", await ClassifyAsync("""
		                                                     mod test
		                                                     
		                                                     Holder[T: copy]: rec
		                                                     {
		                                                     	t: T
		                                                     
		                                                     	?: op(own self) -> T => self.t
		                                                     }
		                                                     
		                                                     main: fun -> i32
		                                                     {
		                                                     	val h = Holder(5)
		                                                     	ret h?
		                                                     }
		                                                     """));
		
		Assert.Equal(Code("?: op(own self) -> i32"), await HoverAsync(12, 6));
		var declaration = await DefinitionAsync(12, 6);
		Assert.Equal(6, (int)declaration!["range"]!["start"]!["line"]!);
		Assert.Equal(1, (int)declaration["range"]!["start"]!["character"]!);
		Assert.Equal(["12:6"], await UsagesAsync(6, 1, false));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task<List<string>> UsagesAsync(int line, int character, bool includeDeclaration)
	{
		var parameters = Position(line, character);
		parameters["textDocument"]!["uri"] = SourceUri;
		parameters["context"] = new JsonObject { ["includeDeclaration"] = includeDeclaration };
		var usages = (JsonArray)(await ReadResponseAsync(await RequestAsync("textDocument/references", parameters)))
			["result"]!;
		
		return usages.Select(static usage =>
		{
			Assert.EndsWith("main.ce", (string)usage!["uri"]!);
			var start = usage["range"]!["start"]!;
			return $"{(int)start["line"]!}:{(int)start["character"]!}";
		}).ToList();
	}
	
	[Fact]
	public async Task ListsRunnableFunctions()
	{
		await InitializeAsync();
		await OpenSourceAsync("mod test\n\nmain: fun -> i32 => 0\n\ndemo: pub fun\n{\n}\n\nhelper: fun\n{\n}\n\n" +
		                      "scaled: pub fun(factor: i32) -> i32 => factor\n\nflag: pub fun -> bool => true\n");
		
		var id = await RequestAsync("celvi/runnables",
			new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = SourceUri } });
		
		var runnables = (JsonArray)(await ReadResponseAsync(id))["result"]!;
		Assert.Equal(["test.main main 2:0", "test.demo 4:0"], runnables.Select(static runnable =>
			$"{(string)runnable!["name"]!}{((bool)runnable["main"]! ? " main" : "")} " +
			$"{(int)runnable["range"]!["start"]!["line"]!}:{(int)runnable["range"]!["start"]!["character"]!}"));
	}
	
	[Fact]
	public async Task FindsUsages()
	{
		await File.WriteAllTextAsync(SourcePath, NavigationSource, Token);
		await InitializeAsync();
		
		Assert.Equal(["8:16", "12:14"], await UsagesAsync(2, 2, false));
		Assert.Equal(["2:0", "8:16", "12:14"], await UsagesAsync(12, 16, true));
		Assert.Equal(["8:33", "8:43"], await UsagesAsync(8, 10, false));
		Assert.Equal(["8:39"], await UsagesAsync(4, 1, false));
		Assert.Equal(["13:5"], await UsagesAsync(8, 0, false));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task FindsUsagesInDocumentation()
	{
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\n/// Adds @[left], see @[add(Number, i32)].\n///\n/// @left The left side.\n" +
			"add: fun(left: Number, right: i32) -> i32 => left.value + right\n\nNumber: rec { value: i32 }\n\n" +
			"main: fun -> i32 => add(Number(1), 2)\n", Token);
		
		await InitializeAsync();
		Assert.Equal(["2:24", "5:0", "9:20"], await UsagesAsync(5, 1, true));
		Assert.Equal(["2:11", "4:5", "5:9", "5:45"], await UsagesAsync(2, 12, true));
		Assert.Equal(["2:28", "5:15", "7:0", "9:24"], await UsagesAsync(2, 30, true));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string DocumentedSource = """
	                                        mod test
	                                        
	                                        /// Moves a @[Point] by @[steps]. See @[scale(Point, i32)] and `@[code]`.
	                                        ///
	                                        /// @steps How far.
	                                        ///
	                                        ///   Never negative.
	                                        /// @ret A new point.
	                                        /// @panic If @[steps] is negative.
	                                        ///
	                                        /// ```celvi
	                                        /// move(origin, 2)
	                                        /// ```
	                                        /// Works on copies.
	                                        move: fun(point: Point, steps: i32) -> Point => point
	                                        
	                                        /// Scales once.
	                                        scale: fun(point: Point) {}
	                                        
	                                        /// Scales a point.
	                                        ///
	                                        /// @by How much.
	                                        scale: fun(point: Point, by: i32) {}
	                                        
	                                        /// A place.
	                                        Point: rec
	                                        {
	                                        	/// How far right, see @[Side.left].
	                                        	x: i32
	                                        	
	                                        	hidden: pvt i32
	                                        }
	                                        
	                                        Side: enum
	                                        {
	                                        	/// Not right.
	                                        	left
	                                        }
	                                        
	                                        main: fun -> i32
	                                        {
	                                        	CODE
	                                        	ret 0
	                                        }
	                                        
	                                        """;
	
	private async Task<JsonObject> CompleteDocumentedAsync(string replaced, string replacement, string? trigger = null)
	{
		var text = DocumentedSource.Replace(replaced, replacement).Replace("CODE", "");
		var offset = text.IndexOf('|');
		text = text.Remove(offset, 1);
		await SetTextAsync(text);
		var parameters = Position(text[..offset].Count(static c => c == '\n'),
			offset - (text.LastIndexOf('\n', offset - 1) + 1));
		
		parameters["textDocument"]!["uri"] = SourceUri;
		if (trigger is not null)
			parameters["context"] = new JsonObject { ["triggerKind"] = 2, ["triggerCharacter"] = trigger };
		
		return (JsonObject)(await ReadResponseAsync(await RequestAsync("textDocument/completion", parameters)))
			["result"]!;
	}
	
	[Theory]
	[InlineData("@[$|", "$", "]")]
	[InlineData("@[$tr|] and", null, "")]
	public async Task CompletesKeywordsInDocumentation(string replacement, string? trigger, string closer)
	{
		await InitializeAsync();
		var items = (JsonArray)(await CompleteDocumentedAsync("Scales once.", replacement, trigger))["items"]!;
		Assert.Equal(TokenType.KeywordNames.Order(StringComparer.Ordinal).Select(keyword => keyword + closer),
			items.Select(static item => (string)item!["insertText"]!));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task AnswersWithTheActionItWasAskedAbout()
	{
		await InitializeAsync();
		var action = new JsonObject { ["title"] = "Move" };
		var answer = await ReadResponseAsync(await RequestAsync("codeAction/resolve", (JsonObject)action.DeepClone()));
		Assert.Equal("Move", (string)answer["result"]!["title"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ShowsDocumentationInHovers()
	{
		await InitializeAsync();
		await SetTextAsync(DocumentedSource.Replace("CODE", ""));
		Assert.Equal($"""
		              {Code("move: fun(point: Point, steps: i32) -> Point")}
		              
		              ---
		              
		              Moves a [`Point`]({SourceUri}#L26,1) by `steps`. See [`scale(Point, i32)`]({SourceUri}#L23,1) and `@[code]`.
		              
		              **Parameters**
		              
		              - `steps`: How far.
		              
		                  Never negative.
		              
		              **Returns**
		              
		              A new point.
		              
		              **Panics**
		              
		              If `steps` is negative.
		              
		              ```celvi
		              move(origin, 2)
		              ```
		              Works on copies.
		              """.ReplaceLineEndings("\n"), await HoverAsync(14, 1));
		
		Assert.Equal($"{Code("steps: i32")}\n\n---\n\nHow far.\n\n  Never negative.", await HoverAsync(14, 26));
		Assert.StartsWith(Code("steps: i32"), await HoverAsync(4, 6));
		Assert.Equal($"{Code("Side.left = 0")}\n\n---\n\nNot right.", await HoverAsync(27, 32));
		Assert.Null(await AskAsync("textDocument/hover", 4, 14));
		
		var described = (await AskAsync("celvi/describe", 22, 1))!;
		Assert.Equal("scale: fun(point: Point, by: i32)", (string)described["text"]!);
		Assert.Equal("Scales a point.\n\n**Parameters**\n\n- `by`: How much.", (string)described["documentation"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task DescribesArgumentsAndCandidates()
	{
		await InitializeAsync();
		var text = DocumentedSource.Replace("CODE", "move(Point(1, 2), )");
		await SetTextAsync(text);
		var help = (await AskAsync("textDocument/signatureHelp", 41, 19))!;
		var parameters = (JsonArray)help["signatures"]![0]!["parameters"]!;
		Assert.Null(parameters[0]!["documentation"]);
		Assert.Equal("How far.\n\n  Never negative.", (string)parameters[1]!["documentation"]!["value"]!);
		
		var names = ItemsOf(await AskAsync("textDocument/completion", 41, 19));
		Assert.Equal("Moves a `Point` by `steps`. See `scale(Point, i32)` and `@[code]`.",
			(string)names["move"]["documentation"]!["value"]!);
		
		Assert.EndsWith("\n```\n\nScales once.", (string)names["scale"]["documentation"]!["value"]!);
		Assert.Null(names["main"]["documentation"]);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("Scales once.", "@|", "@", "point panic use")]
	[InlineData("@by How", "@b|", null, "point by panic use")]
	[InlineData("@steps How", "@|", "@", "point steps use")]
	[InlineData("Scales once.", "Not a label @|", "@", "")]
	[InlineData("Scales once.", "A sentence.|", ".", "")]
	[InlineData("Scales once.", "@[Side.|", ".", "left]")]
	[InlineData("Scales once.", "@[Side.|]", ".", "left")]
	[InlineData("Scales once.", "@[test.Side.|].", ".", "left")]
	[InlineData("CODE", "val place = @|", "@", "")]
	[InlineData("CODE", "val place = $|", "$", "")]
	[InlineData("Scales once.", "Costs $|", "$", "")]
	public async Task CompletesNamesInDocumentation(string replaced, string replacement, string? trigger,
		string expected)
	{
		await InitializeAsync();
		var items = (JsonArray)(await CompleteDocumentedAsync(replaced, replacement, trigger))["items"]!;
		Assert.Equal(expected, string.Join(' ', items.Select(static item =>
			(string?)item!["insertText"] ?? (string)item["label"]!)));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesOverloadsInDocumentation()
	{
		await InitializeAsync();
		var items = (JsonArray)(await CompleteDocumentedAsync("Scales once.", "@[|", "["))["items"]!;
		Assert.Equal(["point", "Point", "Side", "main", "move", "scale", "scale(Point)", "scale(Point, i32)"],
			items.Take(8).Select(static item => (string)item!["label"]!));
		
		Assert.Contains(items, static item => (string)item!["label"]! == "i32");
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LinksArgumentsOfFailedCalls()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         y: fun(a: i32) {}
		                                         y: fun(a: bool) {}
		                                         
		                                         Color: enum { red, green }
		                                         
		                                         P: rec
		                                         {
		                                         	x: i32
		                                         }
		                                         
		                                         main: fun -> i32
		                                         {
		                                         	val name = 2.5
		                                         	y(name)
		                                         	val p = P(1)
		                                         	p.missing(name)
		                                         	Color.nope(name)
		                                         	ret 0
		                                         }
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("val name: f64"), await HoverAsync(15, 3));
		var declaration = await DefinitionAsync(15, 3);
		Assert.Equal(14, (int)declaration!["range"]!["start"]!["line"]!);
		Assert.Equal(5, (int)declaration["range"]!["start"]!["character"]!);
		Assert.Equal(Code("val p: P"), await HoverAsync(17, 1));
		Assert.Equal(Code("val name: f64"), await HoverAsync(17, 11));
		Assert.Equal(Code("val name: f64"), await HoverAsync(18, 12));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesNamesInTheOpenText()
	{
		await File.WriteAllTextAsync(SourcePath, NavigationSource, Token);
		Assert.Equal(
		[
			"0:0:3 keyword",
			"0:4:4 namespace",
			"2:0:5 struct declaration",
			"2:7:3 keyword",
			"4:1:1 property declaration",
			"4:4:3 keyword defaultLibrary",
			"5:1:1 property declaration",
			"5:4:3 keyword defaultLibrary",
			"8:0:5 function declaration",
			"8:11:5 parameter declaration",
			"8:18:5 struct",
			"8:28:3 keyword defaultLibrary",
			"8:35:5 parameter",
			"8:41:1 property",
			"8:45:5 parameter",
			"8:51:1 property",
			"10:0:4 function declaration",
			"10:13:3 keyword defaultLibrary",
			"12:5:6 variable declaration readonly",
			"12:14:5 struct",
			"13:5:5 function",
			"13:11:6 variable readonly"
		], await ClassifyAsync(NavigationSource.Replace("sum", "total")));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string ModulePathSource = """
	                                        mod test
	                                        
	                                        use game.geometry.area
	                                        use game.geometry.[Shape, limit]
	                                        
	                                        k: fun(z: i32) -> i32
	                                        {
	                                        	ret area(limit) + z.max
	                                        }
	                                        
	                                        """;
	
	private async Task WriteGeometryAsync() =>
		await File.WriteAllTextAsync(Path.Combine(_directory, "geometry.ce"), """
		                                                                      mod game.geometry
		                                                                      
		                                                                      area: pub fun(side: i32) -> i32 => side * side
		                                                                      Shape: pub rec
		                                                                      {
		                                                                      	side: i32
		                                                                      }
		                                                                      
		                                                                      limit: pub val i32 = 3
		                                                                      
		                                                                      """, Token);
	
	[Fact]
	public async Task ClassifiesModulePathsAndImports()
	{
		await WriteGeometryAsync();
		await File.WriteAllTextAsync(SourcePath, ModulePathSource, Token);
		var tokens = await ClassifyAsync(ModulePathSource);
		Assert.Contains("0:4:4 namespace", tokens);
		Assert.Contains("2:4:4 namespace", tokens);
		Assert.Contains("2:9:8 namespace", tokens);
		Assert.Contains("2:18:4 function", tokens);
		Assert.Contains("3:19:5 struct", tokens);
		Assert.Contains("3:26:5 variable readonly static", tokens);
		Assert.Contains("7:5:4 function", tokens);
		Assert.Contains("7:10:5 variable readonly static", tokens);
		Assert.Contains("7:19:1 parameter", tokens);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversModulePathsAndImports()
	{
		await WriteGeometryAsync();
		await File.WriteAllTextAsync(SourcePath, ModulePathSource, Token);
		await InitializeAsync();
		Assert.Equal(Code("mod test"), await HoverAsync(0, 5));
		Assert.Equal(Code("mod game"), await HoverAsync(2, 5));
		Assert.Equal(Code("mod game.geometry"), await HoverAsync(2, 12));
		Assert.Equal(Code("area: fun(side: i32) -> i32"), await HoverAsync(2, 20));
		Assert.Equal(Code("Shape: rec"), await HoverAsync(3, 21));
		Assert.Equal(Code("limit: val i32"), await HoverAsync(3, 28));
		Assert.Equal(Code("z: i32"), await HoverAsync(7, 19));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesTypesWithBrokenOrMissingBodies()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 A: rec
		                                 {
		                                 	x: i32
		                                 	
		                                 	+: op(a: A, b: A) -> A = a
		                                 }
		                                 
		                                 B: rec
		                                 
		                                 main: fun -> i32 => A(1).x
		                                 
		                                 """);
		
		Assert.Contains("2:0:1 struct declaration", tokens);
		Assert.Contains("4:1:1 property declaration", tokens);
		Assert.Contains("9:0:1 struct declaration", tokens);
		Assert.Contains("11:20:1 struct", tokens);
		Assert.Contains("11:25:1 property", tokens);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesDeclarationsBeingTyped()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 ext
		                                 {
		                                 	hook: fun(data: ptr[u8], lo) -> never
		                                 }
		                                 
		                                 panic: pub op(location: str) -> never => hook(location.data, location.byteLengt)
		                                 
		                                 Point: rec
		                                 {
		                                 	x: i32
		                                 	scale: fun(self, factor) -> i32 => self.x
		                                 }
		                                 
		                                 main: fun -> i32 => Point(1).scale(2)
		                                 
		                                 """);
		
		Assert.Contains("4:1:4 function declaration", tokens);
		Assert.Contains("4:26:2 parameter declaration", tokens);
		Assert.Contains("7:41:4 function", tokens);
		Assert.Contains("7:46:8 parameter", tokens);
		Assert.Contains("7:55:4 property accessor", tokens);
		Assert.Contains("7:61:8 parameter", tokens);
		Assert.Contains("12:18:6 parameter declaration", tokens);
		Assert.Contains("12:41:1 property", tokens);
		Assert.Contains("15:29:5 method", tokens);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesOperatorsConstantsAndTypeArguments()
	{
		Assert.Equal(
		[
			"0:0:3 keyword",
			"0:4:4 namespace",
			"2:0:3 struct declaration",
			"2:4:1 typeParameter declaration",
			"2:7:4 keyword",
			"2:14:3 keyword",
			"4:1:1 property declaration",
			"4:4:1 typeParameter",
			"5:1:1 method declaration",
			"5:4:2 keyword",
			"5:7:1 parameter declaration",
			"5:10:3 struct",
			"5:14:1 typeParameter",
			"5:18:1 parameter declaration",
			"5:21:3 struct",
			"5:25:1 typeParameter",
			"5:32:1 typeParameter",
			"5:37:1 parameter",
			"5:39:1 property",
			"8:0:5 variable declaration readonly static",
			"8:13:3 keyword defaultLibrary",
			"10:0:4 function declaration",
			"10:13:3 keyword defaultLibrary",
			"12:7:5 variable declaration readonly static",
			"13:5:4 variable declaration",
			"13:11:5 keyword defaultLibrary",
			"13:17:4 keyword defaultLibrary",
			"14:5:1 variable declaration readonly",
			"14:9:3 struct",
			"14:13:3 keyword defaultLibrary",
			"14:18:3 keyword defaultLibrary",
			"14:22:5 variable readonly static",
			"15:5:1 variable declaration readonly",
			"15:9:1 variable readonly",
			"15:11:1 method",
			"15:13:1 variable readonly",
			"16:5:5 variable readonly static"
		], await ClassifyAsync("""
		                       mod test
		                       
		                       Vec[T: copy]: rec
		                       {
		                       	x: T
		                       	+: op(a: Vec[T], b: Vec[T]) -> T => a.x
		                       }
		                       
		                       limit: const i32 = 4
		                       
		                       main: fun -> i32
		                       {
		                       	const count = 3
		                       	var name: array[char, 20] = undef
		                       	val a = Vec[i64](i64(count))
		                       	val b = a + a
		                       	ret limit
		                       }
		                       
		                       """));
		
		Assert.Equal(Code("+: op(a: Vec[i64], b: Vec[i64]) -> i64"), await HoverAsync(15, 11));
		Assert.Equal(Code("const count: i32 = 3"), await HoverAsync(14, 22));
		Assert.Equal(Code("char"), await HoverAsync(13, 17));
		Assert.Equal(["15:11"], await UsagesAsync(5, 1, false));
		
		var operation = await DefinitionAsync(15, 11);
		Assert.Equal(5, (int)operation!["range"]!["start"]!["line"]!);
		Assert.Equal(1, (int)operation["range"]!["start"]!["character"]!);
		
		var parameter = await DefinitionAsync(4, 4);
		Assert.Equal(2, (int)parameter!["range"]!["start"]!["line"]!);
		Assert.Equal(4, (int)parameter["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task<List<string>> ClassifyAsync(string text, string? uri = null, string languageId = "celvi")
	{
		uri ??= SourceUri;
		var legend = (await InitializeAsync())["semanticTokensProvider"]!["legend"]!;
		var types = ((JsonArray)legend["tokenTypes"]!).Select(static type => (string)type!).ToArray();
		var modifiers = ((JsonArray)legend["tokenModifiers"]!).Select(static modifier => (string)modifier!).ToArray();
		
		await NotifyAsync("textDocument/didOpen", new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["uri"] = uri,
				["languageId"] = languageId,
				["version"] = 1,
				["text"] = text
			}
		});
		
		var id = await RequestAsync("textDocument/semanticTokens/full",
			new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
		
		var data = ((JsonArray)(await ReadResponseAsync(id))["result"]!["data"]!).Select(static n => (int)n!).ToArray();
		var (line, character) = (0, 0);
		var tokens = new List<string>();
		for (var i = 0; i < data.Length; i += 5)
		{
			character = data[i] == 0 ? character + data[i + 1] : data[i + 1];
			line += data[i];
			var flags = data[i + 4];
			var applied = modifiers.Where((_, bit) => (flags & (1 << bit)) != 0);
			tokens.Add(string.Join(' ', [$"{line}:{character}:{data[i + 2]}", types[data[i + 3]], ..applied]));
		}
		
		return tokens;
	}
	
	[Fact]
	public async Task ClassifiesNamesTheScannerAccepts()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 main: fun -> i32
		                                 {
		                                 	val a‿b = 3
		                                 	val Ⅻ = 12
		                                 	val ext = 4
		                                 	ret a‿b + Ⅻ + ext
		                                 }
		                                 
		                                 """);
		
		Assert.Contains("4:5:3 variable declaration readonly", tokens);
		Assert.Contains("5:5:1 variable declaration readonly", tokens);
		Assert.Contains("6:5:3 variable declaration readonly", tokens);
		Assert.Contains("7:5:3 variable readonly", tokens);
		Assert.Contains("7:11:1 variable readonly", tokens);
		Assert.Contains("7:15:3 variable readonly", tokens);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("title: const str = \"a\"\nbanner: const str = \"{title}!\" + title", "3:22:5 variable readonly static",
		"3:33:5 variable readonly static")]
	[InlineData("stop: fun -> never => panic", "2:13:5 keyword defaultLibrary")]
	[InlineData("run: fun(a: imm[i32]) -> i32 => atomic acquire *a", "2:39:7 keyword")]
	[InlineData("run: fun when windows || !windows => ret", "2:14:7 keyword", "2:26:7 keyword")]
	[InlineData("run: fun\n{\n\touter: loop\n\t\tbreak outer\n}", "4:1:5 label declaration", "5:8:5 label")]
	[InlineData("run: fun -> usize => sizeOf(ptr[array[u8, 4]])", "2:28:3 keyword defaultLibrary",
		"2:32:5 keyword defaultLibrary")]
	[InlineData("run: fun\n{\n\tconst n = 2\n\tvar a: array[u8, n + 1] = undef\n}", "5:18:1 variable readonly static")]
	[InlineData("run[const n: usize]: fun\n{\n\tconst m = n\n\tvar a: array[u8, m]\n}",
		"5:18:1 variable readonly static")]
	[InlineData("Kind: enum\n{\n\tlow\n}\n\nrun: fun(k: Kind) -> bool => k is Kind.low", "7:34:4 enum",
		"7:39:3 enumMember")]
	[InlineData("A: rec\n{\n\tx: i32\n}\n\nrun: fun(a: A) -> str => nameOf(a.x)", "7:32:1 parameter",
		"7:34:1 property")]
	[InlineData("A: trait\n{\n\tx: prop i32\n\t{\n\t\tget(self)\n\t\tset(mut self, value)\n\t}\n}",
		"7:16:5 parameter declaration")]
	[InlineData("array[T, const n: usize]: impl\n{\n\tfirst: fun(self) -> usize => n\n}",
		"2:0:5 keyword defaultLibrary")]
	[InlineData("A: rec\n{\n\t[]: op(self, i: i32) -> i32 => i\n\t-: op(a: A, b: A) -> i32 => 1\n}\n\n" +
	            "run: fun(a: A) -> i32 => A.-(a, a)", "4:1:2 method declaration", "8:27:1 method")]
	public async Task ClassifiesNamesInEveryPosition(string declarations, params string[] expected)
	{
		var tokens = await ClassifyAsync($"mod test\n\n{declarations}\n");
		foreach (var token in expected)
			Assert.Contains(token, tokens);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesNamesInDocumentation()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 /// Adds @[left], see @[Box.+], @[Box.new] and @nothing; @[$true] or @[$copy].
		                                 ///
		                                 /// @left The left side.
		                                 /// @ret The sum.
		                                 add: fun(left: i32) -> i32 => left
		                                 
		                                 Box: rec
		                                 {
		                                 	+: op(a: Box, b: Box) -> Box => a
		                                 	new: op {}
		                                 }
		                                 
		                                 """);
		
		Assert.Equal(
		[
			"2:9:2 documentationTag", "2:11:4 parameter documentation", "2:15:1 documentationTag",
			"2:22:2 documentationTag", "2:24:3 struct documentation", "2:28:1 method documentation",
			"2:29:1 documentationTag", "2:32:2 documentationTag", "2:34:3 struct documentation",
			"2:38:3 method documentation", "2:41:1 documentationTag", "2:57:3 documentationTag",
			"2:60:4 keyword documentation", "2:64:1 documentationTag", "2:69:3 documentationTag",
			"2:72:4 keyword documentation", "2:76:1 documentationTag", "4:4:1 documentationTag",
			"4:5:4 parameter documentation", "5:4:4 documentationTag"
		], tokens.Where(static token => token[0] is '2' or '4' or '5' && token[1] == ':'));
	}
	
	[Fact]
	public async Task ClassifiesContextualKeywordsTheParserReads()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 pub ext
		                                 {
		                                 	puts: fun(text: cstr) -> i32
		                                 }
		                                 
		                                 Meters: rec
		                                 {
		                                 	value: i32
		                                 
		                                 	as: op(self) -> i32 => self.value
		                                 
		                                 	doubled: prop i32
		                                 	{
		                                 		get(self) => self.value * 2
		                                 		pvt set(mut self, value)
		                                 		{
		                                 			self.value = value / 2
		                                 		}
		                                 	}
		                                 }
		                                 
		                                 Show: trait
		                                 {
		                                 	show: fun(self) -> i32
		                                 }
		                                 
		                                 Meters: impl Show
		                                 {
		                                 	show: fun(self) -> i32 => self.value
		                                 }
		                                 
		                                 main: fun -> i32
		                                 {
		                                 	val set = Meters(3)
		                                 	puts("hi")
		                                 	ret i32(set)
		                                 }
		                                 
		                                 mod: fun -> i32 => 2
		                                 
		                                 """);
		
		Assert.Equal(
		[
			"0:0:3 keyword", "2:0:3 keyword", "2:4:3 keyword", "7:8:3 keyword", "11:1:2 keyword", "11:5:2 keyword",
			"13:10:4 keyword", "15:2:3 keyword", "16:2:3 keyword", "16:6:3 keyword", "23:6:5 keyword",
			"28:8:4 keyword"
		], tokens.Where(static token => token.EndsWith(" keyword")));
		
		Assert.Contains("4:17:4 keyword defaultLibrary", tokens);
		Assert.Contains("37:5:3 keyword defaultLibrary", tokens);
		Assert.Contains("35:5:3 variable declaration readonly", tokens);
		Assert.Contains("37:9:3 variable readonly", tokens);
		Assert.Contains("40:0:3 function declaration", tokens);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesProjectSettingsByTable()
	{
		const string project = """"
		                       OutputType = "Executable"
		                       "CelviVersion" = "0.1.0"
		                       Path = "x"
		                       Flags = { Path = true, When = false }
		                       Notes = """
		                       OutputType = "no"
		                       """
		                       ProjectReferences = [{ Path = "../lib", Alias = "l" }]
		                       
		                       [When.release]
		                       DebugInfo = false
		                       Flags = { fast = true }
		                       
		                       [When."debug && windows".Flags]
		                       Path = true
		                       
		                       [[ProjectReferences]]
		                       Path = "../a"
		                       
		                       [[When.debug.ProjectReferences]]
		                       Alias = "b"
		                       
		                       """";
		
		var lines = project.Split('\n');
		var settings = (await ClassifyAsync(project, UriOf(ProjectPath), "celvi-project"))
			.Select(static token => token.Split(' ', ':'))
			.Select(parts => lines[int.Parse(parts[0])].Substring(int.Parse(parts[1]), int.Parse(parts[2])));
		
		Assert.Equal(
		[
			"OutputType", "\"CelviVersion\"", "Flags", "ProjectReferences", "Path", "Alias", "When", "DebugInfo",
			"Flags", "When", "Flags", "ProjectReferences", "Path", "When", "ProjectReferences", "Alias"
		], settings);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task NamesDereferencesAndRecordKinds()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Point: rec
		                                 {
		                                 	x: i32
		                                 }
		                                 
		                                 Box: rec
		                                 {
		                                 	inner: Point
		                                 
		                                 	*: op(self) -> imm[Point] => @self.inner
		                                 }
		                                 
		                                 View: rec
		                                 {
		                                 	point: imm[Point]
		                                 }
		                                 
		                                 Color: enum
		                                 {
		                                 	red
		                                 	green
		                                 }
		                                 
		                                 main: fun -> i32
		                                 {
		                                 	val b = Box(Point(2))
		                                 	val p = Point(1)
		                                 	val v = View(@p)
		                                 	val c = Color.red
		                                 	ret b.x + v.point.x
		                                 }
		                                 
		                                 Handle: own rec
		                                 {
		                                 	id: i32
		                                 
		                                 	drop: op { }
		                                 }
		                                 
		                                 Owner: own rec
		                                 {
		                                 	handle: Handle
		                                 }
		                                 
		                                 Holder[T]: rec
		                                 {
		                                 	value: T
		                                 }
		                                 
		                                 keep: fun(held: Holder[Handle]) -> i32 => held.value.id
		                                 
		                                 Slot: own enum
		                                 {
		                                 	empty
		                                 	full(handle: Handle)
		                                 }
		                                 
		                                 """);
		
		Assert.Contains("2:0:5 struct declaration", tokens);
		Assert.Contains("14:0:4 struct declaration", tokens);
		Assert.Contains("34:0:6 struct declaration own", tokens);
		Assert.Contains("41:0:5 struct declaration own", tokens);
		Assert.Contains("43:9:6 struct own", tokens);
		Assert.Contains("51:16:6 struct", tokens);
		Assert.Contains("51:23:6 struct own", tokens);
		Assert.Contains("53:0:4 enum declaration own", tokens);
		Assert.Contains("19:0:5 enum declaration", tokens);
		Assert.Contains("31:5:1 variable readonly", tokens);
		Assert.Contains("31:6:1 method", tokens);
		Assert.Contains("31:11:1 variable readonly", tokens);
		Assert.DoesNotContain(tokens, static token => token.StartsWith("31:12:1 "));
		
		Assert.Equal(Code("*: op(self) -> imm[Point]"), await HoverAsync(31, 6));
		Assert.Equal(Code("val b: Box"), await HoverAsync(31, 5));
		Assert.Equal(Code("View: rec"), await HoverAsync(29, 9));
		
		var dereference = await DefinitionAsync(31, 6);
		Assert.Equal(11, (int)dereference!["range"]!["start"]!["line"]!);
		Assert.Equal(1, (int)dereference["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversVariablesAsDeclared()
	{
		const string source = """
		                      mod test
		                      
		                      Point: rec
		                      {
		                      	x: i32
		                      }
		                      
		                      Box: rec
		                      {
		                      	inner: Point
		                      
		                      	*: op(self) -> imm[Point] => @self.inner
		                      }
		                      
		                      g: fun(x: imm[Point], y: ptr[Point], z: Point) -> i32 => x.x + y.x + z.x
		                      
		                      main: fun -> i32
		                      {
		                      	var points = [Point(1), Point(2)]
		                      	for @point in points
		                      	{
		                      		val c = Box(*point)
		                      		val n = *c
		                      		val f = fun(w: imm[Point]) -> i32 => w.x
		                      	}
		                      
		                      	for @point in points
		                      		point.x = point.x + 1
		                      
		                      	ret 0
		                      }
		                      
		                      """;
		
		await File.WriteAllTextAsync(SourcePath, source, Token);
		await InitializeAsync();
		Assert.Equal(Code("y: ptr[Point]"), await HoverAsync(14, 63));
		Assert.Equal(Code("z: Point"), await HoverAsync(14, 69));
		Assert.Equal(Code("val point: ptr[Point]"), await HoverAsync(19, 8));
		Assert.Equal(Code("val point: ptr[Point]"), await HoverAsync(21, 16));
		Assert.Equal(Code("val c: Box"), await HoverAsync(22, 11));
		Assert.Equal(Code("*: op(self) -> imm[Point]"), await HoverAsync(22, 10));
		Assert.Equal(Code("w: imm[Point]"), await HoverAsync(23, 14));
		Assert.Equal(Code("val point: ptr[Point]"), await HoverAsync(27, 3));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversLoopIndices()
	{
		const string source = """
		                      mod test
		                      
		                      takeSize: fun(value: usize) -> usize => value
		                      
		                      main: fun -> i32
		                      {
		                      	for item, i in [1, 2]
		                      		takeSize(i)
		                      
		                      	for item, j in [1, 2]
		                      		item + j
		                      
		                      	ret 0
		                      }
		                      
		                      """;
		
		await File.WriteAllTextAsync(SourcePath, source, Token);
		await InitializeAsync();
		Assert.Equal(Code("val i: usize"), await HoverAsync(6, 12));
		Assert.Equal(Code("val i: usize"), await HoverAsync(7, 11));
		Assert.Equal(Code("val j: i32"), await HoverAsync(10, 9));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task FadesUnreachableCode()
	{
		await InitializeAsync();
		await NotifyAsync("textDocument/didOpen", new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["uri"] = SourceUri,
				["languageId"] = "celvi",
				["version"] = 1,
				["text"] = """
				           mod test
				           
				           main: fun -> i32
				           {
				           	ret 0
				           	val unused = 1
				           	ret unused
				           }
				           
				           """
			}
		});
		
		var published = await ReadDiagnosticsAsync(static diagnostics => diagnostics.Count > 0);
		var diagnostics = (JsonArray)published["params"]!["diagnostics"]!;
		Assert.Equal(2, diagnostics.Count);
		
		var warning = diagnostics.Single(static diagnostic => (int)diagnostic!["severity"]! == 2)!;
		Assert.Equal(5, (int)warning["range"]!["start"]!["line"]!);
		Assert.Equal(1, (int)warning["range"]!["end"]!["character"]!);
		
		var faded = diagnostics.Single(static diagnostic => (int)diagnostic!["severity"]! == 4)!;
		Assert.Equal(1, (int)faded["tags"]![0]!);
		Assert.Equal(5, (int)faded["range"]!["start"]!["line"]!);
		Assert.Equal(1, (int)faded["range"]!["start"]!["character"]!);
		Assert.Equal(6, (int)faded["range"]!["end"]!["line"]!);
		Assert.Equal(11, (int)faded["range"]!["end"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ReadsEditorUris()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Equal(@"c:\Users\a b\main.ce", Protocol.ToPath("file:///c%3A/Users/a%20b/main.ce"));
			Assert.Equal(@"\\server\share\main.ce", Protocol.ToPath("file://server/share/main.ce"));
		}
		else
			Assert.Equal("/home/a b/main.ce", Protocol.ToPath("file:///home/a%20b/main.ce"));
		
		await InitializeAsync();
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RejectsUnknownRequests()
	{
		await InitializeAsync();
		var response = await ReadResponseAsync(await RequestAsync("textDocument/unknown", new JsonObject()));
		Assert.Equal(-32601, (int)response["error"]!["code"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string CompletionSource = """
	                                        mod test
	                                        
	                                        Point: rec
	                                        {
	                                        	x: i32
	                                        
	                                        	length: fun(self) -> i32 => self.x
	                                        	shift: fun(mut self, by: i32) => self.x = self.x + by
	                                        }
	                                        
	                                        scale: fun(target: ptr[Point], factor: i32) => target.x = target.x * factor
	                                        scale: fun(target: ptr[Point], by: Point) => target.x = target.x * by.x
	                                        move: fun(target: ptr[Point], offset: Point) => target.x = offset.x
	                                        twice: fun(value: i32) -> i32 => value * 2
	                                        apply: fun(f: fun[i32 -> i32], value: i32) -> i32 => f(value)
	                                        
	                                        main: fun -> i32
	                                        {
	                                        	var p = Point(1)
	                                        	val q = Point(2)
	                                        	CURSOR
	                                        	ret 0
	                                        }
	                                        
	                                        """;
	
	private int documentVersion;
	
	private async Task SetTextAsync(string text)
	{
		documentVersion++;
		if (documentVersion == 1)
			await NotifyAsync("textDocument/didOpen", new JsonObject
			{
				["textDocument"] = new JsonObject
				{
					["uri"] = SourceUri,
					["languageId"] = "celvi",
					["version"] = documentVersion,
					["text"] = text
				}
			});
		else
			await NotifyAsync("textDocument/didChange", new JsonObject
			{
				["textDocument"] = new JsonObject { ["uri"] = SourceUri, ["version"] = documentVersion },
				["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text })
			});
	}
	
	private async Task<JsonNode?> AskAtCursorAsync(string method, string line)
	{
		var text = CompletionSource.Replace("CURSOR", line);
		var offset = text.IndexOf('|');
		text = text.Remove(offset, 1);
		await SetTextAsync(text);
		var lineNumber = text[..offset].Count(static c => c == '\n');
		return await AskAsync(method, lineNumber, offset - (text.LastIndexOf('\n', offset - 1) + 1));
	}
	
	private static Dictionary<string, JsonNode> ItemsOf(JsonNode? list) => ((JsonArray)list!["items"]!)
		.ToDictionary(static item => (string)item!["label"]!, static item => item!);
	
	[Fact]
	public async Task CompletesNamesMembersAndTypes()
	{
		await InitializeAsync();
		
		var names = ItemsOf(await AskAtCursorAsync("textDocument/completion", "|"));
		Assert.Equal("var p: Point", (string)names["p"]["detail"]!);
		Assert.Equal("move(${1}, ${2})$0", (string)names["move"]["insertText"]!);
		Assert.Equal("scale(${1}, ${2})$0", (string)names["scale"]["insertText"]!);
		Assert.EndsWith("(+1 overload)", (string)names["scale"]["detail"]!);
		Assert.Equal(": var Point", (string)names["p"]["labelDetails"]!["detail"]!);
		Assert.Equal("+1 overload", (string)names["scale"]["labelDetails"]!["description"]!);
		Assert.StartsWith(": fun(", (string)names["scale"]["labelDetails"]!["detail"]!);
		Assert.Equal("twice(${1})$0", (string)names["twice"]["insertText"]!);
		Assert.Contains("val", names.Keys);
		Assert.Contains("Point", names.Keys);
		
		var members = ItemsOf(await AskAtCursorAsync("textDocument/completion", "p.|"));
		Assert.Equal(["length", "shift", "x"], members.Keys.Order());
		Assert.Equal("length()$0", (string)members["length"]["insertText"]!);
		Assert.Equal("shift(${1})$0", (string)members["shift"]["insertText"]!);
		
		var values = ItemsOf(await AskAtCursorAsync("textDocument/completion", "val r = apply(tw|, 1)"));
		Assert.Equal("twice", (string)values["twice"]["insertText"]!);
		
		var called = ItemsOf(await AskAtCursorAsync("textDocument/completion", "val r = tw|(1)"));
		Assert.Equal("twice", (string)called["twice"]["insertText"]!);
		
		var inside = ItemsOf(await AskAtCursorAsync("textDocument/completion", "val r = tw|ice(1)"));
		Assert.Equal("twice", (string)inside["twice"]["insertText"]!);
		
		var types = ItemsOf(await AskAtCursorAsync("textDocument/completion", "val v: |"));
		Assert.Contains("Point", types.Keys);
		Assert.Contains("i32", types.Keys);
		Assert.DoesNotContain("p", types.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesBelowBrokenLines()
	{
		await InitializeAsync();
		var members = ItemsOf(await AskAtCursorAsync("textDocument/completion", "val broken = )\n\tp.|"));
		Assert.Equal(["length", "shift", "x"], members.Keys.Order());
		
		var looped = ItemsOf(await AskAtCursorAsync("textDocument/completion",
			"while p.x < 2 // match retries\n\t{\n\t\tp.|\n\t}"));
		
		Assert.Equal(["length", "shift", "x"], looped.Keys.Order());
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesBuiltInMembersInFailedCalls()
	{
		await InitializeAsync();
		await SetTextAsync("""
		                   mod test
		                   
		                   ext
		                   {
		                   	hook: fun(data: ptr[u8], length: usize) -> never
		                   }
		                   
		                   panic: pub op(location: str) -> never => hook(location.data, location.)
		                   
		                   """);
		
		var members = ItemsOf(await AskAsync("textDocument/completion", 7, 70));
		Assert.Equal(["byteLength", "data"], members.Keys.Order());
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task OffersKeywordsByPlace()
	{
		await InitializeAsync();
		Assert.Contains("ret", ItemsOf(await AskAtCursorAsync("textDocument/completion", "|")).Keys);
		
		var expression = ItemsOf(await AskAtCursorAsync("textDocument/completion", "val r = |"));
		Assert.Contains("true", expression.Keys);
		Assert.DoesNotContain("ret", expression.Keys);
		
		await SetTextAsync("mod test\n\nhelper: \n\nmain: fun -> i32 => 0\n");
		var declaration = ItemsOf(await AskAsync("textDocument/completion", 2, 8));
		Assert.Contains("fun", declaration.Keys);
		Assert.Contains("pub", declaration.Keys);
		Assert.DoesNotContain("use", declaration.Keys);
		
		await SetTextAsync("mod test\n\n\n\nmain: fun -> i32 => 0\n");
		var topLevel = ItemsOf(await AskAsync("textDocument/completion", 2, 0));
		Assert.Contains("use", topLevel.Keys);
		Assert.DoesNotContain("ret", topLevel.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HelpsWithSignatures()
	{
		await InitializeAsync();
		
		var overloads = await AskAtCursorAsync("textDocument/signatureHelp", "scale(@p, |)");
		Assert.Equal(1, (int)overloads!["activeParameter"]!);
		Assert.Equal(
		[
			"scale: fun(target: ptr[Point], factor: i32)",
			"scale: fun(target: ptr[Point], by: Point)"
		], ((JsonArray)overloads["signatures"]!).Select(static signature => (string)signature!["label"]!));
		
		var commented = await AskAtCursorAsync("textDocument/signatureHelp", "scale(/* ), */ @p, |)");
		Assert.Equal(1, (int)commented!["activeParameter"]!);
		
		var method = await AskAtCursorAsync("textDocument/signatureHelp", "p.shift(|)");
		var signature = Assert.Single((JsonArray)method!["signatures"]!)!;
		Assert.Equal("shift: fun(by: i32)", (string)signature["label"]!);
		Assert.Equal(11, (int)signature["parameters"]![0]!["label"]![0]!);
		
		var unclosed = await AskAtCursorAsync("textDocument/signatureHelp", "scale(@p, |");
		Assert.Equal(1, (int)unclosed!["activeParameter"]!);
		Assert.Equal(2, ((JsonArray)unclosed["signatures"]!).Count);
		
		var nested = await AskAtCursorAsync("textDocument/signatureHelp", "scale(@p, twice(|))");
		var inner = Assert.Single((JsonArray)nested!["signatures"]!)!;
		Assert.Equal("twice: fun(value: i32) -> i32", (string)inner["label"]!);
		Assert.Equal(0, (int)nested["activeParameter"]!);
		
		Assert.Null(await AskAtCursorAsync("textDocument/signatureHelp", "scale(@p, 1)|"));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task NamesTheGlobalsADebuggerStopCanSee()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "app.ce"), """
		                                                                 mod app
		                                                                 
		                                                                 counter: pub var i32 = 1
		                                                                 hidden: var i32 = 2
		                                                                 
		                                                                 Owner: pub rec
		                                                                 {
		                                                                 	value: i32
		                                                                 	made: var i32 = 0
		                                                                 }
		                                                                 
		                                                                 """, Token);
		
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         use app.counter
		                                         use app.Owner
		                                         
		                                         local: var i32 = 4
		                                         
		                                         main: fun -> i32
		                                         {
		                                         	val before = counter + local
		                                         	ret before + Owner.made
		                                         }
		                                         
		                                         peek: fun(owner: Owner) -> i32 => owner.value
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		var visible = ((JsonArray)(await AskAsync("celvi/visibleGlobals", 9, 0))!)
			.Select(static global => $"{global!["name"]} {global["debugName"]}")
			.Order(StringComparer.Ordinal);
		
		Assert.Equal(["counter app::counter", "local test::local"], visible);
		var made = await AskAsync("celvi/valueAt", 10, 20);
		Assert.Equal("app::Owner::made", (string?)made?["global"]?["debugName"]);
		Assert.Equal(20, (int)made!["range"]!["start"]!["character"]!);
		Assert.Equal("app::counter", (string?)(await AskAsync("celvi/valueAt", 9, 14))?["global"]?["debugName"]);
		
		var before = await AskAsync("celvi/valueAt", 10, 6);
		Assert.Null(before?["global"]);
		Assert.Equal(5, (int)before!["range"]!["start"]!["character"]!);
		Assert.Null(await AskAsync("celvi/valueAt", 10, 15));
		Assert.Equal(34, (int)(await AskAsync("celvi/valueAt", 13, 40))!["range"]!["start"]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesUsePaths()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "physics.ce"), """
		                                                                     mod game.physics
		                                                                     
		                                                                     step: pub fun -> i32 => 1
		                                                                     Body: pub rec
		                                                                     {
		                                                                     	mass: i32
		                                                                     }
		                                                                     
		                                                                     """, Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "solver.ce"), "mod game.physics.solver\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "geometry.ce"), "mod game.geometry\n", Token);
		await InitializeAsync();
		
		async Task<IEnumerable<string>> CompleteUseAsync(string path)
		{
			var text = $"mod test\n\nuse {path}\n\nmain: fun -> i32 => 0\n";
			await SetTextAsync(text);
			var list = await AskAsync("textDocument/completion", 2, 4 + path.Length);
			return ((JsonArray)list!["items"]!).Select(static item => item!)
				.OrderBy(static item => (string)item["sortText"]!, StringComparer.Ordinal)
				.Select(static item => (string)item["label"]!);
		}
		
		Assert.Equal(["game", "test"], await CompleteUseAsync(""));
		Assert.Equal(["geometry", "physics"], await CompleteUseAsync("game."));
		Assert.Equal(["solver", "Body", "step"], await CompleteUseAsync("game.physics."));
		Assert.Equal(["solver", "Body"], await CompleteUseAsync("game.physics.[step, "));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task WriteImportableModulesAsync()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "geometry.ce"), """
		                                                                      mod game.geometry
		                                                                      
		                                                                      area: fun -> i32 => 1
		                                                                      corner: mod fun -> i32 => 2
		                                                                      Shape: rec
		                                                                      {
		                                                                      	size: i32
		                                                                      }
		                                                                      
		                                                                      """, Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "physics.ce"), """
		                                                                     mod game.physics
		                                                                     
		                                                                     step: fun -> i32 => 1
		                                                                     drift: fun -> i32 => 2
		                                                                     wind: fun -> i32 => 3
		                                                                     zoom: fun -> i32 => 4
		                                                                     
		                                                                     """, Token);
		
		var libraryDirectory = Path.Combine(_directory, "lib");
		Directory.CreateDirectory(libraryDirectory);
		await File.WriteAllTextAsync(Path.Combine(libraryDirectory, "lib.celp"),
			"OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(libraryDirectory, "util.ce"),
			"mod util\n\nclamp: pub fun -> i32 => 0\nsecret: fun -> i32 => 0\n", Token);
		
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n\n[[ProjectReferences]]\nPath = 'lib/lib.celp'\n",
			Token);
	}
	
	private async Task<Dictionary<string, JsonNode>> CompleteInAsync(string text, string newline = "\n")
	{
		text = text.ReplaceLineEndings(newline);
		var offset = text.IndexOf('|');
		text = text.Remove(offset, 1);
		await SetTextAsync(text);
		var lineStart = text.LastIndexOf('\n', offset - 1) + 1;
		return ItemsOf(await AskAsync("textDocument/completion", text[..offset].Count(static c => c == '\n'),
			offset - lineStart));
	}
	
	private static string EditOf(JsonNode item)
	{
		var edit = Assert.Single((JsonArray)item["additionalTextEdits"]!)!;
		var (start, end) = (edit["range"]!["start"]!, edit["range"]!["end"]!);
		return $"{start["line"]}:{start["character"]}-{end["line"]}:{end["character"]} {edit["newText"]}";
	}
	
	[Fact]
	public async Task CompletesMembersOfReturnedGenericEnums()
	{
		await InitializeAsync();
		const string source = """
		                      mod test
		                      
		                      Outcome[T, E]: enum
		                      {
		                      	ok(value: T)
		                      	err(error: E)
		                      
		                      	isOk: get(self) -> bool => self is ok(_)
		                      
		                      	unwrap: fun(self) -> T => match self
		                      	{
		                      		ok(val value) => value
		                      		err(_) => panic "unwrapped an error"
		                      	}
		                      }
		                      
		                      Handle: rec
		                      {
		                      	id: i32
		                      
		                      	open: fun(path: str) -> Outcome[Handle, i32] => ok(Handle(1))
		                      }
		                      
		                      main: fun -> i32
		                      {
		                      	val file = Handle.open("x").|
		                      	ret 0
		                      }
		                      
		                      """;
		
		Assert.Equal(["isOk", "unwrap"], (await CompleteInAsync(source)).Keys.Order());
		Assert.Equal(["isOk", "unwrap"],
			(await CompleteInAsync(source.Replace("val file = Handle.open(\"x\").|",
				"val stored = Handle.open(\"x\")\n\tstored.|"))).Keys.Order());
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task InsertsImportsByModuleBeforeName()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "lib.ce"),
			"mod test.lib\n\ngamma: pub fun -> i32 => 0\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "cmp.ce"),
			"mod test.lib.cmp\n\nEq: pub trait\n{\n}\n", Token);
		
		await InitializeAsync();
		var items = await CompleteInAsync("mod test\n\nuse test.lib.cmp.Eq\n\nmain: fun -> i32 => gam|\n");
		Assert.Equal("2:0-2:0 use test.lib.gamma\n", EditOf(items["gamma"]));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesUnqualifiedMembersOfEnclosingDeclarations()
	{
		await InitializeAsync();
		var items = await CompleteInAsync("""
		                                  mod test
		                                  
		                                  Floaty: trait req copy
		                                  {
		                                  	unit: const Self
		                                  	isNan: fun(x: Self) -> bool
		                                  	lower: fun(a: Self, b: Self) -> Self
		                                  	twice: fun(x: Self) -> bool => |
		                                  }
		                                  
		                                  """);
		
		Assert.Contains("unit", items.Keys);
		Assert.Contains("isNan", items.Keys);
		Assert.Contains("lower", items.Keys);
		
		items = await CompleteInAsync("""
		                              mod test
		                              
		                              Floaty: trait req copy
		                              {
		                              	isNan: fun(x: Self) -> bool
		                              	lower: fun(a: Self, b: Self) -> Self
		                              }
		                              
		                              f32: impl Floaty
		                              {
		                              	limit: const f32 = 1
		                              
		                              	lower: fun(a: f32, b: f32) -> f32
		                              	{
		                              		if a == b
		                              			ret match |
		                              
		                              		ret a
		                              	}
		                              
		                              	isNan: fun(x: f32) -> bool => x != x
		                              }
		                              
		                              """);
		
		Assert.Contains("limit", items.Keys);
		Assert.Contains("isNan", items.Keys);
		Assert.Contains("lower", items.Keys);
		
		items = await CompleteInAsync("""
		                              mod test
		                              
		                              Point: rec
		                              {
		                              	x: i32
		                              
		                              	origin: fun -> Point => Point(x: 0)
		                              	nearest: fun -> i32 => |
		                              }
		                              
		                              """);
		
		Assert.Contains("origin", items.Keys);
		Assert.DoesNotContain("x", items.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("main: fun -> f32 => f32.|\n", "lower", "scaled")]
	[InlineData("main: fun -> f32\n{\n\tval a: f32 = 1\n\tret a.|\n}\n", "scaled", "lower")]
	[InlineData("twice[T: Floaty]: fun(x: T) -> T => x.|\n", "scaled", "lower")]
	[InlineData("twice[T: Floaty]: fun(x: T) -> T => T.|\n", "lower", "scaled")]
	public async Task CompletesTraitMembersThroughTypesAndValues(string tail, string offered, string absent)
	{
		await InitializeAsync();
		var items = await CompleteInAsync("mod test\n\nFloaty: trait req copy\n{\n" +
		                                  "\tlower: fun(a: Self, b: Self) -> Self\n" +
		                                  "\tscaled: fun(self) -> Self\n}\n\n" +
		                                  "f32: impl Floaty\n{\n\tlower: fun(a: f32, b: f32) -> f32 => a\n" +
		                                  "\tscaled: fun(self) -> f32 => self\n}\n\n" + tail);
		
		Assert.Contains(offered, items.Keys);
		Assert.DoesNotContain(absent, items.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("mod test\n\nPoint: rec\n{\n\tx: i32\n\nShape: trait\n{\n\tarea: fun(self) -> f32\n}\n",
		"4:1:1 ", "6:0:5 ", "8:1:4 ")]
	[InlineData("mod test\n\nclamp: fun(x: f32, low\n{\n\tret x\n}\n", "2:0:5 ", "2:11:1 ", "2:19:3 ", "4:5:1 ")]
	[InlineData(
		"mod test\n\nmain: fun -> i32\n{\n\tval v: i32 = 1\n\tif v ==\n\tvar box: i32 = 2\n\tv.\n\tbox += 1\n\tret box\n}\n",
		"7:1:1 ", "8:1:3 ", "9:5:3 ")]
	[InlineData(
		"mod test\n\nmain: fun -> i32\n{\n\tvar total: i32 = 0\n\tfor i in 0..\n\t\ttotal += i\n\tret total\n}\n",
		"5:5:1 ", "6:11:1 ", "7:5:5 ")]
	[InlineData("mod test\n\nShape: enum\n{\n\tcircle(radius: f32)\n\tpoint\n}\n\n" +
	            "area: fun(s: Shape) -> f32 => match s\n{\n\tcircle(val r\n\tpoint => 0\n}\n", "11:1:5 ")]
	[InlineData("mod test\n\nHolder[T]: trait\n{\n\tlimit: fun(self) -> T\n}\n\nBox: rec\n{\n\tcurrent: i64\n}\n\n" +
	            "Box: impl Holder[\n{\n\tlimit: fun(self) -> i64 => self.current\n}\n", "14:1:5 ", "14:33:7 ")]
	[InlineData("mod test\n\nfirst: fun -> i32\n{\n\tval a: i32 = 1\n\nsecond: fun -> i32 => 2\n",
		"2:0:5 ", "4:5:1 ", "6:0:6 ")]
	[InlineData("mod test\n\nShape: enum\n{\n\tcircle(\n\tsquare(side: f32)\n\tpoint\n}\n", "5:1:6 ", "5:8:4 ",
		"6:1:5 ")]
	[InlineData(
		"mod test\n\nf: fun(a: i32, b: i32) -> i32 => a\n\nmain: fun -> i32\n{\n\tval x: i32 = 1\n\tval y: i32 = f(, )\n\tval z: i32 = f(, x)\n\tval w: array[i32, 2] = [, x]\n\tret y\n}\n",
		"7:5:1 ", "7:14:1 ", "8:5:1 ", "8:14:1 ", "8:18:1 ", "9:5:1 ", "9:27:1 ")]
	[InlineData(
		"mod test\n\nReal: trait\n{\n\tlower: fun(a: Self) -> Self\n}\n\nf32: impl. Real\n{\n\tlower: fun(a: f32) -> f32 => a\n}\n",
		"7:0:3 ", "7:11:4 ", "9:1:5 ", "9:30:1 ")]
	[InlineData("mod test\n\nmain(: fun -> i32\n{\n\tval total: i32 = 1\n\tret total\n}\n",
		"2:0:4 ", "4:5:5 ", "5:5:5 ")]
	[InlineData(
		"mod test\n\nmain: fun -> i32\n{\n\tvar total(: i32 = 1\n\tret match(total < 2 { true => total, else => 0 }\n}\n",
		"4:5:5 ", "5:11:5 ", "5:31:5 ")]
	public async Task ClassifiesNamesInIncompleteCode(string source, params string[] expected)
	{
		var tokens = await ClassifyAsync(source);
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesBodylessImplMembersAndLayoutTargets()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 f32: impl
		                                 {
		                                 	clamp: fun(x: f32, low: f32) -> f32
		                                 	bits: get(self) -> u32
		                                 }
		                                 
		                                 show[T]: fun(value: T) -> usize
		                                 {
		                                 	val n: str = nameOf(T)
		                                 	val m: str = nameOf(value)
		                                 	ret sizeOf(value)
		                                 }
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		string[] expected = ["4:1:5 ", "4:12:1 ", "4:20:3 ", "5:1:4 ", "10:21:1 ", "11:21:5 ", "12:12:5 "];
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesBoundedImplTypeParameters()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Allocator: trait
		                                 {
		                                 }
		                                 
		                                 Bag[A: Allocator]: rec
		                                 {
		                                 	count: i32
		                                 }
		                                 
		                                 Bag[A: Allocator + default]: impl
		                                 {
		                                 	size: fun(self) -> i32 => sizeOf(A) as i32
		                                 }
		                                 
		                                 Bag[A]: impl
		                                 {
		                                 	twice: fun(self) -> i32 => count * 2
		                                 }
		                                 
		                                 Box[T]: rec
		                                 {
		                                 }
		                                 
		                                 Box[i32]: impl
		                                 {
		                                 	zero: fun(self) -> i32 => 0
		                                 }
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		string[] expected =
		[
			"11:4:1 typeParameter declaration", "13:34:1 typeParameter", "16:4:1 typeParameter declaration",
			"25:4:3 keyword defaultLibrary"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesTraitMethodTypeParameters()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Builder: trait
		                                 {
		                                 	add: fun(mut self, value: i32)
		                                 }
		                                 
		                                 Hashed: trait
		                                 {
		                                 	hash[H: Builder]: fun(self, builder: ptr[H])
		                                 	twice[H: Builder]: fun(self, builder: ptr[H])
		                                 	{
		                                 	}
		                                 }
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		string[] expected =
		[
			"9:6:1 typeParameter declaration", "9:42:1 typeParameter", "10:7:1 typeParameter declaration",
			"10:43:1 typeParameter"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesTraitConstantsInTypes()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Bytes: trait
		                                 {
		                                 	bytes: const usize
		                                 }
		                                 
		                                 getBytes[T: Bytes]: pub fun(value: T) -> array[u8, T.bytes]
		                                 {
		                                 	val count = T.bytes
		                                 	val buffer: array[u8, T.bytes] = undef
		                                 	ret buffer
		                                 }
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		string[] expected =
		[
			"7:53:5 variable readonly static", "9:15:5 variable readonly static",
			"10:25:5 variable readonly static"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesUnfinishedGenericHeaders()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Sized: trait
		                                 {
		                                 }
		                                 
		                                 getBytes[T: Sized, U:
		                                 
		                                 [V: Sized]:
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		string[] expected =
		[
			"6:9:1 typeParameter declaration", "6:12:5 interface", "6:19:1 typeParameter declaration",
			"8:1:1 typeParameter declaration", "8:4:5 interface", "10:0:4 function declaration"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesTypesWithUnknownArguments()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 View[T]: rec
		                                 {
		                                 	length: i32
		                                 }
		                                 
		                                 Reader: rec
		                                 {
		                                 	decode: fun(source: View[T]) -> i32 => panic
		                                 	shift: fun(self, x: i32) -> i32 => x
		                                 }
		                                 
		                                 Sized[T]: trait
		                                 {
		                                 }
		                                 
		                                 Reader: impl Sized[U]
		                                 {
		                                 }
		                                 
		                                 twice: fun(x: i32) -> i32 => x * 2
		                                 
		                                 make[T]: fun -> i32 => 0
		                                 
		                                 Shape: enum
		                                 {
		                                 	circle(radius: i32)
		                                 	dot
		                                 }
		                                 
		                                 main: fun -> i32
		                                 {
		                                 	val v: View[U] = undef
		                                 	val w = View[U](1)
		                                 	val n = twice(1, 2)
		                                 	val r = Reader()
		                                 	val ok = r.shift(r.shift(1, 2))
		                                 	val a = Shape.circle(1, 2)
		                                 	val b = View[i32](1, 2)
		                                 	val c = make[U]()
		                                 	val d = Reader.decode(1, 2)
		                                 	val e = r.decode(1)
		                                 	val f = Shape.dot(1)
		                                 	ret ok
		                                 }
		                                 
		                                 """);
		
		string[] expected =
		[
			"9:21:4 struct", "17:13:5 interface", "33:8:4 struct", "34:9:4 struct", "35:9:5 function",
			"37:20:5 method", "38:15:6 enumMember", "39:9:4 struct", "40:9:4 function", "41:16:6 function",
			"42:11:6 function"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesParameterDefaults()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Malformed: enum
		                                 {
		                                 	replace
		                                 	stop
		                                 }
		                                 
		                                 Limit: val i32 = 4
		                                 
		                                 decode: fun(count: i32, malformed: Malformed = replace, size: i32 = Limit,
		                                 	other: Malformed = Malformed.stop) -> i32 => count
		                                 
		                                 Level: enum
		                                 {
		                                 	low = Limit
		                                 }
		                                 
		                                 Grid[const size: i32 = Limit]: rec
		                                 {
		                                 	cells: array[i32, Limit]
		                                 }
		                                 
		                                 main: fun -> i32 => decode(1)
		                                 
		                                 """);
		
		string[] expected =
		[
			"10:47:7 enumMember", "10:68:5 variable", "11:30:4 enumMember", "15:7:5 variable", "18:23:5 variable",
			"20:19:5 variable"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesParametersDeclaredInUnfinishedHeaders()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Encoding[T]: trait
		                                 {
		                                 }
		                                 
		                                 Name: rec
		                                 {
		                                 }
		                                 
		                                 measure[From: Encoding[S], To: Encoding[D], Other: Encoding[Name]]
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		string[] expected =
		[
			"10:8:4 typeParameter declaration", "10:14:8 interface", "10:23:1 typeParameter", "10:27:2 typeParameter",
			"10:31:8 interface", "10:40:1 typeParameter", "10:44:5 typeParameter", "10:60:4 struct"
		];
		
		foreach (var prefix in expected)
			Assert.Contains(tokens, token => token.StartsWith(prefix));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesConstraintKeywords()
	{
		await InitializeAsync();
		const string prefix = "mod test\n\nSized: trait\n{\n}\n\n";
		await SetTextAsync(prefix + "getBytes[T: \n\nmain: fun -> i32 => 0\n");
		var constraints = ItemsOf(await AskAsync("textDocument/completion", 6, 12));
		Assert.Contains("Sized", constraints.Keys);
		Assert.Contains("copy", constraints.Keys);
		Assert.Contains("const", constraints.Keys);
		
		await SetTextAsync(prefix + "Bytes: trait req copy + \n");
		var requirements = ItemsOf(await AskAsync("textDocument/completion", 6, 24));
		Assert.Contains("default", requirements.Keys);
		Assert.Contains("Sized", requirements.Keys);
		Assert.DoesNotContain("const", requirements.Keys);
		
		await SetTextAsync(prefix + "Point: rec\n{\n}\n\nPoint: impl \n");
		var traits = ItemsOf(await AskAsync("textDocument/completion", 10, 12));
		Assert.Contains("Sized", traits.Keys);
		Assert.DoesNotContain("copy", traits.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task OrdersCompletionsByScopeThenProject()
	{
		await WriteImportableModulesAsync();
		await InitializeAsync();
		var items = await CompleteInAsync("""
		                                  mod test
		                                  
		                                  use game.physics.step
		                                  
		                                  local: fun -> bool => true
		                                  
		                                  main: fun -> i32
		                                  {
		                                  	val count: i32 = 1
		                                  	val flag: bool = false
		                                  	val a: i32 = |
		                                  	ret 0
		                                  }
		                                  
		                                  """);
		
		string[] expected = ["count", "step", "flag", "local", "true", "area", "Shape", "clamp"];
		Assert.Equal(expected, expected.OrderBy(label => (string)items[label]["sortText"]!, StringComparer.Ordinal));
		Assert.Equal("game.geometry", (string)items["area"]["labelDetails"]!["description"]!);
		Assert.Equal("util", (string)items["clamp"]["labelDetails"]!["description"]!);
		Assert.Null(items["step"]["additionalTextEdits"]);
		Assert.DoesNotContain("corner", items.Keys);
		Assert.DoesNotContain("secret", items.Keys);
		
		Assert.Equal("2:0-2:0 use game.geometry.area\n", EditOf(items["area"]));
		Assert.Equal("2:21-2:21 \nuse util.clamp", EditOf(items["clamp"]));
		Assert.Equal("2:17-2:21 [drift, step]", EditOf(items["drift"]));
		Assert.Equal("2:17-2:21 [step, wind]", EditOf(items["wind"]));
		
		var typed = await CompleteInAsync(
			"mod test\n\nuse game.physics.step\n\nmain: fun -> i32\n{\n\tval a = ar|\n\tret 0\n}\n");
		
		Assert.Equal("2:0-2:0 use game.geometry.area\n", EditOf(typed["area"]));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task MergesImportsInSortedOrder()
	{
		await WriteImportableModulesAsync();
		await InitializeAsync();
		var items = await CompleteInAsync("""
		                                  mod test
		                                  
		                                  use game.physics.[step, wind]
		                                  use util.clamp
		                                  
		                                  main: fun -> i32
		                                  {
		                                  	val a: i32 = |
		                                  	ret 0
		                                  }
		                                  
		                                  """);
		
		Assert.Equal("2:18-2:18 drift, ", EditOf(items["drift"]));
		Assert.Equal("2:28-2:28 , zoom", EditOf(items["zoom"]));
		Assert.Equal("2:0-2:0 use game.geometry.area\n", EditOf(items["area"]));
		
		var types = await CompleteInAsync(
			"mod test\n\nuse util.clamp\nuse game.physics.step\n\nmake: fun(s: |) -> i32 => 0\n");
		
		Assert.Equal("2:0-2:0 use game.geometry.Shape\n", EditOf(types["Shape"]));
		Assert.DoesNotContain("area", types.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task AddsTheFirstImportBelowTheModuleHeader()
	{
		await WriteImportableModulesAsync();
		await InitializeAsync();
		var plain = await CompleteInAsync("mod test\n\nmain: fun -> i32\n{\n\tval a: i32 = |\n\tret 0\n}\n", "\r\n");
		Assert.Equal("0:8-0:8 \r\n\r\nuse game.geometry.area", EditOf(plain["area"]));
		
		var conditional = await CompleteInAsync(
			"mod test\nuse when debug\n\nmain: fun -> i32\n{\n\tval a: i32 = |\n\tret 0\n}\n");
		
		Assert.Equal("1:14-1:14 \n\nuse game.geometry.area", EditOf(conditional["area"]));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string InactiveSource = """
	                                      mod test
	                                      
	                                      trace: fun(id: i32) when release
	                                      {
	                                      }
	                                      
	                                      main: fun -> i32
	                                      {
	                                      	when debug
	                                      	{
	                                      		val a = 1
	                                      	}
	                                      	else
	                                      	{
	                                      		val b = 2
	                                      	}
	                                      	
	                                      	trace(4)
	                                      	ret match 1
	                                      	{
	                                      		when release
	                                      		{
	                                      			1 => 2
	                                      		}
	                                      		else => 3
	                                      	}
	                                      }
	                                      
	                                      """;
	
	private static List<string> InactiveRanges(JsonArray diagnostics) =>
	[
		..diagnostics
			.Where(static diagnostic => diagnostic!["tags"] is JsonArray tags && tags.Any(static tag => (int)tag! == 1))
			.Select(static diagnostic =>
			{
				var range = diagnostic!["range"]!;
				return $"{(int)range["start"]!["line"]!}:{(int)range["start"]!["character"]!}-" +
				       $"{(int)range["end"]!["line"]!}:{(int)range["end"]!["character"]!}";
			})
			.Order(StringComparer.Ordinal)
	];
	
	private async Task ReadInactiveAsync(params (string Uri, string[] Expected)[] files)
	{
		var pending = files.ToList();
		await ReadUntilAsync(message =>
		{
			if ((string?)message["method"] != "textDocument/publishDiagnostics")
				return false;
			
			var path = Protocol.ToPath((string)message["params"]!["uri"]!);
			var ranges = InactiveRanges((JsonArray)message["params"]!["diagnostics"]!);
			pending.RemoveAll(file => Protocol.PathComparer.Equals(Protocol.ToPath(file.Uri), path) &&
			                          ranges.SequenceEqual(file.Expected));
			
			return pending.Count == 0;
		});
	}
	
	[Fact]
	public async Task DimsInactiveCode()
	{
		await File.WriteAllTextAsync(SourcePath, InactiveSource, Token);
		await InitializeAsync();
		await ReadInactiveAsync((SourceUri, ["13:1-15:2", "17:1-17:9", "21:2-23:3"]));
		
		await NotifyAsync("celvi/configuration", new JsonObject { ["release"] = true });
		await ReadInactiveAsync((SourceUri, ["9:1-11:2"]));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private static readonly string _otherSystem = OperatingSystem.IsWindows() ? "linux" : "windows";
	
	private static readonly string _otherSystemSource =
		$"mod test\n\nwhen {_otherSystem}\n{{\n\tseparator: val char = '/'\n}}\n\nmain: fun -> i32 => 0\n";
	
	[Fact]
	public async Task DimsInactiveCodeAfterAMove()
	{
		await File.WriteAllTextAsync(SourcePath, _otherSystemSource, Token);
		await InitializeAsync();
		await OpenSourceAsync(_otherSystemSource);
		await ReadInactiveAsync((SourceUri, ["3:0-5:1"]));
		
		var movedPath = Path.Combine(_directory, "moved", "main.ce");
		Directory.CreateDirectory(Path.GetDirectoryName(movedPath)!);
		File.Move(SourcePath, movedPath);
		var movedUri = UriOf(movedPath);
		
		await NotifyAsync("textDocument/didClose",
			new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = SourceUri } });
		
		await NotifyAsync("workspace/didChangeWatchedFiles", new JsonObject
		{
			["changes"] = new JsonArray(new JsonObject { ["uri"] = SourceUri, ["type"] = 2 })
		});
		
		await NotifyAsync("textDocument/didOpen", new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["uri"] = movedUri,
				["languageId"] = "celvi",
				["version"] = 1,
				["text"] = _otherSystemSource
			}
		});
		
		await ReadInactiveAsync((movedUri, ["3:0-5:1"]), (SourceUri, []));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ChecksTheConfiguredFlagsAndTarget()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n\n[Flags]\nlogging = false\n", Token);
		
		var otherPath = Path.Combine(_directory, "other.ce");
		await File.WriteAllTextAsync(otherPath, "mod test.other\nuse when logging\n\nvalue: fun -> i32 => 1\n", Token);
		await File.WriteAllTextAsync(SourcePath, _otherSystemSource, Token);
		
		await InitializeAsync();
		var otherUri = UriOf(otherPath);
		await ReadInactiveAsync((otherUri, ["3:0-3:22"]), (SourceUri, ["3:0-5:1"]));
		
		await NotifyAsync("celvi/configuration", new JsonObject
		{
			["target"] = $"{_otherSystem}-x64",
			["flags"] = new JsonObject { ["logging"] = true }
		});
		
		await ReadInactiveAsync((otherUri, []), (SourceUri, []));
		
		await NotifyAsync("celvi/configuration", new JsonObject());
		await ReadInactiveAsync((otherUri, ["3:0-3:22"]), (SourceUri, ["3:0-5:1"]));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task StartsWithTheGivenConfiguration()
	{
		await File.WriteAllTextAsync(SourcePath, InactiveSource, Token);
		var id = await RequestAsync("initialize", new JsonObject
		{
			["rootUri"] = new Uri(_directory).AbsoluteUri,
			["capabilities"] = new JsonObject(),
			["initializationOptions"] = new JsonObject
			{
				["configuration"] = new JsonObject { ["release"] = true }
			}
		});
		
		await ReadResponseAsync(id);
		await NotifyAsync("initialized", new JsonObject());
		await ReadInactiveAsync((SourceUri, ["9:1-11:2"]));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string TraitConstantSource = """
	                                           mod test
	                                           
	                                           Number: trait req copy
	                                           {
	                                           	maxValue: const Self
	                                           	bits: const u32
	                                           	bytes: const u32 = bits / 8
	                                           }
	                                           
	                                           i32: impl Number
	                                           {
	                                           	maxValue: const i32 = 0x7FFFFFFF
	                                           	bits: const u32 = 32
	                                           }
	                                           
	                                           Wide: rec impl Number
	                                           {
	                                           	x: i32
	                                           	
	                                           	maxValue: const Wide = Wide(i32.maxValue)
	                                           	bits: const u32 = 64
	                                           }
	                                           
	                                           i64: impl
	                                           {
	                                           	limit: const i64 = 5
	                                           	twice: const i64 = limit * 2
	                                           }
	                                           
	                                           top[T: Number]: fun -> T => T.maxValue
	                                           
	                                           total: const u32 = i32.bytes + Wide.bits
	                                           
	                                           main: fun -> i32
	                                           {
	                                           	const scale = 0x10
	                                           	ret i32.maxValue - i32(i64.twice) - scale
	                                           }
	                                           
	                                           """;
	
	[Fact]
	public async Task ClassifiesTraitAndImplConstants()
	{
		var tokens = await ClassifyAsync(TraitConstantSource);
		Assert.Contains("4:1:8 variable declaration readonly static", tokens);
		Assert.Contains("5:1:4 variable declaration readonly static", tokens);
		Assert.Contains("6:1:5 variable declaration readonly static", tokens);
		Assert.Contains("6:20:4 variable readonly static", tokens);
		Assert.Contains("11:1:8 variable declaration readonly static", tokens);
		Assert.Contains("12:1:4 variable declaration readonly static", tokens);
		Assert.Contains("19:1:8 variable declaration readonly static", tokens);
		Assert.Contains("19:33:8 variable readonly static", tokens);
		Assert.Contains("20:1:4 variable declaration readonly static", tokens);
		Assert.Contains("25:1:5 variable declaration readonly static", tokens);
		Assert.Contains("26:1:5 variable declaration readonly static", tokens);
		Assert.Contains("26:20:5 variable readonly static", tokens);
		Assert.Contains("29:30:8 variable readonly static", tokens);
		Assert.Contains("31:23:5 variable readonly static", tokens);
		Assert.Contains("31:36:4 variable readonly static", tokens);
		Assert.Contains("36:9:8 variable readonly static", tokens);
		Assert.Contains("36:28:5 variable readonly static", tokens);
		Assert.Contains("35:7:5 variable declaration readonly static", tokens);
		Assert.Contains("36:37:5 variable readonly static", tokens);
		Assert.Equal(["31:23"], await UsagesAsync(6, 1, false));
		Assert.Equal(["26:20"], await UsagesAsync(25, 1, false));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversConstantValues()
	{
		await File.WriteAllTextAsync(SourcePath, TraitConstantSource, Token);
		await InitializeAsync();
		Assert.Equal(Code("maxValue: const Self"), await HoverAsync(4, 2));
		Assert.Equal(Code("bytes: const u32 = bits / 8"), await HoverAsync(6, 2));
		Assert.Equal(Code("maxValue: const i32 = 0x7FFFFFFF\n= 2147483647"), await HoverAsync(11, 2));
		Assert.Equal(Code("bits: const u32 = 32"), await HoverAsync(12, 2));
		Assert.Equal(Code("maxValue: const Wide = Wide(i32.maxValue)\n= Wide(2147483647)"), await HoverAsync(19, 2));
		Assert.Equal(Code("twice: const i64 = limit * 2\n= 10"), await HoverAsync(26, 2));
		Assert.Equal(Code("maxValue: const T"), await HoverAsync(29, 32));
		Assert.Equal(Code("total: const u32 = i32.bytes + Wide.bits\n= 68"), await HoverAsync(31, 2));
		Assert.Equal(Code("bytes: const u32 = bits / 8\n= 4"), await HoverAsync(31, 25));
		Assert.Equal(Code("bits: const u32 = 64"), await HoverAsync(31, 38));
		Assert.Equal(Code("const scale: i32 = 0x10\n= 16"), await HoverAsync(36, 38));
		Assert.Equal(Code("maxValue: const i32 = 0x7FFFFFFF\n= 2147483647"), await HoverAsync(36, 11));
		Assert.Equal(Code("twice: const i64 = limit * 2\n= 10"), await HoverAsync(36, 29));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversNonFiniteFloats()
	{
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\nBits: union\n{\n\traw: u32\n\tvalue: f32\n}\n\n" +
			"infinity: const f32 = Bits(0x7F800000u32).value\n" +
			"negative: const f32 = -1.0f32 / 0.0f32\n" +
			"nan: const f32 = Bits(0x7FC00000u32).value\n" +
			"wide: const f64 = 0.0 / 0.0\n\n" +
			"main: fun -> i32 => 0\n", Token);
		
		await InitializeAsync();
		Assert.Equal(Code("infinity: const f32 = Bits(0x7F800000u32).value\n= infinity"), await HoverAsync(8, 2));
		Assert.Equal(Code("negative: const f32 = -1.0f32 / 0.0f32\n= -infinity"), await HoverAsync(9, 2));
		Assert.Equal(Code("nan: const f32 = Bits(0x7FC00000u32).value\n= NaN (0x7FC00000)"), await HoverAsync(10, 1));
		Assert.Equal(Code("wide: const f64 = 0.0 / 0.0\n= NaN (0xFFF8000000000000)"), await HoverAsync(11, 1));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversConstantFunctions()
	{
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\n" +
			"square: const fun(x: i32) -> i32 => x * x\n" +
			"answer: const fun -> i32 => square(6) + 6\n\n" +
			"main: fun -> i32 => answer() + square(2)\n", Token);
		
		await InitializeAsync();
		Assert.Equal(Code("square: const fun(x: i32) -> i32"), await HoverAsync(2, 1));
		Assert.Equal(Code("answer: const fun -> i32\n= 42"), await HoverAsync(3, 1));
		Assert.Equal(Code("answer: const fun -> i32\n= 42"), await HoverAsync(5, 21));
		Assert.Equal(Code("square: const fun(x: i32) -> i32"), await HoverAsync(5, 32));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversConstantProperties()
	{
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\n" +
			"Bits: rec\n{\n" +
			"\tvalue: u32\n\n" +
			"\thigh: const get(self) -> u32 => self.value >> 16\n" +
			"\tzero: const get -> u32 => 7\n" +
			"\tlevel: prop u32\n\t{\n\t\tconst get(self) => self.value\n\t\tset(mut self, value) => self.value = value\n\t}\n" +
			"}\n\n" +
			"main: fun -> i32 => i32(Bits.zero + Bits(1).high + Bits(2).level)\n", Token);
		
		await InitializeAsync();
		Assert.Equal(Code("high: const prop u32"), await HoverAsync(6, 2));
		Assert.Equal(Code("zero: const prop u32\n= 7"), await HoverAsync(7, 2));
		Assert.Equal(Code("level: prop u32"), await HoverAsync(8, 2));
		Assert.Equal(Code("zero: const prop u32\n= 7"), await HoverAsync(15, 30));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task KeepsImplicitSelfOutOfDeclarations()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Box[T]: rec
		                                         {
		                                         	data: T
		                                         
		                                         	new: op(value: T)
		                                         	{
		                                         		self.data = data
		                                         	}
		                                         }
		                                         
		                                         Counter: own rec
		                                         {
		                                         	count: i32
		                                         
		                                         	drop: op
		                                         	{
		                                         		val last = self.count
		                                         	}
		                                         }
		                                         
		                                         main: fun -> i32 => 0
		                                         
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Null(await AskAsync("textDocument/hover", 8, 15));
		Assert.Null(await DefinitionAsync(8, 15));
		Assert.Null(await DefinitionAsync(8, 3));
		Assert.Empty(await UsagesAsync(8, 3, true));
		Assert.Equal(4, (int)(await DefinitionAsync(8, 8))!["range"]!["start"]!["line"]!);
		Assert.Null(await DefinitionAsync(18, 14));
		Assert.Empty(await UsagesAsync(18, 14, true));
		Assert.Equal(14, (int)(await DefinitionAsync(18, 19))!["range"]!["start"]!["line"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task NamesFunctionsOfCallsWithWrongArguments()
	{
		const string source = """
		                      mod test
		                      
		                      single: fun(a: i32) -> i32 => a
		                      
		                      pair: fun(a: i32) -> i32 => a
		                      pair: fun(a: bool) -> i32 => 0
		                      
		                      Point: rec
		                      {
		                      	x: i32
		                      
		                      	scale: fun(self, by: i32) -> i32 => self.x * by
		                      }
		                      
		                      main: fun -> i32
		                      {
		                      	val p = Point(1)
		                      	val a = single(true)
		                      	val b = pair(2.5)
		                      	val c = p.scale(true)
		                      	ret 0
		                      }
		                      
		                      """;
		
		var tokens = await ClassifyAsync(source);
		Assert.Contains("17:9:6 function", tokens);
		Assert.Contains("18:9:4 function", tokens);
		Assert.Contains("19:11:5 method", tokens);
		Assert.Equal(Code("single: fun(a: i32) -> i32"), await HoverAsync(17, 10));
		Assert.Equal(Code("pair: fun(a: i32) -> i32\npair: fun(a: bool) -> i32"), await HoverAsync(18, 10));
		Assert.Equal(2, (int)(await DefinitionAsync(17, 10))!["range"]!["start"]!["line"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversProjectImportsAndKeywordNames()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\n" +
			"Prelude = [\"std.process.panic\"]\nImports = [\"std.process.code\"]\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "panic.ce"),
			"mod std.process\n\npanic: pub op(message: str, location: str) -> never\n{\n\tloop\n\t{\n\t}\n}\n\n" +
			"code: pub fun -> i32 => 3\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "other.ce"),
			"mod test.other\n\nuse std.process.panic\n", Token);
		
		await File.WriteAllTextAsync(SourcePath,
			"mod test\n\nfail: pub fun -> i32 => code()\n", Token);
		
		await InitializeAsync();
		Assert.Equal(Code("code: fun -> i32"), await HoverAsync(2, 25));
		
		var parameters = Position(2, 18);
		parameters["textDocument"]!["uri"] = UriOf(Path.Combine(_directory, "other.ce"));
		var hover = (await ReadResponseAsync(await RequestAsync("textDocument/hover", parameters)))["result"];
		Assert.Equal(Code("panic: op(message: str, location: str) -> never"), (string)hover!["contents"]!["value"]!);
		
		var definition = (await ReadResponseAsync(await RequestAsync("textDocument/definition",
			(JsonObject)parameters.DeepClone())))["result"]![0]!;
		
		Assert.EndsWith("panic.ce", (string)definition["uri"]!);
		Assert.Equal(2, (int)definition["range"]!["start"]!["line"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task FindsEveryImportedOverload()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\nPrelude = [\"std.process.panic\"]\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "panic.ce"),
			"mod std.process\n\npanic: pub op(location: str) -> never\n{\n\tloop\n\t{\n\t}\n}\n\n" +
			"panic: pub op(message: str, location: str) -> never\n{\n\tloop\n\t{\n\t}\n}\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "other.ce"),
			"mod test.other\n\nuse std.process.panic\n\nfail: pub fun -> never => panic\n", Token);
		
		await File.WriteAllTextAsync(SourcePath, "mod test\n", Token);
		await InitializeAsync();
		
		foreach (var (path, line, character) in new[]
		         {
			         (ProjectPath, 2, 25), (Path.Combine(_directory, "other.ce"), 2, 18)
		         })
		{
			var parameters = Position(line, character);
			parameters["textDocument"]!["uri"] = UriOf(path);
			var definitions = (JsonArray)(await ReadResponseAsync(await RequestAsync("textDocument/definition",
				parameters)))["result"]!;
			
			Assert.Equal([2, 9],
				definitions.Select(static definition => (int)definition!["range"]!["start"]!["line"]!));
		}
		
		var expression = Position(4, 26);
		expression["textDocument"]!["uri"] = UriOf(Path.Combine(_directory, "other.ce"));
		Assert.Single((JsonArray)(await ReadResponseAsync(await RequestAsync("textDocument/definition", expression)))
			["result"]!);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesOperatorOperandsAsParameters()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 Number: trait req copy
		                                 {
		                                 	new: op(seed: i32)
		                                 	+: op(a: Self, b: Self) -> Self
		                                 	-: op(a: Self, b: Self) -> Self => a + b
		                                 }
		                                 
		                                 Point: rec
		                                 {
		                                 	x: i32
		                                 	
		                                 	new: op(value: i32)
		                                 	{
		                                 		self.x = value
		                                 	}
		                                 	
		                                 	==: op(a: Point, b: Point) -> bool => a.x == b.x
		                                 }
		                                 
		                                 Point: impl Number
		                                 {
		                                 	+: op(a: Point, b: Point) -> Point => Point(a.x + b.x)
		                                 }
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		Assert.Contains("4:9:4 parameter declaration", tokens);
		Assert.Contains("5:7:1 parameter declaration", tokens);
		Assert.Contains("5:16:1 parameter declaration", tokens);
		Assert.Contains("6:36:1 parameter", tokens);
		Assert.Contains("13:9:5 parameter declaration", tokens);
		Assert.Contains("15:11:5 parameter", tokens);
		Assert.Contains("18:8:1 parameter declaration", tokens);
		Assert.Contains("18:39:1 parameter", tokens);
		Assert.Contains("23:7:1 parameter declaration", tokens);
		Assert.Contains("23:51:1 parameter", tokens);
		Assert.Equal(Code("a: Self"), await HoverAsync(5, 7));
		Assert.Equal(["15:11"], await UsagesAsync(13, 9, false));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesProjectImports()
	{
		const string project = "OutputType = \"Executable\"\nStandardLibrary = \"None\"\n" +
		                       "Imports = [\"game.geometry.area\", \"game.geometry.Shape\", \"game.geometry.*\", " +
		                       "\"game.nothing.x\"]\n";
		
		await WriteGeometryAsync();
		await File.WriteAllTextAsync(ProjectPath, project, Token);
		var tokens = await ClassifyAsync(project, UriOf(ProjectPath), "celvi-project");
		Assert.Equal(
		[
			"0:0:10 property",
			"1:0:15 property",
			"2:0:7 property",
			"2:12:4 namespace",
			"2:17:8 namespace",
			"2:26:4 function",
			"2:34:4 namespace",
			"2:39:8 namespace",
			"2:48:5 struct",
			"2:57:4 namespace",
			"2:62:8 namespace",
			"2:76:4 namespace"
		], tokens);
		
		var parameters = Position(2, 27);
		parameters["textDocument"]!["uri"] = UriOf(ProjectPath);
		var hover = (await ReadResponseAsync(await RequestAsync("textDocument/hover", parameters)))["result"];
		Assert.Equal(Code("area: fun(side: i32) -> i32"), (string)hover!["contents"]!["value"]!);
		
		var definition =
			(await ReadResponseAsync(await RequestAsync("textDocument/definition", (JsonObject)parameters.DeepClone())))
			["result"]![0]!;
		
		Assert.EndsWith("geometry.ce", (string)definition["uri"]!);
		Assert.Equal(2, (int)definition["range"]!["start"]!["line"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesALibrarysOwnPrelude()
	{
		const string project = "OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\n" +
		                       "Prelude = [\"std.process.panic\"]\n";
		
		await File.WriteAllTextAsync(ProjectPath, project, Token);
		await File.WriteAllTextAsync(Path.Combine(_directory, "panic.ce"),
			"mod std.process\n\npanic: pub op(message: str, location: str) -> never\n{\n\tloop\n\t{\n\t}\n}\n", Token);
		
		var tokens = await ClassifyAsync(project, UriOf(ProjectPath), "celvi-project");
		Assert.Equal(
		[
			"0:0:10 property", "1:0:15 property", "2:0:7 property", "2:12:3 namespace", "2:16:7 namespace",
			"2:24:5 method"
		], tokens);
		
		var parameters = Position(2, 25);
		parameters["textDocument"]!["uri"] = UriOf(ProjectPath);
		var hover = (await ReadResponseAsync(await RequestAsync("textDocument/hover", parameters)))["result"];
		Assert.Equal(Code("panic: op(message: str, location: str) -> never"), (string)hover!["contents"]!["value"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesPanicsLikeOperators()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "halt.ce"),
			"mod halt\n\npanic: pub op(location: str) -> never\n{\n\twhile true\n\t{\n\t}\n}\n", Token);
		
		var tokens = await ClassifyAsync("mod test\n\nuse halt.panic\n\nstop: fun -> i32 => panic\n");
		Assert.Contains("2:9:5 method", tokens);
		Assert.Contains("4:20:5 method", tokens);
		Assert.Equal(Code("panic: op(location: str) -> never"), await HoverAsync(4, 22));
		
		var definition = await DefinitionAsync(4, 22);
		Assert.EndsWith("halt.ce", (string)definition!["uri"]!);
		Assert.Equal(2, (int)definition["range"]!["start"]!["line"]!);
		
		await NotifyAsync("textDocument/didChange", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = SourceUri, ["version"] = 2 },
			["contentChanges"] = new JsonArray(new JsonObject { ["text"] = "mod test\n\nstop: fun -> i32 => panic\n" })
		});
		
		Assert.Null(await AskAsync("textDocument/hover", 2, 22));
		Assert.Null(await DefinitionAsync(2, 22));
		
		await NotifyAsync("textDocument/didChange", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = SourceUri, ["version"] = 3 },
			["contentChanges"] = new JsonArray(new JsonObject
			{
				["text"] = "mod test\n\nuse halt.panic\n\nstop: fun -> i32 => panic \"x\"\n"
			})
		});
		
		Assert.Equal(Code("panic: op(location: str) -> never"), await HoverAsync(4, 22));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesReferencedPreludes()
	{
		const string library = "OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\n" +
		                       "Prelude = [\"lib.greet\", \"lib.gr\\u0065et\"]\n";
		
		var libraryDirectory = Path.Combine(_directory, "lib");
		var libraryPath = Path.Combine(libraryDirectory, "lib.celp");
		Directory.CreateDirectory(libraryDirectory);
		await File.WriteAllTextAsync(libraryPath, library, Token);
		await File.WriteAllTextAsync(Path.Combine(libraryDirectory, "lib.ce"),
			"mod lib\n\ngreet: pub fun -> i32 => 1\n", Token);
		
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n\n[[ProjectReferences]]\nPath = 'lib/lib.celp'\n",
			Token);
		
		var tokens = await ClassifyAsync(library, UriOf(libraryPath), "celvi-project");
		Assert.Equal(["0:0:10 property", "1:0:15 property", "2:0:7 property", "2:12:3 namespace", "2:16:5 function"],
			tokens);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesCasePatterns()
	{
		const string source = """
		                      mod test
		                      
		                      Color: enum
		                      {
		                      	red
		                      	green
		                      }
		                      
		                      main: fun -> i32
		                      {
		                      	val c = Color.red
		                      	val n = match c
		                      	{
		                      		Color.red => 1
		                      		ARM
		                      	}
		                      
		                      	ret if c is r { 1 } else { n }
		                      }
		                      
		                      """;
		
		await InitializeAsync();
		await SetTextAsync(source.Replace("ARM", "gr"));
		var cases = ItemsOf(await AskAsync("textDocument/completion", 14, 4));
		Assert.Equal(["green", "red"], cases.Keys.Order());
		Assert.Equal("Color.green", (string)cases["green"]["detail"]!);
		Assert.Equal(": Color", (string)cases["green"]["labelDetails"]!["detail"]!);
		
		await SetTextAsync(source.Replace("ARM", "Color.green => 2"));
		Assert.Equal(["green", "red"], ItemsOf(await AskAsync("textDocument/completion", 17, 14)).Keys.Order());
		
		await SetTextAsync(source.Replace("Color.red => 1", "Color.red => \"}\".byteLength")
			.Replace("ARM", "Color.gr"));
		
		Assert.Equal(["green", "red"], ItemsOf(await AskAsync("textDocument/completion", 14, 10)).Keys.Order());
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ClassifiesLoopOperatorsAndRejectedArguments()
	{
		var tokens = await ClassifyAsync("""
		                                 mod test
		                                 
		                                 ext
		                                 {
		                                 	printf: fun(fmt: cstr, ...)
		                                 }
		                                 
		                                 Items: rec
		                                 {
		                                 	count: i32
		                                 	
		                                 	in: op(self) -> Cursor => Cursor(self.count)
		                                 }
		                                 
		                                 Cursor: rec
		                                 {
		                                 	left: i32
		                                 	
		                                 	for: op(mut self, item: ptr[str]) -> bool
		                                 	{
		                                 		self.left -= 1
		                                 		*item = "item"
		                                 		ret self.left >= 0
		                                 	}
		                                 	
		                                 }
		                                 
		                                 show: fun(items: Items)
		                                 {
		                                 	for item in items
		                                 		printf("%s", item)
		                                 	val total = 1
		                                 	val flag: bool = total
		                                 }
		                                 
		                                 main: fun -> i32 => 0
		                                 
		                                 """);
		
		Assert.Contains("29:1:3 method", tokens);
		Assert.Contains("29:10:2 method", tokens);
		Assert.Contains("29:13:5 parameter", tokens);
		Assert.DoesNotContain(tokens, static token => token.StartsWith("29:13:5 method"));
		Assert.Contains("30:15:4 variable readonly", tokens);
		Assert.Contains("32:18:5 variable readonly", tokens);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesAfterSpacesOnlyFollowingCompletionKeywords()
	{
		var capabilities = await InitializeAsync();
		Assert.Contains(" ", ((JsonArray)capabilities["completionProvider"]!["triggerCharacters"]!)
			.Select(static character => (string)character!));
		
		Assert.IsType<JsonArray>(capabilities["experimental"]!["libraryRoots"]);
		Assert.Contains("q", ItemsOf(await CompleteAfterSpaceAsync("ret |")).Keys);
		Assert.Contains("q", ItemsOf(await CompleteAfterSpaceAsync("if |")).Keys);
		Assert.Empty(ItemsOf(await CompleteAfterSpaceAsync("val total = q |")));
		Assert.Contains("q", ItemsOf(await CompleteAfterSpaceAsync("val total = |")).Keys);
		Assert.Contains("q", ItemsOf(await CompleteAfterSpaceAsync("val total = q + |")).Keys);
		Assert.Contains("q", ItemsOf(await CompleteAfterSpaceAsync("val total = q >= |")).Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesTraitsAfterImplAndReq()
	{
		await InitializeAsync();
		const string prefix = "mod test\n\nShape: trait\n{\n}\n\nPoint: rec\n{\n\tx: i32\n}\n\n";
		foreach (var line in (string[])["Circle: rec impl |", "Point: impl |\n{\n}\n", "[T]: impl |"])
			Assert.Contains("Shape", ItemsOf(await CompleteTextAfterSpaceAsync(prefix + line)).Keys);
		
		var required = ItemsOf(await CompleteTextAfterSpaceAsync(prefix + "Sized: trait req |\n{\n}\n")).Keys;
		Assert.Contains("Shape", required);
		Assert.Contains("copy", required);
		Assert.Contains("Shape", ItemsOf(await CompleteTextAfterSpaceAsync(prefix + "Sized: trait req copy + |")).Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesInsideInterpolationHoles()
	{
		await InitializeAsync();
		const string prefix = "mod test\n\nmain: fun -> i32\n{\n\tval count = 3\n\tval text = ";
		const string suffix = "\n\tret 0\n}\n";
		foreach (var line in (string[])["\"total {|}\"", "\"total {|\"", "\"total {|", "\"total {count} and {|\""])
			Assert.Contains("count", (await CompleteInAsync(prefix + line + suffix)).Keys);
		
		Assert.DoesNotContain("count", (await CompleteInAsync(prefix + "\"total \\{|\"" + suffix)).Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesLabelsAfterBreakAndCont()
	{
		const string source = """
		                      mod test
		                      
		                      main: fun -> i32
		                      {
		                      	outer: for i in 0..3
		                      	{
		                      		inner: for j in 0..3
		                      		{
		                      			JUMP
		                      		}
		                      	}
		                      	
		                      	for k in 0..3
		                      	{
		                      		PLAIN
		                      	}
		                      	
		                      	ret 0
		                      }
		                      
		                      """;
		
		await InitializeAsync();
		Assert.Equal(["inner", "outer"], ItemsOf(await CompleteTextAfterSpaceAsync(
			source.Replace("JUMP", "break |").Replace("PLAIN", "break"))).Keys.Order());
		
		Assert.Equal(["inner", "outer"], ItemsOf(await CompleteTextAfterSpaceAsync(
			source.Replace("JUMP", "cont |").Replace("PLAIN", "break"))).Keys.Order());
		
		Assert.Empty(ItemsOf(await CompleteTextAfterSpaceAsync(
			source.Replace("JUMP", "break").Replace("PLAIN", "break |"))));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private Task<JsonNode?> CompleteAfterSpaceAsync(string line) =>
		CompleteTextAfterSpaceAsync(CompletionSource.Replace("CURSOR", line));
	
	private async Task<JsonNode?> CompleteTextAfterSpaceAsync(string text)
	{
		var offset = text.IndexOf('|');
		text = text.Remove(offset, 1);
		await SetTextAsync(text);
		var parameters = Position(text[..offset].Count(static c => c == '\n'),
			offset - (text.LastIndexOf('\n', offset - 1) + 1));
		
		parameters["textDocument"]!["uri"] = SourceUri;
		parameters["context"] = new JsonObject { ["triggerKind"] = 2, ["triggerCharacter"] = " " };
		return (await ReadResponseAsync(await RequestAsync("textDocument/completion", parameters)))["result"];
	}
	
	[Fact]
	public async Task CompletesBareCasesForEnumTargets()
	{
		const string source = """
		                      mod test
		                      
		                      Color: enum
		                      {
		                      	red
		                      	green
		                      }
		                      
		                      paint: fun(c: Color) -> i32 => 0
		                      
		                      main: fun -> i32
		                      {
		                      	val c: Color = TARGET
		                      	ret paint(ARGUMENT)
		                      }
		                      
		                      """;
		
		await InitializeAsync();
		await SetTextAsync(source.Replace("TARGET", "gr").Replace("ARGUMENT", "c"));
		var items = ItemsOf(await AskAsync("textDocument/completion", 12, 18));
		Assert.Equal("Color.green", (string)items["green"]["detail"]!);
		Assert.StartsWith("0", (string)items["green"]["sortText"]!);
		
		await SetTextAsync(source.Replace("TARGET", "Color.red").Replace("ARGUMENT", "r"));
		Assert.Contains("red", ItemsOf(await AskAsync("textDocument/completion", 13, 12)).Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task DescribesPropertyTypesInCompletion()
	{
		await InitializeAsync();
		await SetTextAsync("""
		                   mod test
		                   
		                   Buffer: rec
		                   {
		                   	size: usize
		                   	
		                   	length: get(self) -> usize => self.size
		                   }
		                   
		                   main: fun -> i32
		                   {
		                   	val buffer = Buffer(3)
		                   	ret i32(buffer.le)
		                   }
		                   
		                   """);
		
		var items = ItemsOf(await AskAsync("textDocument/completion", 12, 18));
		Assert.Equal(": prop usize", (string)items["length"]["labelDetails"]!["detail"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task DescribesEnumCases()
	{
		var legend = (await InitializeAsync())["semanticTokensProvider"]!["legend"]!;
		var types = ((JsonArray)legend["tokenTypes"]!).Select(static type => (string)type!).ToArray();
		await OpenSourceAsync("""
		                      mod test
		                      
		                      Shape: enum
		                      {
		                      	dot
		                      	circle(radius: f64) = 4
		                      }
		                      
		                      Flags: enum
		                      {
		                      	none
		                      	low = 1 + 1
		                      }
		                      
		                      main: fun -> i32 => 0
		                      
		                      """);
		
		Assert.Equal(Code("Shape.dot = 0"), await HoverAsync(4, 1));
		Assert.Equal(Code("Shape.circle(radius: f64) = 4"), await HoverAsync(5, 1));
		Assert.Equal(Code("Flags.low = 1 + 1\n= 2"), await HoverAsync(11, 1));
		Assert.Equal(Code("radius: f64"), await HoverAsync(5, 8));
		
		var described = (await AskAsync("celvi/describe", 5, 1))!;
		Assert.Equal("Shape.circle(radius: f64) = 4", (string)described["text"]!);
		Assert.Equal(["0:5 enum", "6:6 enumMember", "13:6 property"],
			((JsonArray)described["tokens"]!).Select(static value => (int)value!).Chunk(4)
			.Select(token => $"{token[0]}:{token[1]} {types[token[2]]}"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task CompletesTraitNames()
	{
		const string source = """
		                      mod test
		                      
		                      Additive: pub trait
		                      {
		                      }
		                      
		                      Point: rec IMPL
		                      {
		                      }
		                      
		                      Number: pub trait req copy + REQ
		                      {
		                      	minValue: const Self
		                      }
		                      
		                      main: fun -> i32 => 0
		                      
		                      """;
		
		await InitializeAsync();
		await SetTextAsync(source.Replace("IMPL", "").Replace("REQ", "Add"));
		var required = ItemsOf(await AskAsync("textDocument/completion", 10, 32));
		Assert.Contains("Additive", required.Keys);
		Assert.DoesNotContain("Point", required.Keys);
		Assert.DoesNotContain("main", required.Keys);
		
		await SetTextAsync(source.Replace("IMPL", "").Replace("REQ", ""));
		Assert.Contains("Additive", ItemsOf(await AskAsync("textDocument/completion", 10, 29)).Keys);
		
		await SetTextAsync(source.Replace("IMPL", "impl Ad").Replace("REQ", "Additive"));
		var implemented = ItemsOf(await AskAsync("textDocument/completion", 6, 18));
		Assert.Contains("Additive", implemented.Keys);
		Assert.DoesNotContain("Point", implemented.Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
}