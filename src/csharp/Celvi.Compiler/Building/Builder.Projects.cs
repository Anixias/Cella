using System.Collections.Immutable;
using Celvi.Compiler.Linking;
using Celvi.Compiler.Projects;
using Celvi.Core.Analysis;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.CodeGen;
using Celvi.Core.Collections;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Compiler.Building;

public sealed partial class Builder
{
	private static SemanticModel CreateModel(string path, ResolvedFileNode? file,
		Dictionary<string, List<(Token Name, Symbol Symbol)>> names, TypePool typePool, SignatureCollector signatures,
		Resolver resolver) => new(path, file, names.GetValueOrDefault(path, []),
		signatures.FindFunctionInfo, signatures.GetGlobalInfo, signatures.DescribeTypeConstant, typePool.GetCaseValue,
		signatures.FindImports, signatures.Evaluator.FoldFunction, resolver.FindSignatureExpressions(path),
		property => typePool.TryGetTypeOfMember(property, out var type) ? type : null);
	
	private async Task<AssemblyInfo> BuildProject(ProjectInfo project, ImmutableArray<ProjectInfo> references,
		TypePool typePool, IEnumerable<AssemblyInfo> dependencies, SystemLinkPreference linkPreference,
		CancellationToken ct)
	{
		var targetTriple = options.Target;
		var optimizeMode = options.OptimizeMode;
		
		// Phase 1: File parsing
		var isEntry = options.Entry is not null && project.FilePath == entryProjectPath;
		var outputType = isEntry ? ProjectOutputType.Executable : project.Project.OutputType;
		var isReferenceable = !isEntry && project.Project.Referenceable == true && outputType.IsExecutable();
		var entryPointName = isEntry ? options.Entry : outputType.IsExecutable() ? SignatureCollector.MainName : null;
		var flags = CreateFlags(project.Project);
		var (files, projectImports, parseDiagnostics, inactiveCode) =
			await ProcessProject(project, references, flags, ct);
		
		ImmutableArray<ImportExpression> ownPrelude = options.ChecksOnly
			? [..await ParseImportList(project, nameof(CelviProject.Prelude), flags, new DiagnosticList(), ct)]
			: [];
		
		var naming = new NamingChecker(NamingRules.Create(project.Project.Naming));
		var diagnostics = new List<DiagnosticList>
		{
			parseDiagnostics,
			new(files.SelectMany(naming.Check))
		};
		
		if (files.Length == 0)
		{
			if (ReportErrors(project, diagnostics))
				return new(new(GetIdentity(project), SymbolTable.Empty, SignatureTable.Empty, null), outputType, null,
					false);
			
			if (!outputType.IsExecutable())
				return new(new(GetIdentity(project), SymbolTable.Empty, SignatureTable.Empty, null), outputType, null,
					true);
			
			Report(project, [
				new(DiagnosticSeverity.Error, SourceLocation.None,
					$"The program has no '{entryPointName}' function")
			]);
			
			return new(new(GetIdentity(project), SymbolTable.Empty, SignatureTable.Empty, null), outputType, null,
				false);
		}
		
		var dependencyList = dependencies.ToImmutableArray();
		var dependencySymbols = dependencyList.Select(static d => d.AssemblySymbol).ToImmutableArray();
		var allDependencies = CollectDependencies(dependencyList);
		var dropOrder = OrderForDrops(dependencyList);
		var providers = FindProviders(allDependencies);
		if (outputType != ProjectOutputType.StaticLibrary)
		{
			var duplicated = providers
				.Where(static pair => pair.Value.Count > 1)
				.Select(static pair =>
					$"'{pair.Key}' is linked into {DescribeProjects([..pair.Value.Select(static p => p.Name)])}")
				.ToList();
			
			foreach (var problem in duplicated.Select(problem => ProjectDiagnostic.In(project.FilePath, problem)))
			{
				AddProblem(problem);
				generatesCode = false;
			}
		}
		
		var contained = outputType == ProjectOutputType.StaticLibrary
			? []
			: allDependencies
				.Where(dependency => dependency.OutputType == ProjectOutputType.StaticLibrary &&
				                     !providers.ContainsKey(dependency.Name))
				.ToList();
		
		var objDir = Path.Combine(isEntry ? GetEntryDirectory(project) : GetOutputDirectory(project), "obj");
		var outputConfig = new OutputConfig(objDir, project.Name, options.EmitsIr, options.EmitsAssembly);
		var targetConfig = new TargetConfig(targetTriple.ToLlvm(), targetTriple.ToSystem(),
			targetTriple.ToArchitecture(),
			Features: targetTriple.ToLlvmFeatures());
		
		var codeGenConfig = new CodeGenConfig(outputConfig, targetConfig, optimizeMode)
		{
			Checks = new(BuildFlags.ChecksBounds(project.Project),
				BuildFlags.ChecksOverflow(project.Project, optimizeMode)),
			DebugInfo = project.Project.DebugInfo ?? true,
			ExportsSymbols = outputType != ProjectOutputType.StaticLibrary,
			WritesBitcode = outputType == ProjectOutputType.StaticLibrary && optimizeMode == OptimizeMode.Release,
			StartFunction = isReferenceable ? Mangling.MangleStart(GetIdentity(project)) : null
		};
		
		var pointerBitSize = targetTriple.PointerBitSize;
		
		// Phase 2b: Signature collection
		// TODO Allow configuring entry point name?
		var indirectSymbols = allDependencies
			.Select(static d => d.AssemblySymbol)
			.Where(symbol => !dependencySymbols.Contains(symbol))
			.ToImmutableArray();
		
		var names = new Dictionary<string, List<(Token Name, Symbol Symbol)>>();
		var recordName = options.ChecksOnly
			? (name, symbol) => names.GetOrAdd(name.SourceLocation.Source.FilePath).Add((name, symbol))
			: (Action<Token, Symbol>?)null;
		
		var templates = ExpandTemplates();
		var (symbolTable, signatureCollector, resolver, containment) = CreateCollectors(recordName, true, templates);
		diagnostics.Add(new(templates.Diagnostics));
		
		foreach (var alias in signatureCollector.Modules.AliasConflicts)
		{
			var problem = ProjectDiagnostic.In(project.FilePath, $"'{alias}' names a project reference and a module");
			AddProblem(problem);
			generatesCode = false;
		}
		
		signatureCollector.Collect([..files], resolver);
		
		(SymbolTable, SignatureCollector, Resolver, ErrorContainment) CreateCollectors(
			Action<Token, Symbol>? recordsNames, bool isFinal, TemplateTable table)
		{
			var symbolCollector = new SymbolCollector();
			foreach (var ast in files)
				symbolCollector.Collect(ast);
			
			var symbols = symbolCollector.Build();
			var contained = new ErrorContainment(files);
			var collector = new SignatureCollector(GetIdentity(project), entryPointName, symbols, typePool,
				dependencySymbols, indirectSymbols, FindAliases(project, dependencyList), pointerBitSize)
			{
				QualifiesEntryPoint = isEntry,
				RecordName = recordsNames,
				Probe = isFinal ? probe : null,
				ProjectImports = projectImports,
				OwnPrelude = ownPrelude,
				Containment = contained
			};
			
			collector.Diagnostics.Gate = contained;
			var created = new Resolver(symbols, collector, typePool, pointerBitSize)
			{
				Containment = contained,
				RecordName = recordsNames,
				Probe = isFinal ? probe : null,
				ProjectImports = projectImports,
				Templates = table
			};
			
			created.Diagnostics.Gate = contained;
			return (symbols, collector, created, contained);
		}
		
		TemplateTable ExpandTemplates()
		{
			var table = new TemplateTable();
			var owners = files.SelectMany(static file => file.Declarations).Where(HasTemplates).ToList();
			foreach (var owner in owners)
			{
				SetMembers(owner, [..GetWrittenMembers(owner).Where(static member => member is not TemplateNode)],
					owner is EnumNode written ? written.WrittenCases : []);
				
				if (owner is TraitNode reset)
					reset.Requirements.Traits = reset.Requirements.WrittenTraits;
			}
			
			if (owners.Count == 0)
				return table;
			
			var snapshot = typePool.CreateSnapshot();
			var (_, collector, expander, _) = CreateCollectors(null, false, table);
			collector.Collect([..files], expander);
			expander.Diagnostics.Gate = null;
			foreach (var owner in owners)
			{
				if (!collector.MemberContexts.TryGetValue(owner, out var context))
					continue;
				
				var enumNode = owner as EnumNode;
				var (members, cases) = expander.ExpandTemplates(GetWrittenMembers(owner),
					enumNode?.WrittenCases ?? [], enumNode?.MatchedType, enumNode is not null, context);
				
				SetMembers(owner, members, cases);
				if (owner is TraitNode { RequirementTemplates.IsEmpty: false } trait)
					trait.Requirements.Traits =
					[
						..trait.Requirements.WrittenTraits,
						..expander.ExpandRequirements(trait.RequirementTemplates, context)
					];
			}
			
			snapshot.Restore();
			return table;
		}
		
		diagnostics.Add(new(naming.CheckImplTypeParameters(files, signatureCollector.DeclaresTypeParameter,
			signatureCollector.GetFreeParameterNames)));
		
		diagnostics.Add(new(naming.CheckDerivedTypeParameters(files, signatureCollector.GetDerivedParameterNames)));
		
		var assemblySymbol = signatureCollector.FinishAssembly(GetIdentity(project));
		assemblySymbol.Documentation = new(files, symbolTable, signatureCollector, typePool,
			allDependencies.Select(static dependency => dependency.AssemblySymbol.Documentation)
				.OfType<Documentation>(),
			recordName, probe,
			project.Project.LintLevels.GetValueOrDefault(Lints.MissingDocumentation, LintLevel.Off) != LintLevel.Off);
		
		diagnostics.Add(assemblySymbol.Documentation.Diagnostics);
		var plainNames = GetPlainNames(assemblySymbol);
		ImmutableArray<string> containedNames = [..contained.Select(static library => library.Name)];
		var errorResult = new AssemblyInfo(assemblySymbol, outputType, null, false)
		{
			PlainNames = plainNames,
			ContainedLibraries = containedNames
		};
		
		var plainNameConflicts = contained
			.SelectMany(static library => library.PlainNames.Select(name => (Name: name, Owner: library.Name)))
			.Concat(plainNames.Select(name => (Name: name, Owner: project.Name)))
			.GroupBy(static pair => pair.Name)
			.Where(static sameName => sameName.Count() > 1)
			.Select(static sameName =>
				$"'{sameName.Key}' is defined by {DescribeProjects([..sameName.Select(static pair => pair.Owner)])}");
		
		foreach (var problem in plainNameConflicts.Select(problem => ProjectDiagnostic.In(project.FilePath, problem)))
		{
			AddProblem(problem);
			generatesCode = false;
		}
		
		var weakDefinitions = contained
			.SelectMany(static library => GetWeakDefinitions(library.AssemblySymbol)
				.Select(info => (Info: info, Owner: library.Name)))
			.Concat(GetWeakDefinitions(assemblySymbol).Select(info => (Info: info, Owner: project.Name)))
			.GroupBy(static pair => pair.Info.Symbol.ExternalName!)
			.ToList();
		
		var weakConflicts = outputType == ProjectOutputType.StaticLibrary
			? []
			: weakDefinitions
				.Where(static sameName => sameName.Select(static pair => pair.Owner).Distinct().Count() > 1)
				.Select(static sameName => $"'{sameName.Key}' has weak definitions in " +
				                           DescribeProjects([..sameName.Select(static pair => pair.Owner).Distinct()]));
		
		foreach (var problem in weakConflicts.Select(problem => ProjectDiagnostic.In(project.FilePath, problem)))
		{
			AddProblem(problem);
			generatesCode = false;
		}
		
		HashSet<string> definedNames =
			[..plainNames, ..allDependencies.SelectMany(static library => library.PlainNames)];
		
		ImmutableArray<FunctionInfo> weakFallbacks = outputType == ProjectOutputType.StaticLibrary
			? []
			:
			[
				..weakDefinitions.Where(sameName => !definedNames.Contains(sameName.Key))
					.Select(static sameName => sameName.First().Info)
			];
		
		diagnostics.Add(signatureCollector.Diagnostics);
		diagnostics.Add(resolver.Diagnostics);
		containment.IsResolving = true;
		
		// Phase 3: Symbol resolution
		ImmutableArray<ResolvedFileNode> resolvedFiles;
		var models = new Dictionary<FileNode, FileModel>();
		IReadOnlyDictionary<string, FunctionInfo> panicAdapters;
		{
			var resolved = new Dictionary<FileNode, ResolvedFileNode>();
			foreach (var file in files.OrderBy(file => !IsEdited(file.FullPath)))
			{
				ct.ThrowIfCancellationRequested();
				resolved[file] = resolver.Resolve(file);
				if (probe is not null && IsEdited(file.FullPath))
				{
					probe.Documentation = assemblySymbol.Documentation;
					return errorResult with { Succeeded = true };
				}
				
				if (!options.ChecksOnly)
					continue;
				
				models[file] = new(file.FullPath, CreateModel(file.FullPath, resolved[file], names, typePool,
					signatureCollector, resolver), file, assemblySymbol.Documentation);
				
				if (IsEdited(file.FullPath))
					editedFile!.Resolved?.Invoke(models[file]);
			}
			
			(resolvedFiles, panicAdapters) = resolver.AddPanicAdapters([..files.Select(file => resolved[file])]);
			resolver.ReportInfiniteInstantiations();
			resolver.ReportAtomicInstances();
			resolver.ReportTypeConstantInstances();
		}
		
		containment.AddDeclarations(resolvedFiles);
		diagnostics.Add(new(resolver.FindUnusedDeclarations(resolvedFiles, containment)));
		diagnostics.Add(new(naming.CheckLoopBindings(resolver.LoopBindings)));
		diagnostics.Add(new(resolver.FindUnusedImports(resolvedFiles)));
		
		ct.ThrowIfCancellationRequested();
		
		// Phase 4: Type checking
		IReadOnlySet<FunctionSymbol> functionValues;
		{
			var typeChecker = new TypeChecker(signatureCollector.Evaluator, typePool, signatureCollector.Modules,
				containment, resolver.UsedLocals);
			
			diagnostics.Add(typeChecker.Diagnostics);
			foreach (var resolvedAst in resolvedFiles)
				typeChecker.Check(resolvedAst);
			
			typeChecker.Complete();
			functionValues = typeChecker.FunctionValues;
		}
		
		// Phase 5: Lowering
		var lowerer = new Lowerer(signatureCollector.Evaluator, typePool,
			g => signatureCollector.GetGlobalInfo(g)!.Value, containment, functionValues);
		
		{
			foreach (var resolvedAst in resolvedFiles)
				lowerer.Lower(resolvedAst);
		}
		
		ct.ThrowIfCancellationRequested();
		
		// Phase 6: Control flow analysis
		{
			var cfgDiagnostics = new DiagnosticList();
			diagnostics.Add(cfgDiagnostics);
			var controlFlowAnalyzer = new ControlFlowAnalyzer(cfgDiagnostics);
			var memoryChecker = new MemoryChecker(typePool, signatureCollector.Evaluator, cfgDiagnostics);
			
			foreach (var module in lowerer.Modules)
			{
				var checkable = new List<LoweredFunction>();
				foreach (var file in module.Files)
				{
					foreach (var function in file.Functions)
					{
						controlFlowAnalyzer.Analyze(function);
						function.Normalize();
						checkable.Add(function);
					}
				}
				
				ct.ThrowIfCancellationRequested();
				foreach (var function in checkable.OrderBy(static function => function.Info.Symbol.Captures.IsEmpty))
					memoryChecker.Check(function);
				
				foreach (var file in module.Files)
					file.Functions.RemoveAll(static function => function.IsCheckOnly);
				
				if (options.Verbose)
					output.WriteLine(LoweredModulePrinter.Print(module));
			}
			
			var lintLevels = project.Project.LintLevels;
			diagnostics =
			[
				new(diagnostics.SelectMany(static list => list)
					.Select(diagnostic => Lints.Apply(diagnostic, lintLevels))
					.OfType<Diagnostic>())
			];
			
			_projects.Add(new(project.FilePath,
				[
					..diagnostics.SelectMany(static list => list)
						.Where(diagnostic => !IsBundled(project) || IsError(diagnostic))
				],
				resolvedFiles)
			{
				Models = options.ChecksOnly
					?
					[
						..files.Select(file => models[file]),
						new(project.FilePath, CreateModel(project.FilePath, null, names, typePool, signatureCollector,
							resolver))
					]
					: [],
				InactiveCode = inactiveCode,
				Documentation = assemblySymbol.Documentation,
				IsBundled = IsBundled(project)
			});
			
			if (ReportErrors(project, diagnostics))
				return errorResult;
			
			Report(project, diagnostics.SelectMany(static list => list));
		}
		
		if (options.ChecksOnly || !generatesCode)
			return new(assemblySymbol, outputType, null, true)
			{
				Directory = project.Directory,
				ProjectPath = project.FilePath,
				Dependencies = dependencyList,
				PlainNames = plainNames,
				ContainedLibraries = containedNames
			};
		
		// Phase 7: Code generation
		string outputPath;
		string? debugSymbols;
		string? bitcode = null;
		ImmutableArray<string> ownLibraries;
		ImmutableArray<string> ownImports;
		ImmutableArray<string> ownGlobalImports;
		var genericFunctions = lowerer.Modules
			.SelectMany(static module => module.Files)
			.SelectMany(static file => file.Functions)
			.Where(static function => !function.Info.Symbol.TypeParameters.IsEmpty)
			.ToImmutableArray();
		
		IReadOnlySet<GlobalSymbol> exportedStatics;
		bool hasStaticDrops;
		var exports = new ExportSurface(assemblySymbol, typePool, genericFunctions).Symbols;
		ImmutableArray<ExportName> exportNames;
		{
			var inputs = new CodeGenInputs
			{
				GenericFunctions = [..genericFunctions, ..allDependencies.SelectMany(static d => d.GenericFunctions)],
				ForeignChecks = allDependencies
					.SelectMany(static d => d.GenericFunctions.Select(f => (f.Info.Symbol, d.Checks)))
					.ToDictionary(static pair => pair.Symbol, static pair => pair.Checks),
				AssemblyChecks = allDependencies.ToDictionary(static d => d.Name, static d => d.Checks),
				Exports = exports,
				PanicAdapters = panicAdapters,
				WeakFallbacks = weakFallbacks,
				LibraryStatics = allDependencies.SelectMany(static d => d.ExportedStatics).ToHashSet(),
				StaticLibrarySymbols = allDependencies
					.Where(d => d.OutputType == ProjectOutputType.StaticLibrary && !providers.ContainsKey(d.Name))
					.SelectMany(GetLibrarySymbols)
					.ToHashSet(),
				DynamicAssemblies = allDependencies
					.Where(static d => d.OutputType != ProjectOutputType.StaticLibrary)
					.Select(static d => d.Name)
					.Concat(providers.Keys)
					.ToHashSet(),
				HostedRegistries =
				[
					..contained
						.Where(static library => library.Exports.Any(static symbol => symbol is GlobalSymbol
						{
							ContainingType: NamedTypeSymbol { IsGenericDefinition: true }
						}))
						.Select(static library => library.Name)
						.ToOrderedSet()
				],
				ContainedAssemblies =
				[
					..dropOrder.Where(d => contained.Contains(d) && d.HasStaticDrops)
						.Select(static d => d.Name)
				],
				LoadedAssemblies =
				[
					..dropOrder.Where(static d => d.OutputType != ProjectOutputType.StaticLibrary && d.HasStaticDrops)
						.Select(static d => d.Name)
				],
				ContainedBitcode = [..contained.Select(static library => library.Bitcode).OfType<string>()]
			};
			
			using var codeGenerator = new CodeGenerator(assemblySymbol, typePool, codeGenConfig,
				signatureCollector.Modules, inputs);
			
			var externalLibraries = new OrderedSet<ExternalLibrary>();
			var importedFunctions = new OrderedSet<string>();
			var importedGlobals = new OrderedSet<string>();
			var objectFiles = new List<string>();
			var codeGenFailed = false;
			foreach (var result in codeGenerator.Generate(lowerer.Modules))
			{
				if (!result.IsSuccess)
				{
					output.WriteLine($"Error: {result.ErrorMessage}");
					codeGenFailed = true;
					continue;
				}
				
				objectFiles.Add(result.OutputPath!);
				bitcode ??= result.BitcodePath;
				externalLibraries.UnionWith(result.ExternalLibraries);
				importedFunctions.UnionWith(result.ImportedFunctions);
				importedGlobals.UnionWith(result.ImportedGlobals);
			}
			
			if (ReportErrors(project, [codeGenerator.Diagnostics]))
				return errorResult;
			
			if (codeGenFailed)
				return errorResult;
			
			exportedStatics = codeGenerator.ExportedStatics;
			hasStaticDrops = codeGenerator.HasStaticDrops;
			exportNames = [..codeGenerator.ExportNames];
			var outputBaseName = GetOutputBaseName(project);
			var outputFileName = GetOutputFileName(outputBaseName, targetTriple, outputType);
			var outputDir = isEntry ? GetEntryDirectory(project) : Path.Combine(GetOutputDirectory(project), "bin");
			outputPath = Path.Combine(outputDir, outputFileName);
			if (project.FilePath == programProjectPath)
				programPath = outputPath;
			
			if (!Directory.Exists(outputDir))
				Directory.CreateDirectory(outputDir);
			
			string? moduleDefinition = null;
			var reexports = contained.SelectMany(static library => library.ExportNames).ToOrderedSet();
			if (reexports.Count > 0 && !targetTriple.IsElf)
			{
				moduleDefinition = Path.Combine(objDir, $"{project.Name}.def");
				await File.WriteAllLinesAsync(moduleDefinition,
					["EXPORTS", ..reexports.Select(static name => $"\t\"{name.Name}\"{(name.IsData ? " DATA" : "")}")],
					ct);
			}
			
			ownImports = [..importedFunctions];
			ownGlobalImports = [..importedGlobals];
			ownLibraries =
			[
				..externalLibraries
					.Select(library => ResolveLibrary(library.Origin,
						FindDeclaringDirectory(library.Declaration, assemblySymbol, project.Directory, allDependencies),
						targetTriple))
					.ToOrderedSet()
			];
			
			var libFiles = outputType == ProjectOutputType.StaticLibrary
				? []
				: ownLibraries
					.Concat(contained.SelectMany(static library => library.LibraryFiles))
					.Concat(allDependencies
						.Where(d => d.OutputType != ProjectOutputType.StaticLibrary ||
						            !providers.ContainsKey(d.Name) && d.Bitcode is null)
						.Select(d => targetTriple.IsElf ? d.OutputPath : Path.ChangeExtension(d.OutputPath, ".lib")))
					.WhereNot(string.IsNullOrEmpty)
					.ToOrderedSet();
			
			var linkedType = isReferenceable ? ProjectOutputType.SharedLibrary : outputType;
			var linkedPath = isReferenceable
				? Path.Combine(outputDir, GetOutputFileName(outputBaseName, targetTriple, linkedType))
				: outputPath;
			
			var linker = new Linker(Installation.ToolsDirectory, options.Verbose ? output.WriteLine : null);
			var linkRequest = new LinkRequest(linkedType, objectFiles, linkedPath, libFiles!)
			{
				LinkPreference = linkPreference,
				DebugInfo = codeGenConfig.DebugInfo,
				Natvis = codeGenConfig.DebugInfo && targetTriple.Os == TargetTriple.OsTypes.Windows
					? WriteNatvis(objDir)
					: null,
				OptimizeMode = optimizeMode,
				ModuleDefinition = moduleDefinition,
				KeptSymbols = targetTriple.IsElf ? [..reexports.Select(static name => name.Name)] : [],
				WideEntry = codeGenerator.UsesWideEntry,
				ForcedSymbols =
				[
					..importedFunctions.Concat(contained.SelectMany(static library => library.ImportedFunctions))
						.Concat(FindStaticGlobals(
							importedGlobals.Concat(contained.SelectMany(static library => library.ImportedGlobals)),
							libFiles,
							targetTriple))
						.ToOrderedSet()
				]
			};
			
			var linkerToolchain = Toolchain.FromTargetTriple(targetTriple);
			
			if (linker.FindMissingLinker(linkRequest, linkerToolchain) is { } missing)
			{
				output.WriteLine($"{project.FilePath}: Cannot find the linker '{missing}'");
				return errorResult;
			}
			
			var (linkExitCode, linkErrors) = await linker.LinkAsync(linkRequest, linkerToolchain);
			debugSymbols = linkedPath == outputPath ? linkerToolchain.GetDebugSymbolsPath(linkRequest) : null;
			if (linkExitCode != 0 && DescribeLinkErrors(linkErrors, [
				    (assemblySymbol, project.Directory), ..contained
					    .Select(static library => (library.AssemblySymbol, library.Directory!))
			    ], targetTriple, linkerToolchain) is { } described)
			{
				ReportErrors(project, [described]);
				return errorResult;
			}
			
			if (linkExitCode != 0)
				output.WriteError(linkErrors);
			
			if (options.Verbose || linkExitCode != 0)
				output.WriteLine($"Linker finished with exit code {linkExitCode}");
			
			if (linkExitCode != 0)
				return errorResult;
			
			if (isReferenceable)
			{
				var launcher = codeGenerator.GenerateLauncher(codeGenConfig.StartFunction!);
				if (!launcher.IsSuccess)
				{
					output.WriteLine($"Error: {launcher.ErrorMessage}");
					return errorResult;
				}
				
				var launcherRequest = new LinkRequest(outputType, [launcher.OutputPath!], outputPath,
					targetTriple.IsElf ? linkedPath : Path.ChangeExtension(linkedPath, ".lib"))
				{
					LinkPreference = linkPreference,
					OptimizeMode = optimizeMode,
					WideEntry = codeGenerator.UsesWideEntry
				};
				
				var (launcherExitCode, launcherErrors) = await linker.LinkAsync(launcherRequest, linkerToolchain);
				if (launcherExitCode != 0)
				{
					output.WriteError(launcherErrors);
					output.WriteLine($"Linker finished with exit code {launcherExitCode}");
					return errorResult;
				}
				
				outputPath = linkedPath;
			}
			
			if (outputType.IsExecutable())
			{
				CopySharedLibraries(allDependencies, outputDir);
				var copyProblems = CopyOutputFiles(project, allDependencies,
					ownLibraries.Concat(allDependencies.SelectMany(static dependency => dependency.LibraryFiles)),
					targetTriple, outputDir);
				
				foreach (var problem in copyProblems)
					AddProblem(ProjectDiagnostic.In(project.FilePath, problem));
				
				if (copyProblems.Count > 0)
					return errorResult;
			}
		}
		
		if (!_outputDirectories.ContainsKey(project.FilePath))
			output.ReportOutput(project.Name, outputPath);
		
		return new(assemblySymbol, isReferenceable ? ProjectOutputType.SharedLibrary : outputType, outputPath, true)
		{
			Directory = project.Directory,
			ProjectPath = project.FilePath,
			Content = [..project.Project.Content ?? []],
			Dependencies = dependencyList,
			GenericFunctions = genericFunctions,
			Checks = codeGenConfig.Checks,
			ExportedStatics = exportedStatics,
			HasStaticDrops = hasStaticDrops,
			Exports = exports,
			ExportNames = exportNames,
			PlainNames = plainNames,
			ContainedLibraries = containedNames,
			DebugSymbols = debugSymbols,
			Bitcode = bitcode,
			LibraryFiles = ownLibraries,
			ImportedFunctions = ownImports,
			ImportedGlobals = ownGlobalImports
		};
	}
	
