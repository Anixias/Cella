using Celvi.Core.Collections;

namespace Celvi.Compiler.Projects;

/// <summary>
/// Represents a directed graph of nodes.
/// </summary>
/// <typeparam name="T">The type of nodes in the graph.</typeparam>
public class DependencyGraph<T> where T : notnull
{
	private readonly OrderedDictionary<T, OrderedSet<T>> _dependencies = [];
	private readonly OrderedSet<T> _nodes = [];
	
	/// <summary>
	/// Adds a node to the graph if it doesn't already exist.
	/// </summary>
	/// <param name="node">The node to add.</param>
	/// <returns><see langword="true"/> if the node was added; <see langword="false"/> otherwise.</returns>
	public bool Add(T node) => _nodes.Add(node);
	
	/// <summary>
	/// Adds a dependency from a source node to a target node.
	/// </summary>
	/// <param name="source">The node that depends on the other.</param>
	/// <param name="target">The node that must be resolved first.</param>
	public void AddDependency(T source, T target)
	{
		Add(source);
		Add(target);
		_dependencies.GetOrAdd(source).Add(target);
	}
	
	/// <summary>
	/// Returns nodes in an order such that each node appears only after its dependencies.
	/// </summary>
	public (List<T> Ordered, List<T> Blocked) GetResolutionOrder()
	{
		var ordered = new List<T>(_nodes.Count);
		var unresolvedDependencies = new Dictionary<T, int>();
		var reverse = new Dictionary<T, List<T>>();
		
		foreach (var node in _nodes)
		{
			unresolvedDependencies[node] = _dependencies.TryGetValue(node, out var dependencies)
				? dependencies.Count
				: 0;
			
			reverse[node] = [];
		}
		
		foreach (var (dependent, value) in _dependencies)
			foreach (var dependency in value)
				reverse[dependency].Add(dependent);
		
		var queue = new Queue<T>(_nodes.Count);
		foreach (var node in _nodes)
		{
			if (unresolvedDependencies[node] == 0)
				queue.Enqueue(node);
		}
		
		while (queue.Count > 0)
		{
			var node = queue.Dequeue();
			
			ordered.Add(node);
			if (!reverse.TryGetValue(node, out var dependents))
				continue;
			
			foreach (var dependent in dependents)
			{
				unresolvedDependencies[dependent]--;
				if (unresolvedDependencies[dependent] == 0)
					queue.Enqueue(dependent);
			}
		}
		
		return (ordered, [.._nodes.Where(node => unresolvedDependencies[node] > 0)]);
	}
	
	public List<T>? FindCycle(T node)
	{
		var dependents = new Dictionary<T, T>();
		var pending = new Queue<T>([node]);
		while (pending.TryDequeue(out var next))
		{
			foreach (var dependency in GetDependencies(next))
			{
				if (!dependents.TryAdd(dependency, next))
					continue;
				
				if (!dependency.Equals(node))
				{
					pending.Enqueue(dependency);
					continue;
				}
				
				var cycle = new List<T> { next };
				while (!cycle[^1].Equals(node))
					cycle.Add(dependents[cycle[^1]]);
				
				cycle.Reverse();
				return cycle;
			}
		}
		
		return null;
	}
	
	public IEnumerable<T> GetDependencies(T item)
	{
		if (!_dependencies.TryGetValue(item, out var dependencies))
			yield break;
		
		foreach (var dependency in dependencies)
			yield return dependency;
	}
}