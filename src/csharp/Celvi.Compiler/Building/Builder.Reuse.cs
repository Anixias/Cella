using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Celvi.Compiler.Linking;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Collections;

namespace Celvi.Compiler.Building;

public sealed partial class Builder
{
	private sealed record CachedProject
	(
		string Path,
		string Fingerprint,
		AssemblyInfo? Assembly,
		ImmutableArray<ProjectCheck> Checks,
		StateSnapshot State
	);
	
	private readonly List<CachedProject> _cache = [];
	private readonly Dictionary<string, (long Length, DateTime Written, string Hash)> _fileHashes = [];
	private TypePool? typePool;
	private StateSnapshot? initialState;
	
	internal TypePool? TypePool => typePool;
	
	private async Task<BuildResult> BuildProjectsAsync(
		OrderedDictionary<ProjectInfo, ImmutableArray<ProjectInfo>> projectDependencies,
		OrderedDictionary<ProjectInfo, SystemLinkPreference> linkPreferences, CancellationToken ct)
	{
		if (typePool is null)
		{
			typePool = new TypePool(ConversionTable.CreateNative(), new OperatorRegistry(), new SizeTable());
			initialState = typePool.CreateSnapshot();
		}
		
		var projectSymbols = new Dictionary<ProjectInfo, AssemblyInfo>();
		var succeeded = true;
		var isRebuilding = false;
		var position = 0;
		foreach (var (project, dependencies) in projectDependencies)
		{
			var isChecked = !_unchecked.Contains(project.FilePath);
			var fingerprint = $"{isChecked}|{generatesCode}|{GetFingerprint(project)}";
			if (!isRebuilding && position < _cache.Count && _cache[position] is var cached &&
			    cached.Path == project.FilePath && cached.Fingerprint == fingerprint)
			{
				_projects.AddRange(cached.Checks);
				if (cached.Assembly is { } reused)
				{
					projectSymbols[project] = reused;
					succeeded &= reused.Succeeded;
				}
				else
					succeeded = false;
				
				ReportStandardLibraryErrors(project, cached.Assembly);
				position++;
				continue;
			}
			
			if (!isRebuilding)
			{
				_cache.RemoveRange(position, _cache.Count - position);
				(position == 0 ? initialState! : _cache[position - 1].State).Restore();
				isRebuilding = true;
			}
			
			var checksBefore = _projects.Count;
			AssemblyInfo? built = null;
			if (isChecked && dependencies.All(projectSymbols.ContainsKey))
			{
				var dependencyInfo = dependencies.Select(dependency => projectSymbols[dependency]).ToList();
				var assemblyInfo = await BuildProject(project, dependencies, typePool, dependencyInfo,
					linkPreferences[project], ct);
				
				if (assemblyInfo.Succeeded || options.ChecksOnly)
					built = assemblyInfo;
			}
			
			if (built is { } assembly)
			{
				projectSymbols[project] = assembly;
				succeeded &= assembly.Succeeded;
			}
			else
				succeeded = false;
			
			ReportStandardLibraryErrors(project, built);
			_cache.Add(new(project.FilePath, fingerprint, built, [.._projects.Skip(checksBefore)],
				typePool.CreateSnapshot()));
			
			position++;
		}
		
		return new(succeeded, [.._projects], [..ShownProblems]);
	}
	
	private string GetFingerprint(ProjectInfo project)
	{
		var fingerprint = new StringBuilder();
		foreach (var path in CelviProject.FindSourceFiles(project.Directory).Prepend(project.FilePath))
		{
			fingerprint.Append(path).Append('|').Append(GetStamp(path)).Append('\n');
		}
		
		return fingerprint.ToString();
	}
	
	private string HashFile(string path)
	{
		var file = new FileInfo(path);
		if (_fileHashes.TryGetValue(path, out var known) && known.Length == file.Length &&
		    known.Written == file.LastWriteTimeUtc)
			return known.Hash;
		
		var bytes = File.ReadAllBytes(path);
		var hash = Hash(bytes.AsSpan(bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0));
		_fileHashes[path] = (file.Length, file.LastWriteTimeUtc, hash);
		return hash;
	}
	
	private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
	
	private string GetStamp(string path)
	{
		var content = openFiles.TryGetValue(Path.GetFullPath(path), out var text)
			? Hash(Encoding.UTF8.GetBytes(text))
			: HashFile(path);
		
		return probe is not null && IsEdited(path) ? $"probe {probeRun}|{content}" : content;
	}
	
	private bool IsEdited(string path) =>
		editedFile is not null && Path.GetFullPath(path).Equals(editedFile.Path, _pathComparison);
}