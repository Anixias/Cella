using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Celvi.Compiler;
using Celvi.Compiler.Building;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.CodeGen;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.LanguageServer;

public sealed class Workspace(Func<JsonObject, Task> notify, string? standardLibrary)
{
	private const int ErrorMessage = 1;
	private const int InfoMessage = 3;
	
	private sealed class CollectedOutput : IBuildOutput
	{
		public List<string> Lines { get; } = [];
		
		public void WriteLine(string text) => Lines.Add(text);
		public void WriteError(string text) => Lines.Add(text);
		
		public void Report(IEnumerable<Diagnostic> diagnostics)
		{
		}
	}
	
	private sealed record Checker(Builder Builder, CollectedOutput Output, BuildOptions Options)
	{
		public int Generation { get; set; }
	}
	
	private readonly Lock _lock = new();
	
	private readonly Dictionary<string, (string Uri, string Text, int? Version)>
		_documents = new(Protocol.PathComparer);
	
	private readonly List<string> _roots = [];
	private readonly Dictionary<string, Checker> _checkers = new(Protocol.PathComparer);
	private readonly Dictionary<string, Checker> _probers = new(Protocol.PathComparer);
	private readonly Dictionary<string, HashSet<string>> _published = new(Protocol.PathComparer);
	private readonly Dictionary<string, string> _publishedDiagnostics = new(Protocol.PathComparer);
	private readonly OrderedDictionary<string, BuildResult> _results = new(Protocol.PathComparer);
	private readonly SemaphoreSlim _changes = new(0);
	private readonly SemaphoreSlim _building = new(1, 1);
	private readonly SemaphoreSlim _probing = new(1, 1);
	private readonly CancellationTokenSource _stopping = new();
	private Task? checking;
	private Task warming = Task.CompletedTask;
	private string? probedProject;
	private Dictionary<string, string> checkedTexts = new(Protocol.PathComparer);
	private readonly Dictionary<string, (string Text, FileModel File)> _resolvedFiles = new(Protocol.PathComparer);
	private TaskCompletionSource progressed = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private bool hasChecked;
	private CancellationTokenSource outdated = new();
	private string? editedPath;
	private int projectGeneration;
	private bool refreshesTokens;
	private int refreshCount;
	
	private BuildOptions buildOptions = new()
	{
		Target = TargetTriple.FromHost().WithDefaultAbi(),
		ChecksOnly = true,
		StandardLibraryDirectory = standardLibrary
	};
	
	public void Initialize(JsonObject? parameters)
	{
		refreshesTokens = (bool?)parameters?["capabilities"]?["workspace"]?["semanticTokens"]?["refreshSupport"] ==
		                  true;
		
		if (parameters?["workspaceFolders"] is JsonArray { Count: > 0 } folders)
		{
			foreach (var folder in folders)
				AddRoot(Protocol.ToPath((string)folder!["uri"]!));
		}
		else if ((string?)parameters?["rootUri"] is { } rootUri)
			AddRoot(Protocol.ToPath(rootUri));
		else if ((string?)parameters?["rootPath"] is { } rootPath)
			AddRoot(Path.GetFullPath(rootPath));
		
		Configure(parameters?["initializationOptions"]?["configuration"] as JsonObject);
		checking = Task.Run(CheckContinuouslyAsync);
		RequestCheck();
	}
	
	public void Open(string uri, string text, int? version)
	{
		var path = Protocol.ToPath(uri);
		bool hasRoots;
		lock (_lock)
		{
			_documents[path] = (uri, text, version);
			_publishedDiagnostics.Remove(path);
			editedPath = path;
			hasRoots = _roots.Count > 0;
		}
		
		if (!hasRoots && FindProjectDirectory(path) is { } directory)
			AddRoot(directory);
		
		RequestCheck();
		if (FindOwningProject(path) is { } project &&
		    !Protocol.PathComparer.Equals(Volatile.Read(ref probedProject), project))
			lock (_lock)
				warming = WarmAsync(warming, path, text);
	}
	
	private async Task WarmAsync(Task previous, string path, string text)
	{
		await previous;
		try
		{
			await CheckTextAsync(path, text, _stopping.Token);
		}
		catch (OperationCanceledException)
		{
		}
	}
	
