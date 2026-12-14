using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	public CompletionProbe? Probe { get; init; }
	
	private void ProbeName(Token name) => ProbeName(name, CurrentTargetType);
	
	private void ProbeName(Token name, TypeSymbol? expectedType, IEnumerable<TypeSymbol>? caseTypes = null)
	{
		if (Probe is null)
			return;
		
		if (Probe.Covers(name))
			Probe.Capture(CompletionPlace.Name,
				GetTargetCaseCandidates(caseTypes ?? (expectedType is null ? [] : [expectedType]))
					.Concat(GetNameCandidates()), expectedType, CurrentResolutionContext.File.Syntax,
				GetImportableCandidates());
		
		Probe.CaptureCall(name, GetNameCandidates());
	}
	
	private static IEnumerable<CompletionCandidate> GetTargetCaseCandidates(IEnumerable<TypeSymbol> types) => types
		.OfType<EnumSymbol>()
		.ToOrderedSet()
		.SelectMany(static enumType =>
			enumType.Cases.Select(enumCase => new CompletionCandidate(enumCase, Type: enumType)));
	
	private IEnumerable<CompletionCandidate> GetNameCandidates() =>
		CurrentResolutionContext.GetAllSymbols().ToOrderedSet().Select(ToCandidate);
	
	private IEnumerable<CompletionCandidate> GetImportableCandidates() => CurrentResolutionContext
		.GetImportableSymbols()
		.Where(static entry => entry.Symbol is not TraitSymbol)
		.Select(entry => ToCandidate(entry.Symbol) with { Import = entry.Import });
	
	private void ProbeMember(AccessExpressionNode node, Func<IEnumerable<CompletionCandidate>> candidates)
	{
		if (Probe is null)
			return;
		
		if (Probe.Covers(node.Member))
			Probe.Capture(CompletionPlace.Member, candidates(), CurrentTargetType);
		
		Probe.CaptureCall(node.Member, candidates());
	}
	
	private void ProbeCall(CallExpressionNode node)
	{
		if (Probe is null || FindCallee(node.Target) is not { } callee)
			return;
		
		var (source, range) = node.SourceLocation;
		var start = node.OpenParen.SourceLocation.Range.End;
		var end = node.CloseParen?.SourceLocation.Range.Start ?? source.FindLineEnd(range.End);
		Probe.EnterCall(callee, new(source, new TextRange(start, end)),
			node.Arguments.Select(static argument => argument.SourceLocation));
	}
	
	private static Token? FindCallee(IExpressionNode target) => target switch
	{
		VarExpressionNode name => name.Identifier,
		AccessExpressionNode access => access.Member,
		IndexerExpressionNode indexer => FindCallee(indexer.Target),
		_ => null
	};
	
	private void ProbePattern(PatternNode pattern, TypeSymbol subjectType)
	{
		if (pattern.Kind is PatternKind.Case or PatternKind.Type && Probe?.Covers(pattern.CaseName) == true)
			Probe.Capture(CompletionPlace.Member, subjectType.OriginalDefinition is EnumSymbol enumType
				? enumType.Cases.Select(enumCase => new CompletionCandidate(enumCase, Type: subjectType))
				: [], null);
	}
	
	private CompletionCandidate ToCandidate(Symbol symbol) => symbol switch
	{
		FunctionSymbol function => new(symbol, _signatures.FindFunctionInfo(function)),
		GlobalSymbol global => new(symbol, Global: _signatures.GetGlobalInfo(global)),
		ParameterSymbol parameter when CurrentResolutionContext.ContainingFunction is { } containing &&
		                               containing.Symbol.Parameters.IndexOf(parameter) is >= 0 and var index &&
		                               index < containing.Signature.ParameterTypes.Length =>
			new(symbol, Type: containing.Signature.GetDeclaredType(index)),
		_ => new(symbol)
	};
	
	private IEnumerable<CompletionCandidate> GetModuleCandidates(ModulePathSymbol module) =>
		CurrentResolutionContext.GetModuleMembers(module).Select(ToCandidate);
	
	private IEnumerable<CompletionCandidate> GetValueMemberCandidates(TypeSymbol type)
	{
		TypeSymbol[] owners = type switch
		{
			PointerType { BaseType: var baseType } when baseType != NativeSymbols.Void => [baseType],
			_ when GetDereferenceTarget(type) is { } target => [type, target],
			_ => [type]
		};
		
		foreach (var owner in owners)
		{
			foreach (var name in GetMemberNames(owner))
			{
				if (_typePool.ResolveMember(owner, name) is FieldSymbol field && CanAccess(owner, field.Visibility))
					yield return new(field);
				
				if ((GetPropertyMember(owner, name) ?? _typePool.ResolveMember(owner, name) as PropertySymbol) is
				    { } property && CanAccess(owner, property))
					yield return new(property, Type: GetCandidatePropertyType(property, owner));
				
				foreach (var method in FindFunctions(owner, name)
					         .Where(method => method.HasReceiver && CanAccess(owner, method.Function)))
					yield return new(method, GetFunctionInfo(method, owner));
			}
		}
	}
	
	private TypeSymbol? GetCandidatePropertyType(PropertySymbol property, TypeSymbol owner) =>
		GetPropertyType(property, owner) is not InvalidType and var type ? type :
		_typePool.TryGetTypeOfMember(property, out var stored) ? stored : null;
	
	private IEnumerable<CompletionCandidate> GetStaticCandidates(TypeSymbol type)
	{
		if (type.OriginalDefinition is EnumSymbol enumType)
		{
			foreach (var enumCase in enumType.Cases)
				yield return new(enumCase, Type: type);
		}
		
		if (type.OriginalDefinition is NamedTypeSymbol named)
		{
			foreach (var field in named.StaticFields.Where(CurrentResolutionContext.IsVisible))
				yield return ToCandidate(field);
		}
		
		foreach (var use in GetTypeConstants(type).Where(use => type.GetStaticField(use.Constant.Name) is null)
			         .FirstOfEach(static use => use.Constant.Name))
			yield return ToCandidate(use.Constant);
		
		foreach (var name in GetMemberNames(type))
		{
			foreach (var method in FindStatics(type, name).Where(method => CanAccess(type, method.Function)))
				yield return new(method, GetFunctionInfo(method, type));
		}
	}
}