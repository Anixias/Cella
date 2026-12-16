using System.Collections.Immutable;
using System.Text;
using Celvi.Compiler.Linking;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.CodeGen;
using Celvi.Core.Collections;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Diagnostics;

namespace Celvi.Compiler.Building;

public sealed partial class Builder(BuildOptions options, IBuildOutput output)
{
	private static readonly StringComparison _pathComparison = OperatingSystem.IsWindows()
		? StringComparison.OrdinalIgnoreCase
		: StringComparison.Ordinal;
	
	public static string StandardLibraryDirectory => Path.Combine(AppContext.BaseDirectory, "lib", "std");
	
	internal string BundledDirectory { get; init; } = options.StandardLibraryDirectory ?? StandardLibraryDirectory;
	
	internal SemanticVersion CompilerVersion { get; init; } = SemanticVersion.Current;
	
	internal SemanticVersion OldestRead { get; init; } = Installation.OldestRead;
	
	private IEnumerable<string> FindStandardLibrary(StandardLibrary use) => use switch
	{
		StandardLibrary.Full =>
		[
			Path.Combine(BundledDirectory, "core", "core.celp"),
			Path.Combine(BundledDirectory, "os", "os.celp")
		],
		StandardLibrary.Core => [Path.Combine(BundledDirectory, "core", "core.celp")],
		_ => []
	};
	
	private readonly List<ProjectCheck> _projects = [];
	private readonly List<ProjectDiagnostic> _problems = [];
	private readonly List<Diagnostic> _standardLibraryErrors = [];
	private readonly List<string> _standardLibraryUsers = [];
	private readonly HashSet<string> _unchecked = [];
	private readonly Dictionary<string, string> _outputDirectories = [];
	private readonly Dictionary<string, string> _canonicalPaths = new(StringComparer.OrdinalIgnoreCase);
	
	private readonly Dictionary<string, (string Stamp, CelviProject? Project, List<ProjectDiagnostic> Errors)>
		_loadedProjects = [];
	
	private readonly Dictionary<string, (DateTime Stamp, List<string> Names)> _siblingProjects = [];
	private readonly Dictionary<string, List<string>> _foundProjects = [];
	private string? entryProjectPath;
	private string? programProjectPath;
	private string? programPath;
	private IReadOnlyDictionary<string, string> openFiles = new Dictionary<string, string>();
	private CompletionProbe? probe;
	private EditedFile? editedFile;
	private int probeRun;
	private bool generatesCode;
	private bool reportedStandardLibrary;
	
	public bool RemembersProjects { get; init; }
	
	public void ForgetProjects() => _foundProjects.Clear();
	
	private IEnumerable<string> FindProjects(string directory)
	{
		if (!RemembersProjects)
			return ProjectSearch.FindProjects(directory);
		
		if (!_foundProjects.TryGetValue(directory, out var found))
			_foundProjects[directory] = found = [..ProjectSearch.FindProjects(directory)];
		
		return found.Where(File.Exists);
	}
	
	public async Task<BuildResult> CompleteAsync(string sourcePath, IReadOnlyDictionary<string, string> unsavedFiles,
		CompletionProbe completion, CancellationToken ct = default)
	{
		probe = completion;
		probeRun++;
		try
		{
			return await BuildAsync(sourcePath, unsavedFiles, ct, edited: new(completion.Path));
		}
		finally
		{
			probe = null;
		}
	}
	