	public void Change(string uri, string text, int? version)
	{
		lock (_lock)
		{
			editedPath = Protocol.ToPath(uri);
			_documents[editedPath] = (uri, text, version);
		}
		
		RequestCheck();
	}
	
	public void Close(string uri)
	{
		lock (_lock)
		{
			_documents.Remove(Protocol.ToPath(uri));
			_publishedDiagnostics.Remove(Protocol.ToPath(uri));
		}
		
		RequestCheck();
	}
	
	public void RequestCheck()
	{
		Interlocked.Exchange(ref outdated, new()).Cancel();
		_changes.Release();
	}
	
	public void ForgetProjects() => Interlocked.Increment(ref projectGeneration);
	
	public void Configure(JsonObject? configuration)
	{
		var target = TargetTriple.FromHost();
		if ((string?)configuration?["target"] is { Length: > 0 } name)
		{
			if (TargetTriple.Parse(name) is { } parsed)
				target = parsed;
			else
				_ = LogAsync(ErrorMessage, $"Unknown target '{name}'");
		}
		
		var flags = new SortedDictionary<string, bool>(StringComparer.Ordinal);
		if (configuration?["flags"] is JsonObject declared)
		{
			foreach (var (flag, value) in declared)
			{
				if (value?.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
					flags[flag] = (bool)value;
			}
		}
		
		var options = new BuildOptions
		{
			Target = target.WithDefaultAbi(),
			OptimizeMode = (bool?)configuration?["release"] == true ? OptimizeMode.Release : OptimizeMode.Debug,
			FlagOverrides = flags,
			ChecksOnly = true,
			StandardLibraryDirectory = standardLibrary
		};
		
		lock (_lock)
		{
			if (options.Target == buildOptions.Target && options.OptimizeMode == buildOptions.OptimizeMode &&
			    flags.Count == buildOptions.FlagOverrides.Count && flags.All(flag =>
				    buildOptions.FlagOverrides.TryGetValue(flag.Key, out var value) && value == flag.Value))
				return;
			
			buildOptions = options;
		}
		
		RequestCheck();
	}
	
	public async Task<(SymbolReference Reference, FileModel File)?> FindAsync(string uri, int line, int character,
		CancellationToken ct)
	{
		var path = Protocol.ToPath(uri);
		var (files, text) = await GetModelsAsync(path, ct);
		return Find(path, files, text ?? TextAt(path), line, character);
	}
	
	private async Task<SymbolReference?> FindInProjectAsync(string uri, int line, int character, CancellationToken ct)
	{
		var path = Protocol.ToPath(uri);
		var (projects, text) = await GetCheckedProjectsAsync(path, ct);
		return Find(path, projects.SelectMany(static project => project.Models), text ?? TextAt(path), line,
			character)?.Reference;
	}
	
	private static (SymbolReference Reference, FileModel File)? Find(string path, IEnumerable<FileModel> files,
		string? text, int line, int character)
	{
		if (text is null)
			return null;
		
		var offset = Protocol.ToOffset(text, line, character);
		foreach (var file in ModelsOf(path, files))
			if (file.Model.Find(offset) is { } reference)
				return (reference, file);
		
		return null;
	}
	
	public IReadOnlyList<FileModel> GetCheckedModels(string path)
	{
		lock (_lock)
			return _results.Values.SelectMany(static result => result.Projects)
				.Select(static project => project.Models)
				.FirstOrDefault(models => ModelsOf(path, models).Any(), []);
	}
	
	public async Task<(IReadOnlyList<SymbolReference> References, ImmutableArray<Token> Keywords)> GetTokensAsync(
		string uri, CancellationToken ct)
	{
		var (files, _) = await GetModelsAsync(Protocol.ToPath(uri), ct);
		return (files.Select(static file => file.Model.References)
				.FirstOrDefault(static references => references.Count > 0) ?? [],
			files.FirstOrDefault()?.Syntax?.ContextualKeywords ?? []);
	}
	
	public async Task<(IReadOnlyList<Diagnostic> Diagnostics, ResolvedFileNode? File, ProjectCheck? Project,
		string? Text)> GetFileAsync(string uri, CancellationToken ct)
	{
		var path = Protocol.ToPath(uri);
		var (projects, text) = await GetCheckedProjectsAsync(path, ct);
		var diagnostics = projects
			.SelectMany(static project => project.Diagnostics)
			.Where(diagnostic => Protocol.PathComparer.Equals(diagnostic.SourceLocation.Source.FilePath, path))
			.ToList();
		
		var project = projects.FirstOrDefault(project =>
			project.Files.Any(file => Protocol.PathComparer.Equals(file.Symbol.FullPath, path)));
		
		return (diagnostics, FindFile(projects, path), project, text);
	}
	
	public async Task<IReadOnlyList<(FunctionInfo Function, SourceLocation Name, bool IsMain)>> GetRunnablesAsync(
		string uri, CancellationToken ct)
	{
		var path = Protocol.ToPath(uri);
		if (FindFile((await GetCheckedProjectsAsync(path, ct)).Projects, path) is not { } file)
			return [];
		
		return
		[
			..file.Declarations
				.OfType<ResolvedFunctionNode>()
				.Where(static node => node.Syntax is FunctionNode)
				.Select(static node => (Function: node.FunctionInfo, Name: ((FunctionNode)node.Syntax).Identifier,
					IsMain: node.FunctionInfo.Symbol.Name == SignatureCollector.MainName &&
					        SignatureCollector.CanRunAsMain(node.FunctionInfo)))
				.Where(static runnable => runnable.IsMain || SignatureCollector.CanRunAsEntry(runnable.Function))
				.Select(static runnable => (runnable.Function, runnable.Name.SourceLocation, runnable.IsMain))
		];
	}
	
	private async Task<(FileModel[] Files, string? Text)> GetModelsAsync(string path, CancellationToken ct) =>
		await WaitForAsync(path, text =>
			text is not null && _resolvedFiles.TryGetValue(path, out var resolved) && resolved.Text == text
				? [resolved.File]
				: FindCheckedProjects(path, text) is { } projects
					? ModelsOf(path, projects.SelectMany(static project => project.Models)).ToArray()
					: null, ct);
	
	private Task<(ProjectCheck[] Projects, string? Text)> GetCheckedProjectsAsync(string path, CancellationToken ct) =>
		WaitForAsync(path, text => FindCheckedProjects(path, text), ct);
	
	private ProjectCheck[]? FindCheckedProjects(string path, string? text) => hasChecked &&
	                                                                          (text is null ||
	                                                                           checkedTexts.TryGetValue(path,
		                                                                           out var checkedText) &&
	                                                                           checkedText == text)
		? [.._results.Values.SelectMany(static result => result.Projects)]
		: null;
	
	private async Task<(T Result, string? Text)> WaitForAsync<T>(string path, Func<string?, T?> find,
		CancellationToken ct) where T : class
	{
		using var stopping = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, ct);
		while (true)
		{
			Task progress;
			lock (_lock)
			{
				var text = _documents.TryGetValue(path, out var document) ? document.Text : null;
				if (find(text) is { } found)
					return (found, text);
				
				progress = progressed.Task;
			}
			
			await progress.WaitAsync(stopping.Token);
		}
	}
	
