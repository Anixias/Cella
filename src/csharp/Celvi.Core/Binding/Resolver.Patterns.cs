using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private (IResolvedExpressionNode Value, EnumSymbol? Type) ResolveMatchedValue(IExpressionNode node)
	{
		var value = AsPlace(VisitNode(node, null));
		if (!IsInvalid(value) && value.Type is UntypedType)
			value = MaterializeAsDefault(value);
		
		if (value.Type is EnumSymbol enumType)
			return (value, enumType);
		
		if (value.Type == NativeSymbols.Void)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, "Cannot match 'void' values"));
		
		return (value, null);
	}
	
	private IResolvedExpressionNode TakeOwnership(IResolvedExpressionNode value, IExpressionNode syntax, bool isMut,
		IEnumerable<PatternNode?> patterns)
	{
		if (isMut)
			return MakeWritable(value);
		
		return !IsDestructurable(value.Type) || !IsOwnedOutright(value) ||
		       !patterns.Any(pattern => MovesPayload(pattern, value.Type))
			? value
			: new ResolvedOwnExpressionNode(value, syntax);
	}
	
	private bool MovesPayload(PatternNode? pattern, TypeSymbol type)
	{
		if (pattern is null)
			return false;
		
		if (pattern.Binding is { } binding && MovesValue(binding, type))
			return true;
		
		if (type is not EnumSymbol enumType)
			return type is not RecordSymbol { HasDestructor: true } && pattern.IsDestructuring &&
			       pattern.Elements.Any(element => GetFieldName(element) is { } name &&
			                                       _typePool.ResolveMember(type, name.Text) is FieldSymbol field &&
			                                       MovesSlot(element, GetMemberType(field)));
		
		if (pattern.Kind != PatternKind.Case ||
		    enumType.Cases.FirstOrDefault(c => c.Name == pattern.CaseName.Text) is not { } enumCase)
			return false;
		
		var payloadTypes = _typePool.GetPayloadTypes(enumType, enumCase);
		for (var i = 0; i < pattern.Elements.Length && i < payloadTypes.Length; i++)
		{
			if (MovesSlot(pattern.Elements[i], payloadTypes[i]))
				return true;
		}
		
		return false;
	}
	
	private bool MovesSlot(PatternNode element, TypeSymbol type) =>
		element.Kind == PatternKind.Binding ? MovesValue(element, type) : MovesPayload(element, type);
	
	private bool MovesValue(PatternNode binding, TypeSymbol type) =>
		binding.Mode?.Type is TokenType.KeywordVal or TokenType.KeywordVar && !_typePool.IsCopy(type);
	
	private static Token? GetFieldName(PatternNode element) =>
		element.Field ?? (element.Kind == PatternKind.Binding ? element.CaseName : null);
	
	private bool OwnsValue(IResolvedExpressionNode value) =>
		IsDestructurable(value.Type) && !_typePool.IsCopy(value.Type) && !IsStored(value);
	
	private static bool IsDestructurable(TypeSymbol type) => type is EnumSymbol or RecordSymbol;
	
	private static bool IsStored(IResolvedExpressionNode value) => value switch
	{
		ResolvedVarExpressionNode or ResolvedGlobalExpressionNode or ResolvedTemporaryExpressionNode => true,
		ResolvedAccessExpressionNode { Member: FieldSymbol } e => IsStored(e.Target),
		ResolvedIndexerExpressionNode e => IsStored(e.Target),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar } => true,
		ResolvedAssignmentExpressionNode e => IsStored(e.Left),
		_ => false
	};
	
	private ResolvedPattern? ResolvePattern(PatternNode pattern, EnumSymbol enumType, bool isMut, bool ownsValue)
	{
		if (pattern.TypePath.Length > 0 && !IsEnumName(pattern.TypePath, enumType))
			return null;
		
		if (pattern.CaseName.IsDiscard)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, pattern.CaseName.SourceLocation,
				"Cannot use '_' as a value"));
			
			return null;
		}
		
		if (FindCase(enumType, pattern.CaseName) is not { } enumCase)
			return null;
		
		isMut &= !enumType.IsMatch;
		
		var payloadTypes = _typePool.GetPayloadTypes(enumType, enumCase);
		if (pattern.Elements.Length != payloadTypes.Length || pattern.HasParentheses == payloadTypes.IsEmpty)
		{
			Diagnostics.Add(ReportPayloadCount(pattern.SourceLocation, enumType, enumCase));
			return null;
		}
		
		var bindings = new LocalVariableSymbol?[payloadTypes.Length];
		var elements = new ResolvedPattern?[payloadTypes.Length];
		for (var i = 0; i < payloadTypes.Length; i++)
		{
			var element = pattern.Elements[i];
			if (element.Field is { } field)
			{
				Diagnostics.Add(new(DiagnosticSeverity.Error, field.SourceLocation, "Cannot name payload values"));
				return null;
			}
			
			if (!ResolveSlot(element, payloadTypes[i], isMut, ownsValue, false, out bindings[i], out elements[i]))
				return null;
		}
		
		var resolved = new ResolvedPattern(enumCase, bindings)
			{ Elements = [..elements], EnumType = enumType, Syntax = pattern };
		
		ReportRepeatedBindings(resolved.AllBindings);
		return resolved;
	}
	
	private bool ResolveSlot(PatternNode element, TypeSymbol type, bool isMut, bool ownsValue, bool movesFields,
		out LocalVariableSymbol? binding, out ResolvedPattern? nested)
	{
		binding = null;
		nested = null;
		if (element.Kind == PatternKind.Binding)
		{
			binding = CreateBinding(element.CaseName, element.Mode, type, isMut,
				ownsValue || movesFields && MovesValue(element, type));
			
			return true;
		}
		
		if (type is DynType dyn && element.Kind is PatternKind.Case or PatternKind.Type)
		{
			nested = ResolveTypePattern(element, dyn, isMut, element.Binding);
			return nested is not null;
		}
		
		nested = ResolveArmPattern(element, type, isMut, ownsValue);
		if (nested is null)
			return false;
		
		if (element.Binding is not { } trailing)
			return true;
		
		if (trailing.Mode is null)
			ReportUntypedBinding(trailing);
		
		binding = CreateBinding(trailing.CaseName, trailing.Mode, type, isMut,
			ownsValue || movesFields && MovesValue(trailing, type));
		
		if (binding is { IsAlias: false } && _typePool.NeedsDrop(type) && nested.HasBindings)
			Diagnostics.Add(new(DiagnosticSeverity.Error, binding.Identifier.SourceLocation,
				$"Cannot move '{binding.Name}' and bind its parts"));
		
		return true;
	}
	
	private List<LocalVariableSymbol?> CreateBindings(PatternNode pattern, bool isMut, bool ownsValue)
	{
		var bindings = new List<LocalVariableSymbol?>();
		if (pattern.Binding is { } trailing)
			bindings.Add(CreateBinding(trailing.CaseName, trailing.Mode, NativeSymbols.Invalid, isMut, ownsValue));
		
		foreach (var element in pattern.Elements)
		{
			if (element.Kind == PatternKind.Binding)
				bindings.Add(CreateBinding(element.CaseName, element.Mode, NativeSymbols.Invalid, isMut, ownsValue));
			else
				bindings.AddRange(CreateBindings(element, isMut, ownsValue));
		}
		
		return bindings;
	}
	
	private ResolvedPattern? ResolveTopPattern(PatternNode syntax, TypeSymbol subjectType, bool isMut, bool ownsValue)
	{
		if (syntax.Binding is not { } binding ||
		    subjectType is DynType && syntax.Kind is PatternKind.Case or PatternKind.Type)
			return ResolveArmPattern(syntax, subjectType, isMut, ownsValue);
		
		ReportUntypedBinding(binding);
		return null;
	}
	
	private void ReportUntypedBinding(PatternNode binding) =>
		Diagnostics.Add(new(DiagnosticSeverity.Error, binding.SourceLocation,
			$"Expected a type test before '{binding.CaseName.Text}'"));
	
	private ResolvedPattern? ResolveArmPattern(PatternNode syntax, TypeSymbol subjectType, bool isMut, bool ownsValue)
	{
		ProbePattern(syntax, subjectType);
		if (IsInvalid(subjectType))
			return null;
		
		switch (syntax.Kind)
		{
			case PatternKind.Case when subjectType is EnumSymbol enumType && IsCasePattern(syntax, enumType):
				return ResolvePattern(syntax, enumType, isMut, ownsValue);
			
			case PatternKind.Case or PatternKind.Type when subjectType is DynType dyn:
				return ResolveTypePattern(syntax, dyn, isMut, syntax.Binding);
			
			case PatternKind.Case when syntax.IsDestructuring && subjectType is not EnumSymbol:
				return ResolveRecordPattern(syntax, subjectType, isMut, ownsValue);
			
			case PatternKind.Case when syntax.Value is not null:
			case PatternKind.Value or PatternKind.Range or PatternKind.Relational:
				return ResolveTestPattern(syntax, subjectType);
			
			default:
				Diagnostics.Add(new(DiagnosticSeverity.Error, syntax.SourceLocation, "Expected a value"));
				return null;
		}
	}
	
	private bool IsCasePattern(PatternNode syntax, EnumSymbol enumType)
	{
		if (syntax.Value is null || syntax.HasParentheses)
			return true;
		
		var context = CurrentResolutionContext;
		if (syntax.TypePath.IsEmpty)
			return enumType.Cases.Any(enumCase => enumCase.Name == syntax.CaseName.Text) ||
			       context.Resolve(syntax.CaseName.Text) is null or TypeSymbol ||
			       TypeOverloads.FindFamily(context.Resolve(syntax.CaseName.Text)) is [NamedTypeSymbol, ..];
		
		var symbol = context.Resolve(syntax.TypePath[0].Text);
		foreach (var part in syntax.TypePath.Skip(1))
			symbol = symbol is ModulePathSymbol module ? context.ResolveMember(module, part.Text) : null;
		
		return symbol is null or TypeSymbol || TypeOverloads.FindFamily(symbol) is [NamedTypeSymbol, ..];
	}
	
	private ResolvedPattern? ResolveTestPattern(PatternNode syntax, TypeSymbol subjectType)
	{
		ProbePattern(syntax, subjectType);
		var location = syntax.SourceLocation;
		var isCopy = _typePool.IsCopy(subjectType);
		var subject = new LocalVariableSymbol(new Token(TokenType.Identifier, location, "match"),
			isCopy || IsInvalid(subjectType) ? subjectType : _typePool.GetPointerType(subjectType), false)
		{
			IsSynthesized = true,
			IsPatternBinding = true,
			IsAlias = !isCopy && !IsInvalid(subjectType)
		};
		
		var checkpoint = OpenCheckpoint();
		var resolved = ResolveExpected(NativeSymbols.Bool,
			() => ResolvePatternTest(syntax, ResolveSymbolValue(syntax.Value!, subject)));
		
		var hasErrors = checkpoint.HasErrors;
		Commit(checkpoint);
		if (IsInvalid(resolved) || hasErrors)
			return null;
		
		if (syntax.Kind != PatternKind.Range && subjectType is FloatType or UntypedFloatType &&
		    syntax.Operator?.Type is null or TokenType.OpBangEqual)
			Diagnostics.Add(new(DiagnosticSeverity.Warning, location, "Float patterns compare exactly")
			{
				Lint = Lints.FloatPattern
			});
		
		var (constant, spans) = FindPatternConstants(syntax, resolved, subjectType);
		return new ResolvedPattern(null, []) { Subject = subject, Test = resolved, Constant = constant, Spans = spans };
	}
	
	private IResolvedExpressionNode ResolvePatternTest(PatternNode syntax, IResolvedExpressionNode subject)
	{
		var value = syntax.Value!;
		if (syntax is { Kind: PatternKind.Range, Operator: { } range, Upper: { } upper })
		{
			var location = range.SourceLocation;
			ImmutableArray<Token> ops =
			[
				new(TokenType.OpLessEqual, location, "<="),
				syntax.IsInclusive ? new(TokenType.OpLessEqual, location, "<=") : new(TokenType.OpLess, location, "<")
			];
			
			var operands = VisitChainOperands([value, value, upper], [null, subject, null]);
			return ResolveChainLinks(value, ops, [value.SourceLocation, location, upper.SourceLocation], operands);
		}
		
		var op = syntax.Operator ?? new Token(TokenType.OpEqualEqual, value.SourceLocation, "==");
		return ResolveBinaryOperation(value, op, subject, VisitRightOperand(value, op, subject));
	}
	
	private (Constant? Constant, ImmutableArray<(BigInteger Low, BigInteger High)> Spans) FindPatternConstants(
		PatternNode syntax, IResolvedExpressionNode test, TypeSymbol subjectType)
	{
		if (FindLimits(subjectType) is not var (min, max))
			return (null, []);
		
		switch (test)
		{
			case ResolvedChainedExpressionNode { Operands: [var lower, _, var upper] } chain
				when chain.Links.All(static link => link.Operation is NativeImpl) &&
				     GetPatternValue(_evaluator.Evaluate(lower)) is { } low &&
				     GetPatternValue(_evaluator.Evaluate(upper)) is { } high:
				var last = syntax.IsInclusive ? high : high - 1;
				return (null, low <= last ? [(low, last)] : []);
			
			case ResolvedBinaryOpExpressionNode { Operation: NativeImpl } binary
				when _evaluator.Evaluate(binary.Right) is { } constant && GetPatternValue(constant) is { } value:
				ImmutableArray<(BigInteger, BigInteger)> spans = syntax.Operator?.Type switch
				{
					null => [(value, value)],
					TokenType.OpGreater => [(value + 1, max)],
					TokenType.OpGreaterEqual => [(value, max)],
					TokenType.OpLess => [(min, value - 1)],
					TokenType.OpLessEqual => [(min, value)],
					_ => [(min, value - 1), (value + 1, max)]
				};
				
				return (syntax.Operator is null ? constant : null,
					[..spans.Where(static span => span.Item1 <= span.Item2)]);
			
			default:
				return (null, []);
		}
	}
	
	private (BigInteger Min, BigInteger Max)? FindLimits(TypeSymbol type) => type switch
	{
		IntegerStorageType integer => _evaluator.GetLimits(integer),
		_ when type == NativeSymbols.Bool => (BigInteger.Zero, BigInteger.One),
		_ => null
	};
	
	private static BigInteger? GetPatternValue(Constant? constant) => constant switch
	{
		IntegerConstant integer => integer.Value,
		BoolConstant flag => flag.Value ? BigInteger.One : BigInteger.Zero,
		_ => null
	};
	
	private ResolvedPattern? ResolveRecordPattern(PatternNode syntax, TypeSymbol type, bool isMut, bool ownsValue)
	{
		var context = CurrentResolutionContext;
		var typeNode = CreatePatternTypeNode(syntax);
		var symbol = context.ResolveTypeName(typeNode, true);
		if (TypeOverloads.FindFamily(symbol) is { } family)
			symbol = family.FirstOrDefault(member => member == (type as NamedTypeSymbol)?.Definition) ??
			         TypeOverloads.ChooseBare(symbol);
		
		if (symbol is null)
		{
			context.ResolveType(typeNode);
			return null;
		}
		
		if (symbol != type && symbol != (type as NamedTypeSymbol)?.Definition)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, typeNode.SourceLocation, $"Expected '{type.Name}'"));
			return null;
		}
		
		return ResolveFields(syntax, type, isMut, ownsValue);
	}
	
	private static ITypeNode CreatePatternTypeNode(PatternNode pattern) => pattern.TypePath.IsEmpty
		? new IdentifierTypeNode(pattern.CaseName)
		: new QualifiedTypeNode(ResolutionContext.GetSpan([..pattern.TypePath, pattern.CaseName]),
			[..pattern.TypePath, pattern.CaseName]);
	
	private ResolvedPattern? ResolveFields(PatternNode syntax, TypeSymbol type, bool isMut, bool ownsValue)
	{
		if (type is not RecordSymbol)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, CreatePatternTypeNode(syntax).SourceLocation,
				$"Cannot destructure '{type.Name}' values"));
			
			return null;
		}
		
		var fields = new List<FieldSymbol>();
		var bindings = new List<LocalVariableSymbol?>();
		var elements = new List<ResolvedPattern?>();
		var failed = false;
		foreach (var element in syntax.Elements)
		{
			if (ResolveField(element, type) is not { } field)
			{
				failed = true;
				continue;
			}
			
			if (element is { Kind: PatternKind.Binding, Mode: null, CaseName.IsDiscard: true, Field: { } named })
			{
				var location = new SourceLocation(named.SourceLocation.Source,
					named.SourceLocation.Range.Join(element.SourceLocation.Range));
				
				Diagnostics.Add(new(DiagnosticSeverity.Hint, location, $"Redundant '{location.GetText()}'")
				{
					Lint = Lints.Redundant
				});
			}
			
			var fieldType = GetMemberType(field);
			if (!ResolveSlot(element, fieldType, isMut, false,
				    ownsValue && type is not RecordSymbol { HasDestructor: true }, out var binding, out var nested))
			{
				failed = true;
				continue;
			}
			
			if (ownsValue && binding is { IsAlias: false } && _typePool.NeedsDrop(fieldType) &&
			    type is RecordSymbol { HasDestructor: true })
				Diagnostics.Add(new(DiagnosticSeverity.Error, binding.Identifier.SourceLocation,
					"Cannot move fields out of values with destructors"));
			
			fields.Add(field);
			bindings.Add(binding);
			elements.Add(nested);
		}
		
		var names = syntax.Elements.Select(GetFieldName).OfType<Token>().ToList();
		foreach (var sameField in names.GroupBy(static name => name.Text).Where(static g => g.Count() > 1))
		{
			failed = true;
			foreach (var name in sameField)
				Diagnostics.Add(new(DiagnosticSeverity.Error, name.SourceLocation,
					$"'{name.Text}' is named more than once"));
		}
		
		if (failed)
			return null;
		
		var resolved = new ResolvedPattern(null, bindings)
			{ Record = type, Fields = [..fields], Elements = [..elements], Syntax = syntax };
		
		ReportRepeatedBindings(resolved.AllBindings);
		return resolved;
	}
	
	private FieldSymbol? ResolveField(PatternNode element, TypeSymbol type)
	{
		if (GetFieldName(element) is not { IsDiscard: false } name)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, element.SourceLocation, "Expected a field name"));
			return null;
		}
		
		if (_typePool.ResolveMember(type, name.Text) is not FieldSymbol field)
		{
			Diagnostics.Add(DescribeAbsentMember(type, name.Text).At(name.SourceLocation));
			return null;
		}
		
		if (CanAccess(type, field.Visibility))
			return field;
		
		Diagnostics.Add(DiagnosticReporter.ReportHidden(name.SourceLocation, name.Text, field.Visibility, true));
		return null;
	}
	
	private ResolvedPattern? ResolveTypePattern(PatternNode pattern, DynType dyn, bool isMut, PatternNode? trailing)
	{
		if (pattern.HasParentheses && !pattern.IsDestructuring)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, pattern.SourceLocation, "Expected a type"));
			return null;
		}
		
		var context = CurrentResolutionContext;
		var typeNode = pattern.Type ?? (pattern.TypePath.IsEmpty
			? new IdentifierTypeNode(pattern.CaseName)
			: new QualifiedTypeNode(pattern.SourceLocation, [..pattern.TypePath, pattern.CaseName]));
		
		var type = context.ResolveType(typeNode);
		if (IsInvalid(type))
			return null;
		
		if (!_typePool.Conforms(type, dyn))
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, typeNode.SourceLocation,
				$"'{type.Name}' doesn't implement '{dyn.TraitName}'"));
			
			return null;
		}
		
		if (trailing?.Mode is { Type: not TokenType.OpAt } mode)
			Diagnostics.Add(
				new(DiagnosticSeverity.Error, mode.SourceLocation, $"Cannot use '{mode.Text}' after a type"));
		
		if (trailing?.CaseName is { } named)
			RejectBuiltInName(named);
		
		var binding = trailing?.CaseName is { IsDiscard: false } token
			? trailing.Mode?.Type == TokenType.OpAt
				? new LocalVariableSymbol(token, _typePool.GetPointerType(type, !isMut), false)
				{
					IsPatternBinding = true,
					IsPointerBinding = true
				}
				: new LocalVariableSymbol(token, _typePool.GetPointerType(type), false)
				{
					IsPatternBinding = true,
					IsAlias = true
				}
			: null;
		
		if (!pattern.IsDestructuring)
			return new ResolvedPattern(null, []) { TestedType = type, TypeBinding = binding };
		
		return ResolveFields(pattern, type, isMut, false) is { } fields
			? new ResolvedPattern(null, fields.Bindings)
			{
				TestedType = type,
				TypeBinding = binding,
				Record = type,
				Fields = fields.Fields,
				Elements = fields.Elements,
				Syntax = pattern
			}
			: null;
	}
	
	private LocalVariableSymbol? CreateBinding(Token token, Token? mode, TypeSymbol type, bool isMut, bool ownsValue)
	{
		if (token.IsDiscard)
		{
			if (mode is { } discarded)
				Diagnostics.Add(DiagnosticFix.Redundant(discarded.SourceLocation));
			
			return null;
		}
		
		RejectBuiltInName(token);
		if (mode?.Type == TokenType.OpAt)
		{
			return new LocalVariableSymbol(token,
				type is InvalidType ? type : _typePool.GetPointerType(type, !isMut), false)
			{
				IsPatternBinding = true,
				IsPointerBinding = true
			};
		}
		
		if (!ownsValue && type is not InvalidType && !_typePool.IsCopy(type))
			Diagnostics.Add(new(DiagnosticSeverity.Error, token.SourceLocation, $"Cannot copy '{type.Name}'"));
		
		return new LocalVariableSymbol(token, type, mode?.Type == TokenType.KeywordVar) { IsPatternBinding = true };
	}
	
	private static bool BindsPointers(PatternNode? pattern) => pattern is not null &&
	                                                           (pattern.Mode?.Type == TokenType.OpAt ||
	                                                            BindsPointers(pattern.Binding) ||
	                                                            pattern.Elements.Any(BindsPointers));
	
	private bool IsEnumName(ImmutableArray<Token> typePath, EnumSymbol enumType)
	{
		var context = CurrentResolutionContext;
		var symbol = typePath is [var name]
			? context.ResolveAll(name.Text)
			: context.ResolveQualifiedName(typePath, true);
		
		if (TypeOverloads.FindFamily(symbol) is { } family)
			symbol = family.FirstOrDefault(member => member == enumType.Definition) ?? TypeOverloads.ChooseBare(symbol);
		
		switch (symbol)
		{
			case not null when symbol == enumType || symbol == enumType.Definition:
				return true;
			
			case null when typePath is [var typeName]:
				var typeNames = context.GetAllSymbols()
					.OfType<TypeSymbol>()
					.Select(static t => t.Name)
					.ToOrderedSet();
				
				Diagnostics.Add(context.ReportHidden(typeName.Text, typeName.SourceLocation) ??
				                context.WithImportFixes(DiagnosticReporter.ReportUndefinedType(typeName.SourceLocation,
						                typeName.Text, typeNames), typeName.Text,
					                static symbol => symbol is NamedTypeSymbol));
				
				return false;
			
			case null:
				return false;
			
			default:
				Diagnostics.Add(new(DiagnosticSeverity.Error, ResolutionContext.GetSpan(typePath),
					$"Expected a case of '{enumType.Name}'"));
				
				return false;
		}
	}
	
	private void ReportRepeatedBindings(IEnumerable<LocalVariableSymbol> bindings)
	{
		foreach (var sameName in bindings.GroupBy(static b => b.Name).Where(static g => g.Count() > 1))
		{
			foreach (var binding in sameName)
			{
				if (!_repeatedBindings.Add(binding))
					continue;
				
				Journal(() => _repeatedBindings.Remove(binding));
				Diagnostics.Add(new(DiagnosticSeverity.Error, binding.Identifier.SourceLocation,
					$"'{binding.Name}' is bound more than once"));
			}
		}
	}
	
	private IEnumerable<LocalVariableSymbol> GetTrueBindings(IResolvedExpressionNode condition) =>
		condition switch
		{
			ResolvedIsExpressionNode node => node.Pattern.AllBindings,
			ResolvedInvalidExpressionNode node => node.Bindings,
			ResolvedBinaryOpExpressionNode { Operation: NativeImpl { Op: TokenType.OpAmpersandAmpersand } } node =>
				GetTrueBindings(node.Left).Concat(GetTrueBindings(node.Right)),
			_ => []
		};
	
	private void ReportWholeBody(IStatementNode body)
	{
		if (body is VarStatementNode declaration)
			Diagnostics.Add(new(DiagnosticSeverity.Error, declaration.SourceLocation,
				"Cannot use declarations as whole bodies"));
		else if (body is DeferStatementNode deferred)
			Diagnostics.Add(new(DiagnosticSeverity.Error, deferred.SourceLocation,
				"Cannot use 'defer' as whole bodies"));
	}
	
	private IResolvedStatementNode VisitInScope(IStatementNode node, IEnumerable<LocalVariableSymbol?> bindings)
	{
		_resolutionContexts.Push(CurrentResolutionContext with { LocalScope = CurrentScope.With(bindings) });
		var result = VisitNode(node);
		_resolutionContexts.Pop();
		return result;
	}
	
	private IResolvedExpressionNode VisitInScope(IExpressionNode node, IEnumerable<LocalVariableSymbol?> bindings,
		Expectation expectation = default)
	{
		_resolutionContexts.Push(CurrentResolutionContext with { LocalScope = CurrentScope.With(bindings) });
		var result = VisitExpected(node, expectation);
		_resolutionContexts.Pop();
		return result;
	}
}