	public async Task<BuildResult> BuildAsync(string sourcePath,
		IReadOnlyDictionary<string, string>? unsavedFiles = null, CancellationToken ct = default,
		IEnumerable<string>? openProjects = null, EditedFile? edited = null)
	{
		editedFile = edited;
		_projects.Clear();
		_problems.Clear();
		_standardLibraryErrors.Clear();
		_standardLibraryUsers.Clear();
		_unchecked.Clear();
		reportedStandardLibrary = false;
		openFiles = unsavedFiles ?? new Dictionary<string, string>();
		if (!Directory.Exists(sourcePath) && !File.Exists(sourcePath))
		{
			output.WriteLine($"'{sourcePath}' not found");
			return Fail();
		}
		
		// Phase 0a: Project collection
		var projectPaths = new OrderedSet<string>();
		
		if (ProjectSearch.FindSolution(sourcePath) is { } solution)
			projectPaths.UnionWith(await ReadSolutionAsync(solution, ct));
		else if (Directory.Exists(sourcePath))
			projectPaths.UnionWith(FindProjects(sourcePath));
		else if (CelviProject.IsProjectFile(sourcePath))
			projectPaths.Add(sourcePath);
		else
		{
			output.WriteLine($"'{sourcePath}' is not a project file");
			return Fail();
		}
		
		projectPaths.UnionWith(openProjects ?? []);
		if (projectPaths.Count == 0)
		{
			ReportProblems();
			if (!HasErrors)
				output.WriteLine($"No projects found in '{sourcePath}'");
			
			return Fail();
		}
		
		// Phase 0b: Dependency graph
		var dependencyGraph = await MapDependenciesAsync(projectPaths, ct);
		
		var (ordered, blocked) = dependencyGraph.GetResolutionOrder();
		ValidateReferences(dependencyGraph, blocked);
		var projectDependencies = new OrderedDictionary<ProjectInfo, ImmutableArray<ProjectInfo>>(
			PutEditedLast(ordered, dependencyGraph)
				.Concat(blocked)
				.Select(p => KeyValuePair.Create(p, dependencyGraph.GetDependencies(p).ToImmutableArray())));
		
		AssignBundledOutputs(projectDependencies);
		var builtInFlags = BuildFlags.Create(options.Target, options.OptimizeMode);
		var linkPreferences = FindLinkPreferences(projectDependencies);
		foreach (var (project, preference) in linkPreferences)
		{
			if (project.Project is { Referenceable: true, OutputType: var type } && type.IsExecutable() &&
			    preference == SystemLinkPreference.Static)
				_problems.Add(ProjectDiagnostic.In(project.FilePath,
					"A referenceable executable can't link the C runtime statically"));
		}
		
		ValidateFlags(projectDependencies.Keys, builtInFlags, options.FlagOverrides);
		ValidateOutputNames(projectDependencies);
		ValidateLibraryNames(projectDependencies.Keys);
		ReportProblems();
		
		var roots = FindRoots(projectDependencies);
		if (roots.Count == 0 && (options.Entry is not null || options.RequiresProgram))
			return Fail();
		
		if (options.Entry is not null)
		{
			if (roots is not [var root])
			{
				output.WriteLine("'--entry' needs exactly one project to build");
				return Fail();
			}
			
			entryProjectPath = root.FilePath;
		}
		
		programProjectPath = null;
		programPath = null;
		if (options.RequiresProgram)
		{
			if (FindProgram(roots, sourcePath) is not { } program)
				return Fail();
			
			programProjectPath = program.FilePath;
		}
		
		_unchecked.UnionWith(_problems.Where(static problem => problem.StopsChecking)
			.SelectMany(static problem => problem.Projects));
		
		generatesCode = !HasErrors;
		var result = await BuildProjectsAsync(projectDependencies, linkPreferences, ct);
		return result with
		{
			Succeeded = result.Succeeded && !HasErrors,
			ProgramPath = programPath,
			RequestedProjects = [..projectPaths]
		};
	}
	
	private IEnumerable<ProjectInfo> PutEditedLast(List<ProjectInfo> ordered, DependencyGraph<ProjectInfo> graph)
	{
		if (editedFile is null)
			return ordered;
		
		var affected = new HashSet<ProjectInfo>();
		foreach (var project in ordered)
		{
			if (editedFile.Path.StartsWith(project.Directory + Path.DirectorySeparatorChar, _pathComparison) ||
			    graph.GetDependencies(project).Any(affected.Contains))
				affected.Add(project);
		}
		
		return ordered.OrderBy(affected.Contains);
	}
	
	private void ValidateReferences(DependencyGraph<ProjectInfo> graph, List<ProjectInfo> blocked)
	{
		var reported = new HashSet<ProjectInfo>();
		foreach (var project in blocked.OrderBy(static project => project.FilePath, StringComparer.Ordinal))
		{
			if (reported.Contains(project) || graph.FindCycle(project) is not { } cycle)
				continue;
			
			reported.UnionWith(cycle);
			var names = cycle.Append(cycle[0]).Select(static member => Path.GetFileName(member.FilePath));
			_problems.Add(ProjectDiagnostic.About($"Project references form a cycle: {string.Join(" -> ", names)}",
					cycle.Select(static member => member.FilePath)) with
				{
					StopsChecking = true
				});
		}
	}
	