	public async Task<SymbolReference?> FindRenameableAsync(string uri, int line, int character,
		CancellationToken ct)
	{
		if (await FindInProjectAsync(uri, line, character, ct) is not { Declaration: { } declaration } reference ||
		    reference.Symbol is ModulePathSymbol || !IsName(reference.Location.GetText().ToString()))
			return null;
		
		lock (_lock)
			return _results.Any(pair => Covers(pair.Key, pair.Value, declaration.Source.FilePath)) ? reference : null;
	}
	
	public static bool IsName(string text) =>
		text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') &&
		text.All(static c => char.IsLetterOrDigit(c) || c == '_') &&
		TokenTypeInfo.GetKeyword(text) is not { IsContextual: false };
	
	public async Task<IReadOnlyList<SourceLocation>> FindUsagesAsync(string uri, int line, int character,
		bool includeDeclaration, CancellationToken ct)
	{
		if (await FindInProjectAsync(uri, line, character, ct) is not { Declaration: { } declaration })
			return [];
		
		ProjectCheck[] projects;
		lock (_lock)
			projects = [.._results.Values.SelectMany(static result => result.Projects)];
		
		var seen = new Dictionary<string, HashSet<TextRange>>(Protocol.PathComparer);
		var usages = new List<SourceLocation>();
		foreach (var file in projects.SelectMany(static project => project.Models))
		{
			foreach (var reference in file.Model.GetUsages(declaration))
			{
				if (!includeDeclaration && IsSameLocation(reference.Location, declaration))
					continue;
				
				var path = reference.Location.Source.FilePath;
				if (!seen.TryGetValue(path, out var ranges))
					seen[path] = ranges = [];
				
				if (ranges.Add(reference.Location.Range))
					usages.Add(reference.Location);
			}
		}
		
		return
		[
			..usages.OrderBy(static usage => usage.Source.FilePath, Protocol.PathComparer)
				.ThenBy(static usage => usage.Range.Start)
		];
	}
	
