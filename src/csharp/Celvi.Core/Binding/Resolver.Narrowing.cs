using System.Collections.Immutable;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private static IEnumerable<(IResolvedExpressionNode Test, bool Holds)> FindKnownTests(
		IResolvedExpressionNode condition, bool holds) => condition switch
	{
		ResolvedBinaryOpExpressionNode { Operation: NativeImpl { Op: var op } } node
			when op == (holds ? TokenType.OpAmpersandAmpersand : TokenType.OpBarBar) =>
			FindKnownTests(node.Left, holds).Concat(FindKnownTests(node.Right, holds)),
		ResolvedUnaryOpExpressionNode { Operation: NativeImpl { Op: TokenType.OpBang } } node =>
			FindKnownTests(node.Operand, !holds),
		_ => [(condition, holds)]
	};
	
	private static IEnumerable<IResolvedExpressionNode> FindHeldTests(IResolvedExpressionNode condition, bool holds) =>
		FindKnownTests(condition, holds).Where(static known => known.Holds).Select(static known => known.Test);
	
	private static bool IsReadOnlyTest((IResolvedExpressionNode Test, bool Holds) known) =>
		known is { Holds: false, Test: ResolvedMetadataExpressionNode { Kind: MetadataKind.MethodIsMut } };
	
	private static bool IsTypeArgumentTest((IResolvedExpressionNode Test, bool Holds) known) =>
		known is { Holds: false, Test: ResolvedMetadataExpressionNode { Kind: MetadataKind.ArgumentIsValue } };
	
	private static bool NarrowsType(ResolvedMetadataExpressionNode test) =>
		test is { Kind: MetadataKind.ConstraintTest, Tested: TypeParameterSymbol { Origin: not null } }
			and ({ Loop: null } or
			{ Described: null, Loop.Kind: MetadataListKind.Types or MetadataListKind.TypeArguments });
	
	private static IEnumerable<LocalVariableSymbol> GetBindings(IResolvedExpressionNode condition, bool holds) =>
		FindHeldTests(condition, holds).SelectMany(static test => test switch
		{
			ResolvedIsExpressionNode node => node.Pattern.AllBindings,
			ResolvedInvalidExpressionNode node => node.Bindings,
			_ => []
		});
	
	private static IEnumerable<LocalVariableSymbol> GetTrueBindings(IResolvedExpressionNode condition) =>
		GetBindings(condition, true);
	
	private static bool Narrows(IResolvedExpressionNode test) =>
		test is ResolvedIsExpressionNode { Pattern.TraitLoop: not null } or
			ResolvedIsExpressionNode { Pattern.CaseLoop: not null } or
			ResolvedMetadataExpressionNode
			{
				Kind: MetadataKind.FieldIsWritable or MetadataKind.CaseHasDefault or MetadataKind.ArgumentIsValue
			} or
			ResolvedMetadataExpressionNode { Kind: MetadataKind.ConstraintTest, Loop: not null } or
			ResolvedMetadataExpressionNode
			{
				Kind: MetadataKind.ConstraintTest, Tested: TypeParameterSymbol { Origin: not null }
			} ||
		!GetDeclaredTypes(test).IsEmpty ||
		GetBindings(test, true).Any();
	
	private static ImmutableArray<TypeParameterSymbol> GetDeclaredTypes(IResolvedExpressionNode test) => test switch
	{
		ResolvedIsExpressionNode node => node.Pattern.DeclaredTypes,
		ResolvedMetadataExpressionNode node => node.DeclaredTypes,
		_ => []
	};
	
	private static IEnumerable<MetadataLoop> FindMetadataTests(List<IResolvedExpressionNode> tests,
		MetadataKind kind) => tests.OfType<ResolvedMetadataExpressionNode>()
		.Where(test => test.Kind == kind)
		.Select(static test => test.Loop!);
	
	private T WithNarrowings<T>(IResolvedExpressionNode? condition, bool holds, Func<T> resolve)
	{
		if (condition is null)
			return resolve();
		
		var tests = FindHeldTests(condition, holds).ToList();
		var narrowings = tests.OfType<ResolvedIsExpressionNode>()
			.Select(static test => test.Pattern)
			.Where(static pattern => pattern is { TraitLoop: not null, NarrowedType: not null })
			.Select(static pattern => (Loop: pattern.TraitLoop!, Narrowed: pattern.NarrowedType!))
			.Concat(tests.OfType<ResolvedMetadataExpressionNode>()
				.Where(static test => test is { Kind: MetadataKind.ConstraintTest, Loop: not null, Described: null })
				.Select(static test => (Loop: test.Loop!, Narrowed: (TypeParameterSymbol)test.Tested!)))
			.ToList();
		
		var instantiations = tests.OfType<ResolvedMetadataExpressionNode>()
			.Where(static test => test is
			{
				Kind: MetadataKind.ConstraintTest, Loop: not null, Described: TypeParameterSymbol
			})
			.Select(static test => (StandIn: (TypeParameterSymbol)test.Described!,
				Narrowed: (TypeParameterSymbol)test.Tested!))
			.ToList();
		
		var previousInstantiations = instantiations
			.Select(found => (found.StandIn, _instantiationNarrowings.GetValueOrDefault(found.StandIn)))
			.ToList();
		
		foreach (var (standIn, narrowed) in instantiations)
			_instantiationNarrowings[standIn] = narrowed;
		
		var previous = narrowings.Select(narrowing => (narrowing.Loop, _narrowings.GetValueOrDefault(narrowing.Loop)))
			.ToList();
		
		foreach (var (loop, narrowed) in narrowings)
			_narrowings[loop] = narrowed;
		
		var writable = FindMetadataTests(tests, MetadataKind.FieldIsWritable).Where(_writableLoops.Add).ToList();
		var readOnly = FindKnownTests(condition, holds)
			.Where(IsReadOnlyTest)
			.Select(static known => ((ResolvedMetadataExpressionNode)known.Test).Loop!)
			.Where(_readOnlyMethodLoops.Add)
			.ToList();
		
		var defaulted = FindMetadataTests(tests, MetadataKind.CaseHasDefault).Where(_defaultLoops.Add).ToList();
		var values = FindMetadataTests(tests, MetadataKind.ArgumentIsValue).Where(_valueArgumentLoops.Add).ToList();
		var cases = new List<(Symbol Root, CaseNarrowing? Previous, CaseNarrowing Current)>();
		foreach (var test in tests.OfType<ResolvedIsExpressionNode>())
		{
			if (test.Pattern.CaseLoop is { } caseLoop && FindNarrowedRoot(test.Value) is { } root)
				cases.Add((root, _caseNarrowings.GetValueOrDefault(root), NarrowCase(root, caseLoop)));
		}
		
		var typeNarrowings = tests.OfType<ResolvedMetadataExpressionNode>()
			.Where(NarrowsType)
			.Select(static test => (TypeParameterSymbol)test.Tested!)
			.ToList();
		
		ImmutableArray<TypeParameterSymbol> declared = [..tests.SelectMany(static test => GetDeclaredTypes(test))];
		var typed = FindKnownTests(condition, holds)
			.Where(IsTypeArgumentTest)
			.Select(static known => ((ResolvedMetadataExpressionNode)known.Test).Loop!.ItemType)
			.ToList();
		
		var scoped = typeNarrowings.Count > 0 || !declared.IsEmpty || typed.Count > 0;
		if (scoped)
		{
			var context = CurrentResolutionContext;
			var map = context.TypeNarrowings?.ToDictionary() ?? [];
			foreach (var narrowed in typeNarrowings)
				map[narrowed.Origin!] = narrowed.Shapes is [var shape, ..] ? shape : narrowed;
			
			foreach (var parameter in declared)
			{
				if (_typePool.SubstituteKnown(parameter) is var value && value != parameter)
					map[parameter] = value;
			}
			
			foreach (var (origin, narrowed) in map.ToList())
				map[origin] = _typePool.Substitute(narrowed, map);
			
			_resolutionContexts.Push(context with
			{
				TypeNarrowings = map,
				ScopedTypes = [..context.ScopedTypes.IsDefault ? [] : context.ScopedTypes, ..declared],
				UntestedArguments = context.UntestedArguments.IsDefault
					? context.UntestedArguments
					: [..context.UntestedArguments.Where(argument => !typed.Contains(argument))]
			});
		}
		
		try
		{
			return resolve();
		}
		finally
		{
			if (scoped)
				_resolutionContexts.Pop();
			
			foreach (var (loop, narrowed) in Enumerable.Reverse(previous))
			{
				if (narrowed is null)
					_narrowings.Remove(loop);
				else
					_narrowings[loop] = narrowed;
			}
			
			foreach (var (standIn, narrowed) in Enumerable.Reverse(previousInstantiations))
			{
				if (narrowed is null)
					_instantiationNarrowings.Remove(standIn);
				else
					_instantiationNarrowings[standIn] = narrowed;
			}
			
			_writableLoops.ExceptWith(writable);
			_readOnlyMethodLoops.ExceptWith(readOnly);
			_defaultLoops.ExceptWith(defaulted);
			_valueArgumentLoops.ExceptWith(values);
			foreach (var (root, earlier, current) in Enumerable.Reverse(cases))
			{
				if (_caseNarrowings.GetValueOrDefault(root) != current)
					continue;
				
				if (earlier is null)
					_caseNarrowings.Remove(root);
				else
					_caseNarrowings[root] = earlier;
			}
		}
	}
	
	private static bool Exits(IResolvedStatementNode statement) => statement switch
	{
		ResolvedBlockStatementNode { Statements: [.., var last] } => Exits(last),
		ResolvedExpressionStatementNode { Expression: var expression } =>
			expression is ResolvedReturnExpressionNode or ResolvedBreakExpressionNode
				or ResolvedContinueExpressionNode ||
			expression.Type is NeverType,
		ResolvedIfStatementNode { Else: { } otherwise } node => Exits(node.Then) && Exits(otherwise),
		_ => false
	};
	
	private List<IResolvedStatementNode> VisitStatements(BlockStatementNode block, int start)
	{
		var statements = new List<IResolvedStatementNode>();
		for (var i = start; i < block.StatementNodes.Length; i++)
		{
			var statement = VisitNode(block.StatementNodes[i]);
			if (i + 1 < block.StatementNodes.Length &&
			    statement is ResolvedIfStatementNode { Else: null } exiting && Exits(exiting.Then) &&
			    (FindHeldTests(exiting.Condition, false).Any(Narrows) ||
			     FindKnownTests(exiting.Condition, false)
				     .Any(known => IsReadOnlyTest(known) || IsTypeArgumentTest(known))))
			{
				var rest = WithNarrowings(exiting.Condition, false, () =>
				{
					_resolutionContexts.Push(CurrentResolutionContext with
					{
						LocalScope = CurrentScope.With(GetBindings(exiting.Condition, false))
					});
					
					var remaining = VisitStatements(block, i + 1);
					_resolutionContexts.Pop();
					return remaining;
				});
				
				statements.Add(new ResolvedIfStatementNode(exiting.Condition, exiting.Then,
					new ResolvedBlockStatementNode(rest, block), exiting.Syntax));
				
				return statements;
			}
			
			statements.Add(statement);
		}
		
		return statements;
	}
}