	private static List<ProjectInfo> FindRoots(OrderedDictionary<ProjectInfo, ImmutableArray<ProjectInfo>> dependencies)
	{
		var used = dependencies.Values.SelectMany(static items => items).ToHashSet();
		return
		[
			..dependencies.Keys.Where(project => !used.Contains(project))
				.OrderBy(static project => project.FilePath, StringComparer.Ordinal)
		];
	}
	
	private ProjectInfo? FindProgram(List<ProjectInfo> roots, string sourcePath)
	{
		if (options.Entry is not null)
			return roots[0];
		
		switch (roots.Where(static project => project.Project.OutputType.IsExecutable()).ToList())
		{
			case [var program]:
				return program;
			
			case []:
				output.WriteLine(roots is [var library]
					? $"'{library.Name}' is a library"
					: $"No programs found in '{sourcePath}'");
				
				return null;
			
			case var programs:
				var folder = Directory.Exists(sourcePath)
					? sourcePath
					: Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
				
				var names = programs.Select(project => $"'{Path.GetRelativePath(folder, project.FilePath)}'");
				output.WriteLine($"'{sourcePath}' has several programs: {string.Join(", ", names)}");
				return null;
		}
	}
	
	private bool HasErrors => _problems.Any(static problem => problem.Severity == DiagnosticSeverity.Error);
	
	private IEnumerable<ProjectDiagnostic> ShownProblems => _problems.Where(problem => !IsHidden(problem));
	
	private bool IsFromStandardLibrary(ProjectDiagnostic problem) =>
		problem.Projects is [_, ..] && problem.Projects.All(IsBundled);
	
	private bool IsHidden(ProjectDiagnostic problem) =>
		problem.Severity != DiagnosticSeverity.Error && IsFromStandardLibrary(problem);
	
	private bool IsStandardLibraryError(ProjectDiagnostic problem) =>
		problem.Severity == DiagnosticSeverity.Error && IsFromStandardLibrary(problem);
	
	private ProjectDiagnostic StandardLibraryProblem =>
		ProjectDiagnostic.About($"Standard library in '{BundledDirectory}' has errors", _standardLibraryUsers);
	
	private void ReportProblems()
	{
		var firstError = _problems.FindIndex(IsStandardLibraryError);
		if (firstError >= 0 && !reportedStandardLibrary)
		{
			reportedStandardLibrary = true;
			_problems.Insert(firstError, StandardLibraryProblem);
		}
		
		foreach (var problem in ShownProblems)
			output.WriteLine(problem.Text);
	}
	
	private void AddProblem(ProjectDiagnostic problem)
	{
		if (IsStandardLibraryError(problem))
			AddStandardLibraryProblem();
		
		_problems.Add(problem);
		if (!IsHidden(problem))
			output.WriteLine(problem.Text);
	}
	
	private void AddStandardLibraryProblem()
	{
		if (reportedStandardLibrary)
			return;
		
		reportedStandardLibrary = true;
		AddProblem(StandardLibraryProblem);
	}
	
	private void ReportStandardLibraryErrors(ProjectInfo project, AssemblyInfo? built)
	{
		if (!IsBundled(project) || built is { Succeeded: true })
			return;
		
		AddStandardLibraryProblem();
		output.Report(_standardLibraryErrors);
		_standardLibraryErrors.Clear();
	}
	
	private BuildResult Fail() => new(false, [.._projects], [..ShownProblems]);
	