	private static bool IsSameLocation(SourceLocation left, SourceLocation right) =>
		left.Range == right.Range && Protocol.PathComparer.Equals(left.Source.FilePath, right.Source.FilePath);
	
	private static ResolvedFileNode? FindFile(IEnumerable<ProjectCheck> projects, string path) => projects
		.SelectMany(static project => project.Files)
		.FirstOrDefault(file => Protocol.PathComparer.Equals(file.Symbol.FullPath, path));
	
	private static IEnumerable<FileModel> ModelsOf(string path, IEnumerable<FileModel> files) =>
		files.Where(file => Protocol.PathComparer.Equals(file.Path, path));
	
	public string UriOf(string path)
	{
		lock (_lock)
			return _documents.TryGetValue(path, out var document) ? document.Uri : Protocol.ToUri(path);
	}
	
	public async Task StopAsync()
	{
		await _stopping.CancelAsync();
		if (checking is not null)
			await checking;
		
		Task warmed;
		lock (_lock)
			warmed = warming;
		
		await warmed;
	}
	
	private void AddRoot(string path)
	{
		lock (_lock)
		{
			if (_roots.Any(root => Contains(root, path)))
				return;
			
			_roots.RemoveAll(root => Contains(path, root));
			_roots.Add(path);
		}
	}
	
	private static string? FindRoot(IReadOnlyList<string> roots, string path) =>
		roots.FirstOrDefault(root => Contains(root, path)) ?? roots.FirstOrDefault();
	
	private static bool Covers(string root, BuildResult result, string path) =>
		Contains(root, path) ||
		result.RequestedProjects.Any(project => Contains(Path.GetDirectoryName(project)!, path));
	
	private static bool Contains(string root, string path) =>
		Protocol.PathComparer.Equals(root, path) ||
		path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
			OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
	
	private static string? FindProjectDirectory(string path)
	{
		for (var directory = Path.GetDirectoryName(path);
		     directory is not null;
		     directory = Path.GetDirectoryName(directory))
		{
			if (Directory.Exists(directory) && ProjectSearch.FindFiles(directory, "*.celp").Length > 0)
				return directory;
		}
		
		return null;
	}
	
