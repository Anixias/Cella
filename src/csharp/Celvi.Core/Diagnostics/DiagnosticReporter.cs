using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Diagnostics;

public static class DiagnosticReporter
{
	public static string DescribeFunction(FunctionSymbol function, bool startsSentence = false) =>
		function.Syntax is LambdaDeclarationNode
			? startsSentence ? "This lambda" : "this lambda"
			: $"'{function.Name}'";
	
	public const string RemoveUnreachableTitle = "Remove unreachable code";
	
	public static Diagnostic ReportUnreachableCode(SourceLocation location) =>
		new(DiagnosticSeverity.Warning, location, "Unreachable code") { Lint = Lints.UnreachableCode };
	
	public static Diagnostic ReportBinaryOpMismatch(OperatorRegistry registry, IResolvedExpressionNode left, Token op,
		IResolvedExpressionNode right, SourceLocation location)
	{
		if ((FindInexactInteger(left, right) ?? FindInexactInteger(right, left)) is var (literal, floatType))
			return new(DiagnosticSeverity.Error, literal.Syntax.SourceLocation,
				$"'{literal.Syntax.SourceLocation.GetText()}' can't be represented exactly in '{floatType}'");
		
		var (leftName, rightName) = (DescribeType(left.Type), DescribeType(right.Type));
		var message = $"No operation defined for '{op.Text}' between '{leftName}' and '{rightName}'";
		var hints = new List<string>();
		
		// One side is a pointer to the other side's type
		if (left.Type is PointerType leftPtr && leftPtr.BaseType == right.Type)
		{
			if (HasExactBinary(registry, leftPtr.BaseType, op.Type, right.Type))
			{
				hints.Add($"Did you mean '{ApplyUnary(TokenType.OpStar, left.Syntax)} {op.Text} " +
				          $"{right.Syntax.SourceLocation.GetText()}'?");
			}
		}
		else if (right.Type is PointerType rightPtr && rightPtr.BaseType == left.Type)
		{
			if (HasExactBinary(registry, left.Type, op.Type, rightPtr.BaseType))
			{
				hints.Add($"Did you mean '{left.Syntax.SourceLocation.GetText()} {op.Text} " +
				          $"{ApplyUnary(TokenType.OpStar, right.Syntax)}'?");
			}
		}
		
		return new Diagnostic(DiagnosticSeverity.Error, location, message)
		{
			Hints = hints.ToImmutableArray()
		};
	}
	
	private static (IResolvedExpressionNode Literal, string FloatType)? FindInexactInteger(
		IResolvedExpressionNode literal, IResolvedExpressionNode other)
	{
		if (literal is not ResolvedLiteralExpressionNode { Type: UntypedIntegerType, Value: BigInteger value })
			return null;
		
		return other.Type switch
		{
			FloatType { Kind: PrimitiveTypeKind.Float32 } type when IsInexact((float)value) => (literal, type.Name),
			FloatType type when IsInexact((double)value) => (literal, type.Name),
			UntypedFloatType when IsInexact((double)value) => (literal, NativeSymbols.Float64.Name),
			_ => null
		};
		
		bool IsInexact(double converted) => !double.IsFinite(converted) || new BigInteger(converted) != value;
	}
	
	public static Diagnostic ReportUndefinedSymbol(ISyntaxNode node, string missingName,
		IEnumerable<IEnumerable<string>> scopes, SourceLocation? nameLocation = null) =>
		ReportUndefined(node.SourceLocation, $"Symbol '{missingName}' not found in this scope", missingName, scopes,
			nameLocation);
	
	public static Diagnostic ReportUndefinedType(SourceLocation location, string missingName,
		IEnumerable<string> availableNames) =>
		ReportUndefined(location, $"Type '{missingName}' not found in this scope", missingName, [availableNames]);
	
	public static Diagnostic ReportUndefinedModule(SourceLocation location, string missingName,
		IEnumerable<string> availableNames) =>
		ReportUndefined(location, $"Module '{missingName}' not found", missingName, [availableNames]);
	
	public static Diagnostic ReportUndefinedMember(SourceLocation location, ModulePathSymbol module, string missingName,
		IEnumerable<string> memberNames)
	{
		if (module.Parent is null)
			return ReportUndefinedModule(location, missingName, module.Children.Keys);
		
		if (module.PrivateMembers.TryGetValue(missingName, out var hidden))
			return ReportHidden(location, $"{module.Path}.{missingName}", hidden.Max(ModuleIndex.GetVisibility), false);
		
		return ReportUndefined(location, $"Module '{module.Path}' has no member '{missingName}'", missingName,
			[memberNames.Concat(module.Children.Keys)]);
	}
	
	public static Diagnostic ReportHidden(SourceLocation location, string name, Visibility visibility, bool isMember) =>
		ReportHidden(location, name, DescribeScope(visibility, isMember));
	
	public static Diagnostic ReportHidden(SourceLocation location, string name, string scope) =>
		new(DiagnosticSeverity.Error, location, $"'{name}' is private to its {scope}");
	
	public static Diagnostic ReportReadOnly(SourceLocation location, string name, Visibility visibility) =>
		ReportReadOnly(location, name, DescribeScope(visibility, true));
	
	public static Diagnostic ReportReadOnly(SourceLocation location, string name, string scope) =>
		new(DiagnosticSeverity.Error, location, $"'{name}' is read-only outside its {scope}");
	
	public static Diagnostic ReportWriteOnly(SourceLocation location, string name, string scope) =>
		new(DiagnosticSeverity.Error, location, $"'{name}' is write-only outside its {scope}");
	
	public static string DescribeScope(Visibility visibility, bool isMember) => visibility switch
	{
		Visibility.Project => "project",
		Visibility.Private => isMember ? "type" : "file",
		_ => "module"
	};
	