	private void AssignBundledOutputs(OrderedDictionary<ProjectInfo, ImmutableArray<ProjectInfo>> dependencies)
	{
		_outputDirectories.Clear();
		var used = dependencies.Values.SelectMany(static items => items).ToHashSet();
		foreach (var root in dependencies.Keys.Where(project => !used.Contains(project))
			         .OrderBy(static project => project.FilePath, StringComparer.Ordinal))
		{
			var reached = new HashSet<ProjectInfo>();
			var pending = new Stack<ProjectInfo>(dependencies.GetValueOrDefault(root, []));
			while (pending.TryPop(out var next))
			{
				if (!reached.Add(next))
					continue;
				
				if (IsBundled(next))
					_outputDirectories.TryAdd(next.FilePath, Path.Combine(root.Directory, "obj", "std", next.Name));
				
				foreach (var dependency in dependencies.GetValueOrDefault(next, []))
					pending.Push(dependency);
			}
		}
	}
	
	private string GetEntryDirectory(ProjectInfo project) =>
		Path.Combine(project.Directory, "obj", "entry", options.Entry!);
	
	private string GetOutputDirectory(ProjectInfo project) =>
		_outputDirectories.GetValueOrDefault(project.FilePath, project.Directory);
	
	private static string GetOutputBaseName(ProjectInfo project) => project.Project.AssemblyName ?? project.Name;
	
	private string? bundledPrefix;
	
	private string BundledPrefix =>
		bundledPrefix ??= GetCanonicalPath(BundledDirectory) + Path.DirectorySeparatorChar;
	
	private bool IsBundled(ProjectInfo project) => IsBundled(project.FilePath);
	
	private bool IsBundled(string path) => path.StartsWith(BundledPrefix, _pathComparison);
	
	private string GetIdentity(ProjectInfo project) => IsBundled(project) ? $"std/{project.Name}" : project.Name;
	
	private OrderedDictionary<ProjectInfo, SystemLinkPreference> FindLinkPreferences(
		OrderedDictionary<ProjectInfo, ImmutableArray<ProjectInfo>> dependencies)
	{
		var used = dependencies.Values.SelectMany(static items => items).ToHashSet();
		var programs = new OrderedDictionary<ProjectInfo, List<ProjectInfo>>(dependencies.Keys
			.Select(static project => KeyValuePair.Create(project, new List<ProjectInfo>())));
		
		foreach (var root in dependencies.Keys.Where(project => !used.Contains(project)))
		{
			var reached = new HashSet<ProjectInfo>();
			var pending = new Stack<ProjectInfo>([root]);
			while (pending.TryPop(out var next))
			{
				if (!reached.Add(next))
					continue;
				
				programs[next].Add(root);
				foreach (var dependency in dependencies.GetValueOrDefault(next, []))
					pending.Push(dependency);
			}
			
			if (root.Project.SystemLinkPreference != SystemLinkPreference.Static)
				continue;
			
			foreach (var library in reached.Where(project => project != root &&
			                                                 project.Project.OutputType ==
			                                                 ProjectOutputType.SharedLibrary)
				         .OrderBy(static project => project.FilePath, StringComparer.Ordinal))
			{
				_problems.Add(ProjectDiagnostic.About(
					$"'{root.FilePath}' links the C runtime statically, so it can't use the shared library " +
					$"'{library.FilePath}'", root.FilePath, library.FilePath));
			}
		}
		
		var preferences = new OrderedDictionary<ProjectInfo, SystemLinkPreference>();
		foreach (var (project, roots) in programs)
		{
			var chosen = roots.Select(static root => root.Project.SystemLinkPreference).ToOrderedSet();
			if (chosen.Count > 1)
			{
				var names = roots.Select(static root => $"'{root.FilePath}'").Order(StringComparer.Ordinal).ToList();
				_problems.Add(ProjectDiagnostic.About(
					$"'{project.FilePath}' is used by {string.Join(", ", names[..^1])} and {names[^1]}, " +
					"which link the C runtime differently",
					[project.FilePath, ..roots.Select(static root => root.FilePath)]));
			}
			
			preferences[project] = chosen.FirstOrDefault(project.Project.SystemLinkPreference);
		}
		
		return preferences;
	}
	