	private async Task CheckContinuouslyAsync()
	{
		var ct = _stopping.Token;
		try
		{
			while (true)
			{
				await _changes.WaitAsync(ct);
				while (_changes.Wait(0))
				{
				}
				
				using var stopping =
					CancellationTokenSource.CreateLinkedTokenSource(ct, Volatile.Read(ref outdated).Token);
				
				try
				{
					await CheckAllAsync(stopping.Token);
				}
				catch (OperationCanceledException) when (!ct.IsCancellationRequested)
				{
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}
	
	private async Task CheckAllAsync(CancellationToken ct)
	{
		string[] roots;
		Dictionary<string, string> unsaved;
		Dictionary<string, (string Uri, int? Version)> opened;
		string? edited;
		lock (_lock)
		{
			edited = editedPath;
			roots = [.._roots];
			unsaved = _documents.ToDictionary(static pair => pair.Key, static pair => pair.Value.Text,
				Protocol.PathComparer);
			
			opened = _documents.ToDictionary(static pair => pair.Key,
				static pair => (pair.Value.Uri, pair.Value.Version), Protocol.PathComparer);
		}
		
		var openProjects = opened.Keys
			.Order(StringComparer.Ordinal)
			.SelectMany(path =>
				FindOwningProjects(path).Select(project => (Root: FindRoot(roots, path), Project: project)))
			.ToLookup(static entry => entry.Root, static entry => entry.Project);
		
		var editedFile = edited is null ? null : new EditedFile(edited, KeepResolved);
		foreach (var root in roots)
		{
			if (await RunAsync(root, builder => builder.BuildAsync(root, unsaved, ct, openProjects[root], editedFile),
				    ct) is not { } result)
				continue;
			
			lock (_lock)
				_results[root] = result;
			
			await PublishAsync(root, result, opened);
		}
		
		lock (_lock)
		{
			checkedTexts = unsaved;
			hasChecked = true;
			_resolvedFiles.Clear();
		}
		
		ReportProgress();
		if (refreshesTokens)
			await notify(Protocol.Request($"refresh-{++refreshCount}", "workspace/semanticTokens/refresh"));
		
		return;
		
		void KeepResolved(FileModel file)
		{
			if (!unsaved.TryGetValue(file.Path, out var text))
				return;
			
			lock (_lock)
				_resolvedFiles[file.Path] = (text, file);
			
			ReportProgress();
		}
	}
	
	private void ReportProgress() => Interlocked
		.Exchange(ref progressed, new(TaskCreationOptions.RunContinuationsAsynchronously))
		.SetResult();
	
	public async Task<CompletionProbe?> ProbeAsync(string path, string text, int offset, CancellationToken ct)
	{
		var probe = new CompletionProbe(path, offset);
		return await RunProbeAsync(path, text,
			(builder, target, unsaved) => builder.CompleteAsync(target, unsaved, probe, _stopping.Token), ct) is null
			? null
			: probe;
	}
	
	public async Task<IReadOnlyList<Diagnostic>> CheckTextAsync(string path, string text, CancellationToken ct)
	{
		var result = await RunProbeAsync(path, text,
			(builder, target, unsaved) => builder.BuildAsync(target, unsaved, _stopping.Token), ct);
		
		return
		[
			..result?.Projects
				  .SelectMany(static project => project.Diagnostics)
				  .Where(diagnostic => Protocol.PathComparer.Equals(diagnostic.SourceLocation.Source.FilePath, path)) ??
			  []
		];
	}
	
	private async Task<BuildResult?> RunProbeAsync(string path, string text,
		Func<Builder, string, Dictionary<string, string>, Task<BuildResult>> build, CancellationToken ct)
	{
		string? root;
		Dictionary<string, string> unsaved;
		lock (_lock)
		{
			root = FindRoot(_roots, path);
			unsaved = _documents.ToDictionary(static pair => pair.Key, static pair => pair.Value.Text,
				Protocol.PathComparer);
		}
		
		if (root is null)
			return null;
		
		unsaved[path] = text;
		var target = FindOwningProject(path) ?? root;
		using var stopping = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, ct);
		await _probing.WaitAsync(stopping.Token);
		try
		{
			foreach (var stale in _probers.Keys.Where(key => !Protocol.PathComparer.Equals(key, target)).ToList())
				_probers.Remove(stale);
			
			Volatile.Write(ref probedProject, target);
			return await RunAsync(_probers, target, builder => build(builder, target, unsaved));
		}
		finally
		{
			_probing.Release();
		}
	}
	
	private static string? FindOwningProject(string path) => FindOwningProjects(path) is [var project] ? project : null;
	
	private static List<string> FindOwningProjects(string path) => FindProjectDirectory(path) is { } directory
		? [..ProjectSearch.FindFiles(directory, "*.celp")]
		: [];
	
	private async Task<BuildResult?> RunAsync(string root, Func<Builder, Task<BuildResult>> build,
		CancellationToken ct)
	{
		await _building.WaitAsync(ct);
		try
		{
			return await RunAsync(_checkers, root, build);
		}
		finally
		{
			_building.Release();
		}
	}
	
	private async Task<BuildResult?> RunAsync(Dictionary<string, Checker> checkers, string root,
		Func<Builder, Task<BuildResult>> build)
	{
		BuildOptions options;
		lock (_lock)
			options = buildOptions;
		
		if (!checkers.TryGetValue(root, out var checker) || checker.Options != options)
		{
			var output = new CollectedOutput();
			checkers[root] = checker = new(new Builder(options, output) { RemembersProjects = true }, output, options);
		}
		
		var generation = Volatile.Read(ref projectGeneration);
		if (checker.Generation != generation)
		{
			checker.Builder.ForgetProjects();
			checker.Generation = generation;
		}
		
		checker.Output.Lines.Clear();
		BuildResult result;
		try
		{
			result = await CompilerThread.Run(() => build(checker.Builder));
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			checkers.Remove(root);
			await LogAsync(ErrorMessage, $"Checking '{root}' failed: {exception}");
			return null;
		}
		
		foreach (var line in checker.Output.Lines)
			await LogAsync(InfoMessage, line);
		
		return result;
	}
	
	public string? GetText(string uri) => TextAt(Protocol.ToPath(uri));
	
	public JsonArray ListProjects()
	{
		string[] roots;
		string[] opened;
		lock (_lock)
		{
			roots = [.._roots];
			opened = [.._documents.Keys.Order(StringComparer.Ordinal)];
		}
		
		return ProjectRequests.List(roots, opened.SelectMany(FindOwningProjects), TextAt);
	}
	
	private string? TextAt(string path)
	{
		lock (_lock)
		{
			if (_documents.TryGetValue(path, out var document))
				return document.Text;
		}
		
		return File.Exists(path) ? File.ReadAllText(path) : null;
	}
	
	private async Task PublishAsync(string root, BuildResult result,
		IReadOnlyDictionary<string, (string Uri, int? Version)> opened)
	{
		var byFile = new OrderedDictionary<string, JsonArray>(Protocol.PathComparer);
		foreach (var problem in result.ProjectDiagnostics)
		{
			foreach (var path in problem.Projects)
				DiagnosticsAt(path).Add(Protocol.ToLsp(problem, TextAt(path)));
		}
		
		foreach (var project in result.Projects)
		{
			foreach (var diagnostic in project.Diagnostics)
			{
				var diagnostics = DiagnosticsAt(diagnostic.SourceLocation.Source.FilePath is { Length: > 0 } file
					? file
					: project.ProjectPath);
				
				diagnostics.Add(Protocol.ToLsp(diagnostic));
				if (Protocol.ToUnnecessaryLsp(diagnostic) is { } unnecessary)
					diagnostics.Add(unnecessary);
			}
			
			foreach (var inactive in project.InactiveCode.Concat(
				         project.Models.SelectMany(static file => file.Model.InactiveCalls)))
				DiagnosticsAt(inactive.Source.FilePath).Add(Protocol.ToInactiveLsp(inactive));
		}
		
		foreach (var path in opened.Keys.Where(path => Covers(root, result, path)).Order(StringComparer.Ordinal))
			DiagnosticsAt(path);
		
		var current = new HashSet<string>(
			byFile.Keys.Where(path => Covers(root, result, path) || opened.ContainsKey(path)), Protocol.PathComparer);
		
		foreach (var (path, diagnostics) in byFile.Where(entry => current.Contains(entry.Key)))
			await PublishAsync(path, diagnostics, opened);
		
		foreach (var path in _published.GetValueOrDefault(root, []).Where(path => !current.Contains(path))
			         .Order(StringComparer.Ordinal))
			await PublishAsync(path, [], opened);
		
		_published[root] = current;
		
		JsonArray DiagnosticsAt(string path)
		{
			if (!byFile.TryGetValue(path, out var diagnostics))
				byFile[path] = diagnostics = [];
			
			return diagnostics;
		}
	}
	
	private Task PublishAsync(string path, JsonArray diagnostics,
		IReadOnlyDictionary<string, (string Uri, int? Version)> opened)
	{
		var parameters = new JsonObject { ["uri"] = Protocol.ToUri(path), ["diagnostics"] = diagnostics };
		if (opened.TryGetValue(path, out var document))
		{
			parameters["uri"] = document.Uri;
			if (document.Version is { } version)
				parameters["version"] = version;
		}
		
		var published = parameters.ToJsonString();
		lock (_lock)
		{
			if (_publishedDiagnostics.TryGetValue(path, out var previous) && previous == published)
				return Task.CompletedTask;
			
			_publishedDiagnostics[path] = published;
		}
		
		return notify(Protocol.Notification("textDocument/publishDiagnostics", parameters));
	}
	
	private Task LogAsync(int type, string message) =>
		notify(Protocol.Notification("window/logMessage", new JsonObject { ["type"] = type, ["message"] = message }));
}