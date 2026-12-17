using System.Collections.Immutable;
using System.Text;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	public IResolvedExpressionNode Visit(AccessExpressionNode node)
	{
		if (RejectOverloadedType(node) is { } overloaded)
			return overloaded;
		
		if (FindTraitView(node.Target) is var (trait, view))
			return VisitTraitMember(node, trait, view);
		
		if (ResolveEnumType(node.Target) is { } enumType)
		{
			ProbeMember(node, () => GetStaticCandidates(enumType));
			return DeclaresNonCaseMember(enumType, node.Member.Text)
				? VisitStaticMember(node, RequireTypeArguments(enumType, node.Target))
				: VisitEnumCase(node, enumType, null);
		}
		
		if (CurrentResolutionContext.ResolveModule(node.Target) is { } module)
		{
			ProbeMember(node, () => GetModuleCandidates(module));
			return VisitModuleMember(node, module);
		}
		
		if (CurrentResolutionContext.TryResolveExpressionAsType(node.Target) is { } type)
		{
			ProbeMember(node, () => GetStaticCandidates(type));
			return VisitStaticMember(node, RequireTypeArguments(type, node.Target));
		}
		
		return ResolveAccess(node, VisitNode(node.Target));
	}
	
	private IResolvedExpressionNode VisitModuleMember(AccessExpressionNode node, ModulePathSymbol module)
	{
		var context = CurrentResolutionContext;
		if (context.ResolveMember(module, node.Member.Text) is { } member)
			return ResolveSymbolValue(node, member);
		
		var diagnostic = context.ReportUndefinedMember(node.Member.SourceLocation, module, node.Member.Text);
		return Error(node, diagnostic, CurrentTargetType);
	}
	
	private IResolvedExpressionNode ResolveAccess(AccessExpressionNode node, IResolvedExpressionNode target)
	{
		if (IsInvalid(target))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (target is ResolvedLiteralExpressionNode { Type: UntypedType } or ResolvedInterpolatedStringExpressionNode)
			target = MaterializeAsDefault(target);
		
		if (IsInvalid(target))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (TypePool.IsMetadataType(target.Type))
		{
			var metadataType = target.Type;
			ProbeMember(node, () => GetValueMemberCandidates(metadataType));
			return ResolveMetadataMember(node, target);
		}
		
		target = AsPlace(target);
		var valueType = target.Type;
		ProbeMember(node, () => GetValueMemberCandidates(valueType));
		target = DereferenceTo(GetMemberOwner(target.Type, node.Member.Text), target, node.Target);
		
		var memberName = node.Member.Text;
		var resolutionContext = CurrentResolutionContext;
		if (GetPropertyMember(target.Type, memberName) is { } property)
			return IsAmbiguousProperty(target.Type, memberName)
				? Error(node, $"Reference to '{memberName}' is ambiguous", CurrentTargetType,
					node.Member.SourceLocation)
				: ResolvePropertyUse(node, node.Member.SourceLocation, property, target.Type, target);
		
		if (resolutionContext.TypePool.ResolveMember(target.Type, memberName) is not { } member)
		{
			var functions = FindFunctions(target.Type, memberName);
			foreach (var function in functions)
				RecordName?.Invoke(node.Member, function.Function);
			
			return Retain(target, Error(node, functions switch
			{
				[] => DescribeMissingMember(target.Type, memberName),
				_ when functions.Any(static function => function.HasReceiver) => "Cannot use methods as values",
				_ => "Cannot use static functions through values"
			}, CurrentTargetType, node.Member.SourceLocation));
		}
		
		if (member is FieldSymbol field && !CanAccess(target.Type, field.Visibility))
			return Error(node, DiagnosticReporter.ReportHidden(node.Member.SourceLocation, memberName, field.Visibility,
				true), CurrentTargetType);
		
		var memberType = GetMemberType(member);
		return new ResolvedAccessExpressionNode(target, member, memberType, node);
	}
	
	public IResolvedExpressionNode Visit(ArrayExpressionNode node)
	{
		var elementType = ExpectedType switch
		{
			ArrayType array => array.ElementType,
			InvalidType invalid => invalid,
			{ } expected => FindConvertedElementType(expected, node.Values.Length),
			null => null
		};
		
		var visited = new IResolvedExpressionNode?[node.Values.Length];
		for (var i = 0; i < node.Values.Length; i++)
		{
			if (elementType is not null || !IsBareCase(node.Values[i]))
				visited[i] = VisitNode(node.Values[i], elementType);
		}
		
		var peers = visited.OfType<IResolvedExpressionNode>().Select(static value => value.Type).ToList();
		var isOpenRow = survey is not null && node.Values is [_, ..] && visited.All(static value => value is null) &&
		                node.Values.All(IsCaseNameSyntax);
		
		MarkCaseRow(node, isOpenRow);
		if (isOpenRow)
			return new ResolvedArrayExpressionNode(_typePool.GetArrayType(CaseNameType.Instance, node.Values.Length),
				[..node.Values.Select(value => CreateCaseName(GetCaseToken(value)!.Value, value))], node);
		
		var values = node.Values
			.Select((expression, i) => visited[i] ?? VisitCaseName(expression, peers) ??
				VisitNode(expression, FindPeer(expression, peers)))
			.ToList();
		
		if (values.Count == 0)
		{
			if (elementType is null && ExpectedType is not InvalidType)
				Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, "Cannot infer the type of '[]'"));
			
			elementType ??= NativeSymbols.Invalid;
		}
		else if (elementType is not null)
		{
			for (var i = 0; i < values.Count; i++)
				values[i] = CoerceToType(values[i], elementType);
		}
		else
		{
			elementType = UnifyTypes(values) ?? UnifyRows(node, values);
			if (elementType is null)
			{
				if (!values.Any(static value => value.Type is InvalidType))
				{
					Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation,
						HoldsDistinctClosures(values.Select(static v => v.Type))
							? "The elements of this array are different lambdas"
							: $"The elements of this array have incompatible types: {JoinTypeNames(values)}"));
				}
				
				elementType = NativeSymbols.Invalid;
			}
			
			for (var i = 0; i < values.Count; i++)
				values[i] = CoerceToType(values[i], elementType);
		}
		
		if (elementType is DynType dyn)
			return Error(node, $"Cannot use '{dyn.Name}' by value", null);
		
		var type = _typePool.GetArrayType(elementType, node.Values.Length);
		return new ResolvedArrayExpressionNode(type, values, node);
	}
	
	private bool IsBareCase(IExpressionNode node) => node switch
	{
		ArrayExpressionNode { Values: [_, ..] values } => values.All(IsBareCase),
		MatchExpressionNode { Arms: [_, ..] arms } => arms.All(IsBareArm),
		_ => IsCaseNameSyntax(node)
	};
	
	private static TypeSymbol? FindPeer(IExpressionNode node, List<TypeSymbol> peers) => node switch
	{
		ArrayExpressionNode { Values.Length: var length } => peers.OfType<ArrayType>()
			.FirstOrDefault(peer => peer.LengthParameter is null && peer.Length == length),
		MatchExpressionNode { Arms: [{ Value: { } value }, ..] } => FindPeer(value, peers),
		_ => GetCaseToken(node) is { } name ? peers.FirstOrDefault(peer => HasCase(peer, name.Text)) : null
	};
	
	private TypeSymbol? UnifyRows(ArrayExpressionNode node, List<IResolvedExpressionNode> values)
	{
		if (!node.Values.All(static value => value is ArrayExpressionNode))
			return null;
		
		TypeSymbol? common = values[0].Type;
		for (var i = 1; i < values.Count && common is not null; i++)
			common = FindCommonRowType(common, values[i].Type);
		
		if (common is null)
			return null;
		
		for (var i = 0; i < values.Count; i++)
		{
			if (values[i].Type != common)
				values[i] = VisitNode(node.Values[i], common);
		}
		
		return common;
	}
	
	private TypeSymbol? FindCommonRowType(TypeSymbol a, TypeSymbol b) =>
		a is ArrayType { LengthParameter: null } left && b is ArrayType { LengthParameter: null } right
			? left.Length == right.Length && FindCommonRowType(left.ElementType, right.ElementType) is { } element
				? _typePool.GetArrayType(element, left.Length)
				: null
			: FindCommonType(a, b);
	
	private TypeSymbol? FindConvertedElementType(TypeSymbol target, int length)
	{
		var elementTypes = GetInwardConversions(target)
			.Where(static info => info.Signature.GetMode(0) != ParameterMode.Mut)
			.Where(info => info.Signature.GetDeclaredType(0) is ArrayType source &&
			               (source.LengthParameter is not null || source.Length == length) &&
			               !TypePool.FindTypeParameters(source.ElementType)
				               .Intersect(GetOpenTypeParameters(info))
				               .Any())
			.Select(static info => ((ArrayType)info.Signature.GetDeclaredType(0)).ElementType)
			.Concat(FindConvertibleArrays(target, length).Select(static array => array.ElementType))
			.ToOrderedSet();
		
		return elementTypes is [var only] ? only : null;
	}
	
	public IResolvedExpressionNode Visit(InterpolatedStringExpressionNode node) =>
		new ResolvedInterpolatedStringExpressionNode(node.Values.Select(value => VisitNode(value, null)), node);
	
	private IResolvedExpressionNode FoldInterpolation(ResolvedInterpolatedStringExpressionNode node)
	{
		if (_foldedStrings.TryGetValue(node, out var folded))
			return folded;
		
		if (node.Values.FirstOrDefault(static value => value.Type is NeverType) is { } endless)
			return endless;
		
		var syntax = node.Interpolation;
		var texts = new List<string> { syntax.Segments[0] };
		var isValid = true;
		for (var i = 0; i < node.Values.Length; i++)
		{
			if (FoldString(node.Values[i]) is { } value)
				texts.Add(value);
			else
				isValid = false;
			
			if (syntax.Specs[i].Length > 0)
			{
				Diagnostics.Add(new(DiagnosticSeverity.Error, syntax.SpecLocations[i],
					"Cannot use format specs in constant strings"));
				
				isValid = false;
			}
			
			texts.Add(syntax.Segments[i + 1]);
		}
		
		folded = isValid && JoinStrings(syntax, texts) is { } text
			? new ResolvedLiteralExpressionNode(NativeSymbols.UntypedString, text, syntax)
			{
				Parts = node.Values
			}
			: new ResolvedInvalidExpressionNode(syntax);
		
		_foldedStrings[node] = folded;
		return folded;
	}
	
	private bool HolesConform(ResolvedInterpolatedStringExpressionNode node, FStrType type)
	{
		return node.Values.All(hole => IsInvalid(hole) ||
		                               CanConvertToDyn(
			                               hole.Type is UntypedType ? GetDefaultType(hole) : AsPlace(hole).Type,
			                               type.Value));
	}
	
	private IResolvedExpressionNode CreateTemplate(ResolvedInterpolatedStringExpressionNode node, FStrType type)
	{
		if (_templates.TryGetValue((node, type), out var existing))
			return existing;
		
		var syntax = node.Interpolation;
		var values = new List<IResolvedExpressionNode>(node.Values.Length);
		foreach (var hole in node.Values)
		{
			var value = hole.Type is UntypedType ? MaterializeAsDefault(hole) : hole;
			if (IsInvalid(value))
				continue;
			
			if (ConvertToDyn(AsPlace(value), type.Value) is { } converted)
				values.Add(TakeErasedAddress(converted));
			else
				Diagnostics.Add(new(DiagnosticSeverity.Error, hole.Syntax.SourceLocation,
					$"'{AsPlace(value).Type.Name}' doesn't implement '{type.Value.TraitName}'"));
		}
		
		var texts = new List<string> { syntax.Segments[0] };
		for (var i = 0; i < syntax.Specs.Length; i++)
		{
			texts.Add(syntax.Specs[i]);
			texts.Add(syntax.Segments[i + 1]);
		}
		
		IResolvedExpressionNode template = values.Count == node.Values.Length
			? new ResolvedFStrExpressionNode(type, texts, values, null, syntax)
			: new ResolvedInvalidExpressionNode(syntax, type);
		
		_templates[(node, type)] = template;
		return template;
	}
	
	private ResolvedFStrExpressionNode CreateTextTemplate(IResolvedExpressionNode text, FStrType type) =>
		_evaluator.Evaluate(text) is StringConstant constant
			? new ResolvedFStrExpressionNode(type, [constant.Text], [], null, text.Syntax)
			: new ResolvedFStrExpressionNode(type, [], [], text, text.Syntax);
	
	private string? FoldString(IResolvedExpressionNode value)
	{
		if (value is ResolvedInterpolatedStringExpressionNode interpolation)
			value = FoldInterpolation(interpolation);
		
		if (IsInvalid(value))
			return null;
		
		if (!IsString(value.Type))
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				$"'{value.Type.Name}' is not a string"));
			
			return null;
		}
		
		switch (_evaluator.Evaluate(value))
		{
			case StringConstant constant:
				return constant.Text;
			
			case InvalidConstant:
				return null;
			
			default:
				Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
					$"'{value.Syntax.SourceLocation.GetText()}' isn't a constant"));
				
				return null;
		}
	}
	
	private static bool IsString(TypeSymbol type) => type is StringType or UntypedStringType or InterpolatedStringType;
	
	private IResolvedExpressionNode ConcatenateStrings(IExpressionNode node, Token op, IResolvedExpressionNode left,
		IResolvedExpressionNode right)
	{
		if (left.Type is StringType && right.Type is StringType && left.Type != right.Type)
			return Error(node,
				DiagnosticReporter.ReportBinaryOpMismatch(_operatorRegistry, left, op, right, node.SourceLocation),
				CurrentTargetType);
		
		var leftText = FoldString(left);
		var rightText = FoldString(right);
		if (leftText is null || rightText is null || JoinStrings(node, [leftText, rightText]) is not { } text)
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		return new ResolvedLiteralExpressionNode(NativeSymbols.UntypedString, text, node)
		{
			Parts = [left, right]
		};
	}
	
	private string? JoinStrings(IExpressionNode node, List<string> texts)
	{
		if (texts.Sum(static text => (long)Encoding.UTF8.GetByteCount(text)) <= ConstantEvaluator.MaxBytes)
			return string.Concat(texts);
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, ConstantEvaluator.TooLarge));
		return null;
	}
	
	public IResolvedExpressionNode Visit(UndefExpressionNode node)
	{
		var type = node.Type is null
			? CurrentTargetType ?? UntypedUndefType.Instance
			: CurrentResolutionContext.ResolveType(node.Type);
		
		return new ResolvedUndefExpressionNode(type, node);
	}
	
	public IResolvedExpressionNode Visit(MissingExpressionNode node) =>
		new ResolvedInvalidExpressionNode(node, CurrentTargetType);
	
	public IResolvedExpressionNode Visit(SizeOfExpressionNode node) => ResolveLayout(node, node.Target, false);
	
	public IResolvedExpressionNode Visit(AlignOfExpressionNode node) => ResolveLayout(node, node.Target, true);
	
	private IResolvedExpressionNode ResolveLayout(IExpressionNode node, IExpressionNode targetNode, bool isAlignment)
	{
		TypeSymbol target;
		ImmutableArray<IResolvedExpressionNode> parts = [];
		if (CurrentResolutionContext.TryResolveExpressionAsType(targetNode) is { } type)
			target = RequireTypeArguments(type, targetNode);
		else if (IsOverloadedType(targetNode))
			return Error(node, $"'{targetNode.SourceLocation.GetText()}' needs generic arguments", CurrentTargetType,
				targetNode);
		else
		{
			var value = AsPlace(MaterializeAsDefault(VisitNode(targetNode)));
			parts = [value];
			if (value.Type is DynType)
			{
				var address = TakeImplicitAddress(value);
				return new ResolvedConversionExpressionNode(address,
					new DynLayoutConversion(address.Type, isAlignment), node);
			}
			
			target = value.Type;
		}
		
		if (TypePool.FindValueDyn(target) is { } dyn)
			return Error(node, $"Cannot use '{dyn.Name}' by value", CurrentTargetType);
		
		if (TypePool.ContainsTypeParameters(target))
			return isAlignment
				? new ResolvedAlignOfExpressionNode(target, node) { Parts = parts }
				: new ResolvedSizeOfExpressionNode(target, node) { Parts = parts };
		
		if (target is NeverType)
			return Error(node, $"'{target.Name}' has no {(isAlignment ? "alignment" : "size")}", CurrentTargetType);
		
		if (IsInvalid(target) || _typePool.SizeTable.TryGetSize(target) is not { } size)
			return new ResolvedInvalidExpressionNode(node) { Parts = parts };
		
		var bits = isAlignment ? size.CountAlignmentBits(_pointerBitSize) : size.CountBits(_pointerBitSize);
		return new ResolvedLiteralExpressionNode(NativeSymbols.UIntSize, (bits + 7) / 8, node) { Parts = parts };
	}
	
	public IResolvedExpressionNode Visit(TypeExpressionNode node) =>
		Error(node, "Cannot use types as values", CurrentTargetType);
	
	public IResolvedExpressionNode Visit(NameOfExpressionNode node)
	{
		var named = new List<Symbol>();
		var parts = new List<IResolvedExpressionNode>();
		var defined = IsDefinedName(node.Name, named, parts);
		if (RecordName is { } record && FindNamedToken(node.Name) is { } token)
		{
			foreach (var symbol in named.SelectMany(static symbol =>
				         symbol is AmbiguousSymbol ambiguous ? ambiguous.Candidates : [symbol]))
				record(token, symbol);
		}
		
		if (!defined)
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType) { Parts = [..parts] };
		
		var name = FindNamedToken(node.Name) ?? throw new InvalidOperationException();
		return new ResolvedLiteralExpressionNode(NativeSymbols.UntypedString, name.Text, node) { Parts = [..parts] };
	}
	
	private static Token? FindNamedToken(IExpressionNode name) => name switch
	{
		AccessExpressionNode access => access.Member,
		VarExpressionNode variable => variable.Identifier,
		IndexerExpressionNode indexer => FindNamedToken(indexer.Target),
		_ => null
	};
	
	private static IndexerExpressionNode? FindIndexer(IExpressionNode name) => name switch
	{
		AccessExpressionNode access => FindIndexer(access.Target),
		IndexerExpressionNode indexer => indexer,
		_ => null
	};
	
	private bool IsDefinedName(IExpressionNode name, List<Symbol> named, List<IResolvedExpressionNode> parts)
	{
		var context = CurrentResolutionContext;
		switch (name)
		{
			case VarExpressionNode variable when context.Resolve(variable.Identifier.Text, FindNamedMember) is
				{ } resolved:
				if (resolved is LocalVariableSymbol local)
					MarkUsed(local);
				else
					MarkUsed(resolved);
				
				named.Add(resolved);
				return true;
			
			case VarExpressionNode variable when CurrentScope.ResolveLabel(variable.Identifier.Text) is not null:
				return true;
			
			case VarExpressionNode variable:
				Diagnostics.Add(ReportUndefinedName(variable, variable.Identifier.Text));
				return false;
			
			case IndexerExpressionNode indexer when context.TryResolveExpressionAsType(indexer) is { } type:
				return type is not InvalidType;
			
			case IndexerExpressionNode indexer when ResolveExplicitFunctionValue(indexer) is { } function:
				parts.Add(function);
				return !IsInvalid(function);
			
			case IndexerExpressionNode indexer:
				return RejectIndexer(indexer, parts);
			
			case AccessExpressionNode access when context.ResolveModule(access.Target) is { } module:
				if (context.ResolveMember(module, access.Member.Text) is { } member)
				{
					MarkUsed(member);
					named.Add(member);
					return true;
				}
				
				Diagnostics.Add(context.ReportUndefinedMember(access.Member.SourceLocation, module,
					access.Member.Text));
				
				return false;
			
			case AccessExpressionNode access when context.TryResolveExpressionAsType(access.Target) is { } type:
				if (type is InvalidType)
					return false;
				
				if (type is not EnumSymbol enumType || enumType.GetStaticField(access.Member.Text) is not null ||
				    GetPropertyMember(enumType, access.Member.Text) is not null ||
				    GetMethods(enumType, access.Member.Text).Any())
					return HasMember(type, access.Member, named);
				
				if (FindCase(enumType, access.Member) is not { } enumCase)
					return false;
				
				named.Add(enumCase);
				return true;
			
			case AccessExpressionNode access when TypeOverloads.FindFamily(context.FindNamed(access.Target)) is
				{ } family:
				List<Symbol> found =
				[
					..family.Select(member => member switch
					{
						TypeSymbol type => FindNamedMember(type, access.Member.Text),
						TraitSymbol trait => trait.GetFunctions(access.Member.Text).FirstOrDefault()?.Function,
						_ => null
					}).OfType<Symbol>()
				];
				
				if (found.Count == 0)
				{
					Diagnostics.Add(new(DiagnosticSeverity.Error, access.Member.SourceLocation,
						$"No '{access.Target.SourceLocation.GetText()}' has a member '{access.Member.Text}'"));
					
					return false;
				}
				
				found.ForEach(MarkUsed);
				named.AddRange(found);
				return true;
			
			case AccessExpressionNode access when FindIndexer(access.Target) is { } indexer:
				return RejectIndexer(indexer, parts);
			
			case AccessExpressionNode access:
				var target = AsPlace(VisitNode(access.Target, null));
				parts.Add(target);
				return !IsInvalid(target) &&
				       HasMember(GetMemberOwner(target.Type, access.Member.Text), access.Member, named);
			
			default:
				return false;
		}
	}
	
	private bool RejectIndexer(IndexerExpressionNode indexer, List<IResolvedExpressionNode> parts)
	{
		if (IsDefinedName(indexer.Target, [], parts))
			Diagnostics.Add(new(DiagnosticSeverity.Error, indexer.SourceLocation, "Expected a name"));
		
		return false;
	}
	
	private Symbol? FindNamedMember(TypeSymbol type, string name)
	{
		if (type is EnumSymbol enumType && enumType.Cases.FirstOrDefault(c => c.Name == name) is { } enumCase)
			return enumCase;
		
		if (GetPropertyMember(type, name) is { } property)
			return property;
		
		List<Symbol> functions = [..GetMethods(type, name).Select(static method => method.Function)];
		return functions switch
		{
			[var function] => function,
			[_, ..] => new AmbiguousSymbol(name, functions),
			_ => _typePool.ResolveMember(type, name)
		};
	}
	
	private bool HasMember(TypeSymbol type, Token member, List<Symbol> named)
	{
		if (type.GetStaticField(member.Text) is { } global)
		{
			MarkUsed(global);
			named.Add(global);
			return IsAccessibleMember(type, member, global.Visibility);
		}
		
		if (GetPropertyMember(type, member.Text) is { } property)
		{
			named.Add(property);
			return IsAccessibleMember(type, member, property.Visibility);
		}
		
		if (GetMethods(type, member.Text).Select(static method => method.Function).ToList() is [_, ..] functions)
		{
			functions.ForEach(MarkUsed);
			named.AddRange(functions);
			if (functions.Any(function => CanAccess(type, function)))
				return true;
			
			Diagnostics.Add(ReportHiddenMember(member.SourceLocation, member.Text, functions));
			return false;
		}
		
		var resolved = _typePool.ResolveMember(type, member.Text);
		if (resolved is not null)
			named.Add(resolved);
		
		switch (resolved)
		{
			case FieldSymbol field when !CanAccess(type, field.Visibility):
				Diagnostics.Add(DiagnosticReporter.ReportHidden(member.SourceLocation, member.Text, field.Visibility,
					true));
				
				return false;
			
			case not null:
				return true;
		}
		
		Diagnostics.Add(DescribeAbsentMember(type, member.Text).At(member.SourceLocation));
		return false;
	}
	
	private bool IsAccessibleMember(TypeSymbol type, Token member, Visibility visibility)
	{
		if (CanAccess(type, visibility))
			return true;
		
		Diagnostics.Add(DiagnosticReporter.ReportHidden(member.SourceLocation, member.Text, visibility, true));
		return false;
	}
}