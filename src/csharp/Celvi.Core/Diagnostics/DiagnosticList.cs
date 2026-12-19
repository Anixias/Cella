using System.Collections;
using Celvi.Core;

namespace Celvi.Diagnostics;

public sealed class DiagnosticList : IEnumerable<Diagnostic>
{
	public int Count { get; private set; }
	public int ErrorCount { get; private set; }
	
	private readonly SortedList<LineColumnKey, List<Diagnostic>> _diagnostics = [];
	private readonly List<(LineColumnKey Key, Diagnostic Diagnostic)> _added = [];
	private List<Diagnostic>? redirect;
	
	public IDiagnosticGate? Gate { get; set; }
	
	public DiagnosticList() : this([])
	{
	}
	
	public DiagnosticList(IEnumerable<Diagnostic> diagnostics)
	{
		AddRange(diagnostics);
	}
	
	public List<Diagnostic>? Redirect(List<Diagnostic>? target)
	{
		var previous = redirect;
		redirect = target;
		return previous;
	}
	
	public void Add(Diagnostic diagnostic)
	{
		if (Gate?.Admit(diagnostic) == false)
			return;
		
		if (redirect is { } target)
		{
			target.Add(diagnostic);
			return;
		}
		
		var key = new LineColumnKey(diagnostic.Line, diagnostic.Column);
		var atKey = _diagnostics.GetOrAdd(key);
		if (atKey.Any(existing => existing.IsSameAs(diagnostic)))
			return;
		
		Gate?.Record(diagnostic);
		atKey.Add(diagnostic);
		_added.Add((key, diagnostic));
		Count++;
		
		if (diagnostic.Severity == DiagnosticSeverity.Error)
			ErrorCount++;
	}
	
	public int Mark => redirect?.Count ?? _added.Count;
	
	public int CountErrorsSince(int mark) => ErrorsSince(mark).Count();
	
	public IEnumerable<Diagnostic> ErrorsSince(int mark) =>
		(redirect ?? _added.Select(static added => added.Diagnostic)).Skip(mark)
		.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
	
	public void Rollback(int mark)
	{
		if (redirect is { } target)
		{
			target.RemoveRange(mark, target.Count - mark);
			return;
		}
		
		for (var i = _added.Count - 1; i >= mark; i--)
		{
			var (key, diagnostic) = _added[i];
			var bucket = _diagnostics[key];
			bucket.RemoveAt(bucket.Count - 1);
			if (bucket.Count == 0)
				_diagnostics.Remove(key);
			
			Count--;
			if (diagnostic.Severity == DiagnosticSeverity.Error)
				ErrorCount--;
		}
		
		_added.RemoveRange(mark, _added.Count - mark);
	}
	
	public void AddRange(params IEnumerable<Diagnostic> diagnostics)
	{
		foreach (var diagnostic in diagnostics)
			Add(diagnostic);
	}
	
	public IEnumerator<Diagnostic> GetEnumerator() => _diagnostics.Values.SelectMany(static d => d).GetEnumerator();
	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	
	private readonly record struct LineColumnKey(int Line, int Column) : IComparable<LineColumnKey>
	{
		public int CompareTo(LineColumnKey other)
		{
			var lineComparison = Line.CompareTo(other.Line);
			if (lineComparison != 0)
				return lineComparison;
			
			return Column.CompareTo(other.Column);
		}
	}
}