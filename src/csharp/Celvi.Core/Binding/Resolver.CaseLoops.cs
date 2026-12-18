using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private sealed class CaseNarrowing(MetadataLoop loop, int openLoops)
	{
		public MetadataLoop Loop { get; } = loop;
		public int OpenLoops { get; } = openLoops;
		public HashSet<int> ReadIn { get; } = [];
	}
	
	private readonly Dictionary<Symbol, CaseNarrowing> _caseNarrowings = [];
	private readonly HashSet<MetadataLoop> _defaultLoops = [];
	private readonly List<int> _openLoops = [];
	private int loopCount;
	
	private T InLoop<T>(Func<T> resolve)
	{
		_openLoops.Add(loopCount++);
		try
		{
			return resolve();
		}
		finally
		{
			_openLoops.RemoveAt(_openLoops.Count - 1);
		}
	}
	
	private static Symbol? FindNarrowedRoot(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: var symbol } => symbol,
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar, Operand: ResolvedVarExpressionNode { Symbol: var symbol }
		} => symbol,
		_ => null
	};
	
	private CaseNarrowing NarrowCase(Symbol variable, MetadataLoop loop) =>
		_caseNarrowings[variable] = new(loop, _openLoops.Count);
	
	private void EndCaseNarrowing(IResolvedExpressionNode place)
	{
		if (FindNarrowedRoot(place) is not { } root || !_caseNarrowings.Remove(root, out var narrowing))
			return;
		
		if (_openLoops.Skip(narrowing.OpenLoops).Any(narrowing.ReadIn.Contains))
			Diagnostics.Add(new(DiagnosticSeverity.Error, place.Syntax.SourceLocation,
				$"Cannot change '{root.Name}' in a loop that reads its payload"));
	}
	
	private bool ReadsKnownCase(IResolvedExpressionNode receiver, MetadataLoop caseLoop)
	{
		if (FindNarrowedRoot(receiver) is not { } root || !_caseNarrowings.TryGetValue(root, out var narrowing) ||
		    narrowing.Loop != caseLoop)
			return false;
		
		narrowing.ReadIn.UnionWith(_openLoops.Skip(narrowing.OpenLoops));
		return true;
	}
	
	private IResolvedExpressionNode? TryResolveCaseTest(IsExpressionNode node, IResolvedExpressionNode value)
	{
		var pattern = node.Pattern;
		Token? name = pattern switch
		{
			{
				Kind: PatternKind.Case, TypePath.IsEmpty: true, Elements.IsEmpty: true, HasParentheses: false,
				Binding: null
			} => pattern.CaseName,
			{ Kind: PatternKind.Value, Value: VarExpressionNode variable } => variable.Identifier,
			_ => null
		};
		
		if (name is not { } token || CurrentScope.Resolve(token.Text) is not LocalVariableSymbol
		    {
			    Type: LoopItemType { Loop: { Kind: MetadataListKind.Cases } loop }
		    } local)
			return null;
		
		MarkUsed(local);
		RecordName?.Invoke(token, local);
		RejectConstantPattern(pattern);
		if (IsInLambda(loop, node, local.Name))
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var subject = value;
		if (subject.Type is PointerType { BaseType: var pointee } && pointee == loop.Described)
			subject = new ResolvedUnaryOpExpressionNode(subject, new NativeImpl(TokenType.OpStar, pointee), node.Value);
		
		return subject.Type == loop.Described
			? new ResolvedIsExpressionNode(subject, new ResolvedPattern(null, []) { CaseLoop = loop }, false, false,
				node)
			: Error(node, $"Cannot convert type '{subject.Type.Name}' to '{loop.Described.Name}'", NativeSymbols.Bool,
				node.Value);
	}
	
	private IResolvedExpressionNode ResolveCaseValue(AccessExpressionNode node, MetadataLoop loop)
	{
		if (loop.Described is not (EnumSymbol or TypeParameterSymbol))
			return Error(node, $"'{loop.Described.Name}' isn't an enum", CurrentTargetType,
				node.Member.SourceLocation);
		
		var hasValue = loop.Described is EnumSymbol { HasPayload: false } or TypeParameterSymbol { IsEnum: true } ||
		               _defaultLoops.Contains(loop);
		
		return hasValue
			? new ResolvedMetadataExpressionNode(MetadataKind.CaseValue, loop.Described, node) { Loop = loop }
			: Error(node, $"Cannot use '{node.Member.Text}' outside a test of 'hasDefault'", CurrentTargetType,
				node.Member.SourceLocation);
	}
}