	private static ImmutableArray<IDeclarationNode> GetWrittenMembers(IDeclarationNode owner) => owner switch
	{
		RecordNode record => record.WrittenMembers,
		EnumNode enumNode => enumNode.WrittenMembers,
		TraitNode trait => trait.WrittenMembers,
		ImplNode impl => impl.WrittenMembers,
		_ => []
	};
	
	private static bool HasTemplates(IDeclarationNode owner) =>
		GetWrittenMembers(owner).Any(static member => member is TemplateNode) ||
		owner is TraitNode { RequirementTemplates.IsEmpty: false };
	
	private static void SetMembers(IDeclarationNode owner, ImmutableArray<IDeclarationNode> members,
		ImmutableArray<EnumCaseNode> cases)
	{
		switch (owner)
		{
			case RecordNode record:
				record.Members = members;
				break;
			
			case EnumNode enumNode:
				enumNode.Members = members;
				enumNode.Cases = cases;
				break;
			
			case TraitNode trait:
				trait.Members = members;
				break;
			
			case ImplNode impl:
				impl.Members = members;
				break;
		}
	}
	
	private bool ReportErrors(ProjectInfo project, List<DiagnosticList> diagnostics)
	{
		if (diagnostics.All(static list => list.ErrorCount == 0))
			return false;
		
		Report(project, diagnostics.SelectMany(static list => list));
		return true;
	}
	
	private void Report(ProjectInfo project, IEnumerable<Diagnostic> diagnostics)
	{
		if (!IsBundled(project))
			output.Report(diagnostics);
		else
			_standardLibraryErrors.AddRange(diagnostics.Where(IsError));
	}
	
	private static bool IsError(Diagnostic diagnostic) => diagnostic.Severity == DiagnosticSeverity.Error;
}