	private void ValidateOutputNames(OrderedDictionary<ProjectInfo, ImmutableArray<ProjectInfo>> dependencies)
	{
		var reported = new HashSet<string>();
		foreach (var project in dependencies.Keys)
		{
			var closure = new HashSet<ProjectInfo>();
			var pending = new Stack<ProjectInfo>([project]);
			while (pending.TryPop(out var next))
			{
				if (!closure.Add(next))
					continue;
				
				foreach (var dependency in dependencies.GetValueOrDefault(next, []))
					pending.Push(dependency);
			}
			
			var clashes = closure
				.Where(project => !IsBundled(project))
				.GroupBy(GetOutputBaseName, StringComparer.OrdinalIgnoreCase)
				.Where(static sameName => sameName.Count() > 1)
				.OrderBy(static sameName => sameName.Key, StringComparer.OrdinalIgnoreCase);
			
			foreach (var sameName in clashes)
			{
				var paths = sameName.Select(static clash => $"'{clash.FilePath}'").Order(StringComparer.Ordinal)
					.ToList();
				
				var described = $"{string.Join(", ", paths[..^1])} and {paths[^1]}";
				if (reported.Add(described))
					_problems.Add(ProjectDiagnostic.About(
						$"Projects {described} {(paths.Count == 2 ? "both" : "all")} build '{sameName.Key}'",
						sameName.Select(static clash => clash.FilePath)));
			}
		}
	}
	
	private void ValidateLibraryNames(IEnumerable<ProjectInfo> projects)
	{
		foreach (var project in projects.OrderBy(static project => project.FilePath, StringComparer.Ordinal))
		{
			var name = GetOutputBaseName(project);
			if (project.Project.OutputType != ProjectOutputType.SharedLibrary || Ascii.IsValid(name))
				continue;
			
			_problems.Add(ProjectDiagnostic.About(
				$"The shared library name '{name}' in '{project.FilePath}' must be ASCII", project.FilePath));
		}
	}
	
	private Dictionary<string, bool> CreateFlags(CelviProject project)
	{
		var flags = BuildFlags.Create(options.Target, options.OptimizeMode);
		flags["boundsChecks"] = BuildFlags.ChecksBounds(project);
		flags["overflowChecks"] = BuildFlags.ChecksOverflow(project, options.OptimizeMode);
		foreach (var (name, value) in project.Flags ?? [])
			flags[name] = options.FlagOverrides.GetValueOrDefault(name, value);
		
		return flags;
	}
	
	private void ValidateFlags(IEnumerable<ProjectInfo> projects, IReadOnlyDictionary<string, bool> builtIn,
		IReadOnlyDictionary<string, bool> overrides)
	{
		var declared = new HashSet<string>();
		foreach (var project in projects)
		{
			foreach (var name in project.Project.FlagNames)
			{
				var problem = builtIn.ContainsKey(name) ? $"Flag '{name}' is built in"
					: BuildFlags.IsValidName(name) ? null
					: $"'{name}' is not a valid flag name";
				
				if (problem is null)
				{
					declared.Add(name);
					continue;
				}
				
				_problems.Add(ProjectDiagnostic.In(project.FilePath, problem));
			}
		}
		
		foreach (var name in overrides.Keys.Where(name => builtIn.ContainsKey(name) || !declared.Contains(name))
			         .Order(StringComparer.Ordinal))
		{
			_problems.Add(ProjectDiagnostic.About(builtIn.ContainsKey(name)
				? $"Cannot set built-in flag '{name}'"
				: $"Flag '{name}' not found"));
		}
	}
	
	private void CheckVersion(string path, CelviProject project)
	{
		if (project.CelviVersion is not { } pin || SemanticVersion.Parse(pin) is not { } version)
			return;
		
		if (version.CompareTo(CompilerVersion) > 0)
			_problems.Add(ProjectDiagnostic.In(path, $"Pinned to Celvi {pin}, newer than this compiler"));
		else if (version.CompareMinor(OldestRead) < 0)
			_problems.Add(ProjectDiagnostic.In(path, $"Pinned to Celvi {pin}, older than this compiler reads") with
			{
				Severity = DiagnosticSeverity.Warning
			});
	}
	