	public static Diagnostic ReportUndefinedCase(SourceLocation location, string enumName, string missingName,
		IEnumerable<string> caseNames) =>
		ReportUndefined(location, $"'{enumName}' has no case '{missingName}'", missingName, [caseNames]);
	
	public static string DescribeReceiver(ParameterMode mode) => mode switch
	{
		ParameterMode.Mut => "mut self",
		ParameterMode.Value => "own self",
		_ => "self"
	};
	
	public static string DescribeType(TypeSymbol type) => type switch
	{
		NamedTypeSymbol { IsGenericDefinition: true } generic =>
			$"{generic.Name}[{string.Join(", ", generic.TypeParameters.Select(static parameter => parameter.Name))}]",
		PointerType { BaseType: var baseType } pointer when baseType != NativeSymbols.Void && baseType is not DynType =>
			$"{(pointer.IsReadOnly ? "imm" : "ptr")}[{DescribeType(baseType)}]",
		_ => type.Name
	};
	
	public static string JoinNames(IReadOnlyList<string> names) => names.Count == 1
		? $"'{names[0]}'"
		: $"{string.Join(", ", names.Take(names.Count - 1).Select(static name => $"'{name}'"))} and '{names[^1]}'";
	
	public static IEnumerable<Diagnostic> ReportDuplicates(IEnumerable<Token> identifiers,
		Func<string, string> describe) => identifiers
		.Where(static identifier => !identifier.IsDiscard)
		.GroupBy(static identifier => identifier.Text)
		.Where(static sameName => sameName.Count() > 1)
		.SelectMany(sameName => sameName.Select(identifier =>
			new Diagnostic(DiagnosticSeverity.Error, identifier.SourceLocation, describe(sameName.Key))));
	
	private static Diagnostic ReportUndefined(SourceLocation location, string message, string missingName,
		IEnumerable<IEnumerable<string>> scopes, SourceLocation? nameLocation = null) =>
		WithSuggestion(new(DiagnosticSeverity.Error, location, message), FindBestMatch(missingName, scopes),
			nameLocation);
	
	public static Diagnostic
		WithSuggestion(Diagnostic diagnostic, string? match, SourceLocation? nameLocation = null) =>
		match is null
			? diagnostic
			: diagnostic with
			{
				Hints = [..diagnostic.Hints, DescribeSuggestion(match)],
				Fixes = [..diagnostic.Fixes, SuggestionFix(nameLocation ?? diagnostic.SourceLocation, match)]
			};
	
	public static DiagnosticFix SuggestionFix(SourceLocation location, string match) =>
		DiagnosticFix.Replace($"Change to '{match}'", location, match);
	
	public static string DescribeSuggestion(string match) => $"Did you mean '{match}'?";
	
	public static string? FindSuggestion(string missingName, IEnumerable<string> availableNames) =>
		FindBestMatch(missingName, availableNames) is { } match ? DescribeSuggestion(match) : null;
	
	public static string? FindBestMatch(string missingName, params IEnumerable<IEnumerable<string>> scopes)
	{
		var threshold = missingName.Length switch
		{
			> 5 => 3,
			> 4 => 2,
			> 1 => 1,
			_ => -1
		};
		
		return scopes
			.SelectMany(static (names, scope) => names.Select(name => (Name: name, Scope: scope)))
			.Where(entry => entry.Name != missingName && Math.Abs(entry.Name.Length - missingName.Length) <= threshold)
			.Select(entry => (entry.Name, entry.Scope, Distance: MeasureDistance(missingName, entry.Name)))
			.Where(entry => entry.Distance <= threshold)
			.OrderBy(static entry => entry.Distance)
			.ThenBy(static entry => entry.Scope)
			.ThenBy(static entry => entry.Name, StringComparer.Ordinal)
			.Select(static entry => entry.Name)
			.FirstOrDefault();
	}
	
	private static int MeasureDistance(string missingName, string name) =>
		string.Equals(name, missingName, StringComparison.OrdinalIgnoreCase) ? 0 : EditDistance(missingName, name);
	
	private static bool HasExactBinary(OperatorRegistry registry, TypeSymbol left, TokenType op,
		TypeSymbol right)
	{
		foreach (var candidate in registry.GetBinaryCandidates(op))
		{
			var parameters = candidate.ParameterTypes;
			if (parameters.Length == 2 && parameters[0] == left && parameters[1] == right)
				return true;
		}
		
		return false;
	}
	
	private static string ApplyUnary(TokenType op, IExpressionNode operand) => operand.IsContained
		? $"{op.Representation}{operand.SourceLocation.GetText()}"
		: $"{op.Representation}({operand.SourceLocation.GetText()})";
	
	private static int EditDistance(string source, string target)
	{
		var distances = new int[source.Length + 1, target.Length + 1];
		for (var i = 0; i <= source.Length; i++)
			distances[i, 0] = i;
		
		for (var j = 0; j <= target.Length; j++)
			distances[0, j] = j;
		
		for (var i = 1; i <= source.Length; i++)
		{
			for (var j = 1; j <= target.Length; j++)
			{
				var cost = source[i - 1] == target[j - 1] ? 0 : 1;
				var distance = Math.Min(Math.Min(distances[i - 1, j] + 1, distances[i, j - 1] + 1),
					distances[i - 1, j - 1] + cost);
				
				if (i > 1 && j > 1 && source[i - 1] == target[j - 2] && source[i - 2] == target[j - 1])
					distance = Math.Min(distance, distances[i - 2, j - 2] + 1);
				
				distances[i, j] = distance;
			}
		}
		
		return distances[source.Length, target.Length];
	}
}