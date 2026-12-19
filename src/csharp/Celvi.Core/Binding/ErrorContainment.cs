using Celvi.Core.Binding.Nodes;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed class ErrorContainment : IDiagnosticGate
{
	private sealed class Group
	{
		public bool IsBroken { get; set; }
		public bool IsSkipped { get; set; }
	}
	
	public readonly record struct Owner
		(IDeclarationNode? Declaration, bool IsSilenced, IStatementNode? Statement = null);
	
	public readonly struct Scope(ErrorContainment? containment) : IDisposable
	{
		public void Dispose() => containment?.Exit();
	}
	
	private readonly HashSet<IStatementNode> _brokenStatements = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IStatementNode> _failedStatements = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IStatementNode> _affectedStatements = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<IStatementNode, IStatementNode> _holders = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IDeclarationNode> _brokenDeclarations = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IDeclarationNode> _syntaxErrors = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IDeclarationNode> _signatureErrors = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IDeclarationNode> _resolutionErrors = new(ReferenceEqualityComparer.Instance);
	private readonly HashSet<IDeclarationNode> _unplacedErrors = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<IDeclarationNode, PropertyNode> _accessors = new(ReferenceEqualityComparer.Instance);
	private readonly List<Owner> _frames = [];
	private IStatementNode? holder;
	
	private readonly Dictionary<Diagnostic, (Owner Owner, bool IsResolving)> _owners =
		new(ReferenceEqualityComparer.Instance);
	
	private readonly Dictionary<IResolvedDeclarationNode, Group> _groups = [];
	
	public ErrorContainment(IEnumerable<FileNode> files)
	{
		foreach (var file in files)
		{
			_brokenStatements.UnionWith(file.BrokenStatements);
			_brokenDeclarations.UnionWith(file.BrokenDeclarations);
			_syntaxErrors.UnionWith(file.DeclarationsWithSyntaxErrors);
			AddAccessors(file.Declarations);
		}
	}
	
	public bool IsResolving { get; set; }
	
	public IDeclarationNode? FindOwner(Diagnostic diagnostic) =>
		_owners.TryGetValue(diagnostic, out var entry) ? entry.Owner.Declaration : null;
	
	public Owner Current
	{
		get
		{
			IStatementNode? statement = null;
			for (var i = _frames.Count - 1; i >= 0; i--)
			{
				statement ??= _frames[i].Statement;
				if (_frames[i] is { IsSilenced: true } or { Declaration: not null })
					return _frames[i] with { Statement = statement };
			}
			
			return default;
		}
	}
	
	public void Enter(IDeclarationNode? declaration) =>
		_frames.Add(new(declaration is null ? null : Canonical(declaration), false));
	
	public void Enter(Owner owner) => _frames.Add(owner);
	
	public void Enter(IStatementNode statement)
	{
		_frames.Add(new(null, _brokenStatements.Contains(statement), statement));
		if (holder is not null)
			_holders[statement] = holder;
	}
	
	public IStatementNode? EnterLambda()
	{
		var outer = holder;
		holder = Current.Statement;
		return outer;
	}
	
	public void ExitLambda(IStatementNode? outer) => holder = outer;
	
	public void Exit() => _frames.RemoveAt(_frames.Count - 1);
	
	public bool HasBrokenSyntax(IDeclarationNode declaration) => _brokenDeclarations.Contains(Canonical(declaration));
	
	public bool Admit(Diagnostic diagnostic)
	{
		if (_owners.ContainsKey(diagnostic))
			return true;
		
		var owner = Current;
		if (owner.IsSilenced)
			return false;
		
		if (owner.Declaration is not { } declaration)
			return true;
		
		if (_brokenDeclarations.Contains(declaration) || IsResolving && _signatureErrors.Contains(declaration))
			return false;
		
		_owners[diagnostic] = (owner, IsResolving);
		return true;
	}
	
	public void Record(Diagnostic diagnostic)
	{
		if (diagnostic.Severity != DiagnosticSeverity.Error || !_owners.TryGetValue(diagnostic, out var entry))
			return;
		
		var (_, _, statement) = entry.Owner;
		var declaration = entry.Owner.Declaration!;
		(entry.IsResolving ? _resolutionErrors : _signatureErrors).Add(declaration);
		if (statement is null)
			_unplacedErrors.Add(declaration);
		else
			Mark(statement);
	}
	
	public void AddDeclarations(IEnumerable<ResolvedFileNode> files)
	{
		foreach (var file in files)
		{
			var declarations = Collect(file.Declarations)
				.Select(static node => (Node: node, Extent: GetExtent(node)))
				.OrderBy(static entry => entry.Extent.Start)
				.ThenByDescending(static entry => entry.Extent.End);
			
			(TextRange Range, Group Group)? outer = null;
			foreach (var (node, extent) in declarations)
			{
				if (outer is not { } current || extent.Start < current.Range.Start || extent.End > current.Range.End)
					outer = (extent, new Group());
				
				var declaration = Canonical(node.Syntax);
				outer.Value.Group.IsBroken |= HasErrors(declaration);
				outer.Value.Group.IsSkipped |= _brokenDeclarations.Contains(declaration) ||
				                               _signatureErrors.Contains(declaration) ||
				                               _unplacedErrors.Contains(declaration) ||
				                               node is ResolvedFunctionNode { Body: null } && HasErrors(declaration);
				
				_groups[node] = outer.Value.Group;
			}
		}
	}
	
	public void Mark(IResolvedDeclarationNode node)
	{
		if (_groups.TryGetValue(node, out var group))
			group.IsBroken = true;
	}
	
	public void Mark(IStatementNode statement)
	{
		_failedStatements.Add(statement);
		for (var outer = _holders.GetValueOrDefault(statement);
		     outer is not null;
		     outer = _holders.GetValueOrDefault(outer))
			_affectedStatements.Add(outer);
	}
	
	public void Skip(IResolvedDeclarationNode node)
	{
		Mark(node);
		if (_groups.TryGetValue(node, out var group))
			group.IsSkipped = true;
	}
	
	public bool IsBroken(IResolvedDeclarationNode node) => _groups.TryGetValue(node, out var group) && group.IsBroken;
	
	public bool IsSkipped(IResolvedDeclarationNode node) => _groups.TryGetValue(node, out var group) && group.IsSkipped;
	
	public bool HasSyntaxErrors(IStatementNode statement) => _brokenStatements.Contains(statement);
	
	public bool IsBroken(IStatementNode statement) =>
		HasOwnErrors(statement) || _affectedStatements.Contains(statement);
	
	public bool IsDiscarded(IStatementNode statement) =>
		_holders.TryGetValue(statement, out var outer) && (HasOwnErrors(outer) || IsDiscarded(outer));
	
	private bool HasOwnErrors(IStatementNode statement) =>
		_brokenStatements.Contains(statement) || _failedStatements.Contains(statement);
	
	private void AddAccessors(IEnumerable<IDeclarationNode> declarations)
	{
		foreach (var declaration in declarations)
		{
			switch (declaration)
			{
				case PropertyNode property:
					foreach (var accessor in property.Accessors)
						_accessors[accessor] = property;
					
					break;
				
				case RecordNode record:
					AddAccessors(record.Members);
					break;
				
				case EnumNode enumNode:
					AddAccessors(enumNode.Members);
					break;
				
				case TraitNode trait:
					AddAccessors(trait.Members);
					break;
				
				case ImplNode impl:
					AddAccessors(impl.Members);
					break;
			}
		}
	}
	
	private IDeclarationNode Canonical(IDeclarationNode declaration) =>
		_accessors.TryGetValue(declaration, out var property) ? property : declaration;
	
	private bool HasErrors(IDeclarationNode declaration) =>
		_syntaxErrors.Contains(declaration) || _brokenDeclarations.Contains(declaration) ||
		_signatureErrors.Contains(declaration) || _resolutionErrors.Contains(declaration);
	
	private static IEnumerable<IResolvedDeclarationNode> Collect(IEnumerable<IResolvedDeclarationNode> declarations)
	{
		foreach (var declaration in declarations)
		{
			switch (declaration)
			{
				case ResolvedFunctionNode or ResolvedGlobalNode:
					yield return declaration;
					break;
				
				case ResolvedRecordNode record:
					foreach (var member in Collect(record.Members))
						yield return member;
					
					break;
				
				case ResolvedEnumNode @enum:
					foreach (var member in Collect(@enum.Members))
						yield return member;
					
					break;
				
				case ResolvedTraitNode trait:
					foreach (var member in Collect(trait.Members))
						yield return member;
					
					break;
				
				case ResolvedImplNode impl:
					foreach (var member in Collect(impl.Members))
						yield return member;
					
					break;
			}
		}
	}
	
	private static TextRange GetExtent(IResolvedDeclarationNode node) => node switch
	{
		ResolvedFunctionNode { Syntax: FunctionNode function } => function.Extent.Range,
		ResolvedFunctionNode function => function.Syntax.SourceLocation.Range,
		ResolvedGlobalNode { Syntax: GlobalNode global } => global.Extent.Range,
		ResolvedGlobalNode global => global.Syntax.SourceLocation.Range,
		_ => throw new ArgumentOutOfRangeException(nameof(node))
	};
}