	private static string GetCanonicalPath(string path)
	{
		var full = Path.GetFullPath(path);
		if (!OperatingSystem.IsWindows() || Path.GetPathRoot(full) is not { Length: > 0 } root)
			return full;
		
		var canonical = root.ToUpperInvariant();
		foreach (var part in full[root.Length..]
			         .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
		{
			var match = Directory.Exists(canonical)
				? Directory.EnumerateFileSystemEntries(canonical, part).Min(StringComparer.Ordinal)
				: null;
			
			canonical = match ?? Path.Combine(canonical, part);
		}
		
		return canonical;
	}
	
	private string FindCanonicalPath(string path)
	{
		var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
		return OperatingSystem.IsWindows() && Path.GetPathRoot(full) is { Length: > 0 } ? Canonicalize(full) : full;
	}
	
	private string Canonicalize(string full)
	{
		if (_canonicalPaths.TryGetValue(full, out var known))
			return known;
		
		if (Path.GetDirectoryName(full) is not { } parent)
			return full.ToUpperInvariant();
		
		var parentPath = Canonicalize(parent);
		var name = Path.GetFileName(full);
		var match = Directory.Exists(parentPath)
			? Directory.EnumerateFileSystemEntries(parentPath, name).Min(StringComparer.Ordinal)
			: null;
		
		if (match is null)
			return Path.Combine(parentPath, name);
		
		_canonicalPaths[full] = match;
		return match;
	}
	
	private async Task<List<string>> ReadSolutionAsync(string solution, CancellationToken ct)
	{
		var path = FindCanonicalPath(solution);
		return CelviSolution.Read(path, await ReadTextAsync(path, ct), _problems);
	}
	
	private async Task<CelviProject?> LoadProjectAsync(string path, CancellationToken ct)
	{
		var stamp = openFiles.TryGetValue(Path.GetFullPath(path), out var text)
			? "text:" + text
			: new FileInfo(path) is { Exists: true } file
				? $"file:{file.Length}:{file.LastWriteTimeUtc.Ticks}"
				: null;
		
		if (stamp is not null && _loadedProjects.TryGetValue(path, out var cached) && cached.Stamp == stamp)
		{
			_problems.AddRange(cached.Errors);
			return cached.Project;
		}
		
		var errors = new List<ProjectDiagnostic>();
		CelviProject? loaded;
		await using (var stream = await OpenProjectFileAsync(path, ct))
			loaded = await CelviProject.LoadAsync(stream, path, errors);
		
		if (stamp is not null)
			_loadedProjects[path] = (stamp, loaded, errors);
		
		_problems.AddRange(errors);
		return loaded;
	}
	
	private List<string> FindSiblingProjects(string path)
	{
		var stamp = Directory.GetLastWriteTimeUtc(Path.GetDirectoryName(path) ?? ".");
		if (_siblingProjects.TryGetValue(path, out var cached) && cached.Stamp == stamp)
			return cached.Names;
		
		List<string> names = [..CelviProject.FindSiblingProjects(path)];
		_siblingProjects[path] = (stamp, names);
		return names;
	}
	
	private async Task<DependencyGraph<ProjectInfo>> MapDependenciesAsync(OrderedSet<string> projectPaths,
		CancellationToken ct)
	{
		var projectLookup = new Dictionary<string, ProjectInfo>();
		var projectDependencies = new OrderedDictionary<ProjectInfo, OrderedSet<string>>();
		var projectQueue = new Queue<string>(projectPaths.Select(FindCanonicalPath));
		var processedPaths = new HashSet<string>();
		var graph = new DependencyGraph<ProjectInfo>();
		var failed = new HashSet<string>();
		var missingLibrary = new List<string>();
		
		// Collect projects
		while (projectQueue.Count > 0)
		{
			var path = projectQueue.Dequeue();
			if (!processedPaths.Add(path))
				continue;
			
			var loaded = await LoadProjectAsync(path, ct);
			if (loaded is null)
			{
				failed.Add(path);
				continue;
			}
			
			if (FindSiblingProjects(path).Select(static name => $"'{name}'").ToList() is [_, ..] siblings)
				_problems.Add(ProjectDiagnostic.In(path, $"Cannot share a directory with {string.Join(", ", siblings)}")
					with
					{
						StopsChecking = true
					});
			
			var project = loaded.Resolve(path, CreateFlags(loaded), _problems);
			CheckVersion(path, project);
			if (project.StandardLibrary != StandardLibrary.None && !IsBundled(path))
				_standardLibraryUsers.Add(path);
			
			var projectDirectory = Path.GetDirectoryName(path) ?? string.Empty;
			var projectName = Path.GetFileNameWithoutExtension(path);
			var projectInfo = new ProjectInfo(path, projectDirectory, projectName, project);
			graph.Add(projectInfo);
			projectLookup[path] = projectInfo;
			
			foreach (var library in FindStandardLibrary(project.StandardLibrary))
			{
				if (!File.Exists(library))
				{
					if (missingLibrary.LastOrDefault() != path)
						missingLibrary.Add(path);
					
					continue;
				}
				
				var libraryPath = FindCanonicalPath(library);
				projectDependencies.GetOrAdd(projectInfo).Add(libraryPath);
				if (!processedPaths.Contains(libraryPath))
					projectQueue.Enqueue(libraryPath);
			}
			
			// Queue dependencies to be collected
			if (project.ProjectReferences is not { } references)
				continue;
			
			foreach (var alias in references.Select(static reference => reference.Alias).OfType<string>())
			{
				if (!BuildFlags.IsValidName(alias) || NativeSymbols.IsBuiltInName(alias))
					_problems.Add(ProjectDiagnostic.In(path, $"'{alias}' is not a valid alias"));
			}
			
			foreach (var alias in references.Select(static reference => reference.Alias).OfType<string>()
				         .GroupBy(static alias => alias).Where(static sameAlias => sameAlias.Count() > 1))
				_problems.Add(ProjectDiagnostic.In(path, $"'{alias.Key}' names more than one project reference"));
			
			foreach (var reference in references)
			{
				var dependencyPath = FindCanonicalPath(Path.Combine(projectDirectory, reference.Path!));
				if (!File.Exists(dependencyPath))
				{
					_problems.Add(ProjectDiagnostic.In(path, $"Project '{reference.Path}' not found") with
					{
						StopsChecking = true
					});
					
					continue;
				}
				
				if (!CelviProject.IsProjectFile(dependencyPath))
				{
					_problems.Add(ProjectDiagnostic.In(path, $"'{reference.Path}' is not a project file") with
					{
						StopsChecking = true
					});
					
					continue;
				}
				
				projectDependencies.GetOrAdd(projectInfo).Add(dependencyPath);
				
				if (!processedPaths.Contains(dependencyPath))
					projectQueue.Enqueue(dependencyPath);
			}
		}
		
		if (missingLibrary.Count > 0)
			_problems.Add(ProjectDiagnostic.About($"Standard library not found in '{BundledDirectory}'",
					missingLibrary) with
				{
					StopsChecking = true
				});
		
		// Map project dependencies
		foreach (var (project, dependencies) in projectDependencies)
		{
			foreach (var dependency in dependencies)
			{
				if (!projectLookup.TryGetValue(dependency, out var target))
				{
					if (failed.Contains(dependency))
						_unchecked.Add(project.FilePath);
					
					continue;
				}
				
				if (target.Project.OutputType.IsExecutable() && target.Project.Referenceable != true)
					_problems.Add(ProjectDiagnostic.In(project.FilePath,
							$"'{target.FilePath}' is an executable without '{nameof(CelviProject.Referenceable)} = true'")
						with
						{
							StopsChecking = true
						});
				
				graph.AddDependency(project, target);
			}
		}
		
		return graph;
	}
	
	private readonly record struct AssemblyInfo
	(
		AssemblySymbol AssemblySymbol,
		ProjectOutputType OutputType,
		string? OutputPath,
		bool Succeeded
	)
	{
		public ImmutableArray<AssemblyInfo> Dependencies { get; init; } = [];
		public ImmutableArray<LoweredFunction> GenericFunctions { get; init; } = [];
		public RuntimeChecks Checks { get; init; }
		public IReadOnlySet<GlobalSymbol> ExportedStatics { get; init; } = ImmutableHashSet<GlobalSymbol>.Empty;
		public bool HasStaticDrops { get; init; }
		public IReadOnlySet<Symbol> Exports { get; init; } = ImmutableHashSet<Symbol>.Empty;
		public ImmutableArray<ExportName> ExportNames { get; init; } = [];
		public ImmutableArray<string> PlainNames { get; init; } = [];
		public ImmutableArray<string> ContainedLibraries { get; init; } = [];
		public ImmutableArray<string> LibraryFiles { get; init; } = [];
		public string? DebugSymbols { get; init; }
		public string? Bitcode { get; init; }
		public ImmutableArray<string> ImportedFunctions { get; init; } = [];
		public ImmutableArray<string> ImportedGlobals { get; init; } = [];
		public string? Directory { get; init; }
		public string? ProjectPath { get; init; }
		public ImmutableArray<string> Content { get; init; } = [];
		public string Name => AssemblySymbol.Name;
	}
	
	private static OrderedTable<string, List<AssemblyInfo>> FindProviders(
		ImmutableArray<AssemblyInfo> dependencies) => dependencies
		.Where(static dependency => dependency.OutputType != ProjectOutputType.StaticLibrary)
		.SelectMany(static dependency => dependency.ContainedLibraries
			.Select(library => (Library: library, Provider: dependency)))
		.GroupBy(static pair => pair.Library)
		.Select(static group => KeyValuePair.Create(group.Key,
			group.Select(static pair => pair.Provider).FirstOfEach(static p => p.Name).ToList()))
		.ToOrderedTable();
	
	private static string DescribeProjects(IReadOnlyList<string> names) => names.Count == 2
		? $"both '{names[0]}' and '{names[1]}'"
		: $"{string.Join(", ", names.SkipLast(1).Select(static name => $"'{name}'"))} and '{names[^1]}'";
	
	private static ImmutableArray<string> GetPlainNames(AssemblySymbol assembly) =>
	[
		..assembly.SymbolTable.DeclarationSymbols.Values
			.Select(static symbol => symbol switch
			{
				FunctionSymbol { Syntax: FunctionNode, IsWeak: false } function => function.ExternalName,
				GlobalSymbol { IsImport: false } global => global.ExternalName,
				_ => null
			})
			.OfType<string>()
			.ToOrderedSet()
	];
	
	private static IEnumerable<FunctionInfo> GetWeakDefinitions(AssemblySymbol assembly) =>
		assembly.SignatureTable.Functions.Values.Where(static info =>
			info.Symbol is { IsWeak: true, ExternalName: not null });
	
	private static ImmutableArray<AssemblyInfo> CollectDependencies(ImmutableArray<AssemblyInfo> dependencies)
	{
		var collected = new List<AssemblyInfo>();
		var seen = new HashSet<AssemblySymbol>();
		Collect(dependencies);
		return [..collected];
		
		void Collect(ImmutableArray<AssemblyInfo> items)
		{
			foreach (var item in items)
			{
				if (!seen.Add(item.AssemblySymbol))
					continue;
				
				collected.Add(item);
				Collect(item.Dependencies);
			}
		}
	}
	
	private static ImmutableArray<AssemblyInfo> OrderForDrops(ImmutableArray<AssemblyInfo> dependencies)
	{
		var ordered = new List<AssemblyInfo>();
		var seen = new HashSet<AssemblySymbol>();
		Visit(dependencies);
		ordered.Reverse();
		return [..ordered];
		
		void Visit(ImmutableArray<AssemblyInfo> items)
		{
			foreach (var item in items)
			{
				if (!seen.Add(item.AssemblySymbol))
					continue;
				
				Visit(item.Dependencies);
				ordered.Add(item);
			}
		}
	}
	
	private static IEnumerable<Symbol> GetLibrarySymbols(AssemblyInfo library) =>
		library.AssemblySymbol.SignatureTable.Functions.Keys
			.Concat<Symbol>(library.AssemblySymbol.SignatureTable.Globals.Keys)
			.Concat(library.ExportedStatics);
	
	private static Dictionary<string, string> FindAliases(ProjectInfo project,
		ImmutableArray<AssemblyInfo> dependencies)
	{
		var aliases = new Dictionary<string, string>();
		foreach (var reference in project.Project.ProjectReferences ?? [])
		{
			if (reference is not { Path: { } path, Alias: { } alias })
				continue;
			
			var target = GetCanonicalPath(Path.Combine(project.Directory, path));
			if (dependencies.FirstOrDefault(dependency => dependency.ProjectPath == target) is
			    { AssemblySymbol: { } symbol })
				aliases[symbol.Name] = alias;
		}
		
		return aliases;
	}
}