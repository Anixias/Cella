using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

internal sealed class ConstraintLists(TypePool typePool, DiagnosticList diagnostics)
{
	public static readonly TokenType[] CopyingConstraints =
	[
		TokenType.KeywordCopy, TokenType.KeywordAtomic, TokenType.KeywordExt, TokenType.KeywordNull,
		TokenType.KeywordEnum
	];
	
	public TypeSymbol? ResolveEnumTag(ITypeNode node, ResolutionContext context)
	{
		switch (context.ResolveType(node))
		{
			case var tag when tag is IntegerType or TypeParameterSymbol { IsValue: false, IsTrait: false }:
				return tag;
			
			case InvalidType:
				return null;
			
			case var other:
				diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation,
					$"'{other.Name}' isn't an integer type"));
				
				return null;
		}
	}
	
	public void ReportRepeatedTraits(ImmutableArray<ITypeNode> nodes, IReadOnlyList<TypeSymbol?> traits)
	{
		for (var i = 0; i < nodes.Length; i++)
		{
			if (traits[i] is { } trait && traits.Where((other, j) => j != i && other == trait).Any())
				diagnostics.Add(new(DiagnosticSeverity.Error, nodes[i].SourceLocation,
					$"'{trait.Name}' is required more than once"));
		}
	}
	
	public FunctionInfo CollectConstructorBound(ConstructorConstraintNode node, TypeParameterSymbol parameter,
		ResolutionContext context)
	{
		var types = new List<TypeSymbol> { typePool.GetPointerType(parameter) };
		var parameters = new List<ParameterSymbol>
		{
			new("self", node.SourceLocation) { Mode = ParameterMode.Mut, IsReceiver = true }
		};
		
		for (var i = 0; i < node.Types.Length; i++)
		{
			var typeNode = node.Types[i];
			var type = RejectValueDyn(typeNode, context.ResolveType(typeNode));
			types.Add(type);
			parameters.Add(new($"${i + 1}", typeNode.SourceLocation) { IsNamed = false });
		}
		
		var symbol = new FunctionSymbol($"{parameter.Name}.new", node, Visibility.Public, null, parameters,
			FunctionKind.Constructor)
		{
			TypeParameters =
			[
				parameter,
				..types.SelectMany(TypePool.FindTypeParameters).Where(found => found != parameter).ToOrderedSet()
			]
		};
		
		var signature = new FunctionSignature(types, NativeSymbols.Void, false, [ParameterMode.Mut]);
		return new FunctionInfo(null, symbol, signature, null, null, context.File);
	}
	
	public void ReportRepeatedConstructors(ImmutableArray<ConstructorConstraintNode> nodes,
		IReadOnlyList<FunctionInfo> constructors)
	{
		for (var i = 0; i < nodes.Length; i++)
		{
			var signature = constructors[i].Signature;
			if (constructors.Where((other, j) =>
				    j != i && SignatureCollector.HasSameParameters(other.Signature, signature)).Any())
				diagnostics.Add(new(DiagnosticSeverity.Error, nodes[i].SourceLocation,
					$"'{TypePool.DescribeConstructorConstraint(TypePool.DescribeParameters(signature))}' is required more than once"));
		}
	}
	
	public void ReportConflicts(TypeParameterNode node)
	{
		var keywords = node.Keywords;
		if (keywords.FirstOrDefault(static keyword => keyword.Type is TokenType.KeywordTrait or TokenType.KeywordMod)
			    is { Text: { Length: > 0 } kind } &&
		    keywords.Length + node.Traits.Length + node.Constructors.Length > 1)
		{
			foreach (var location in keywords.Select(static k => k.SourceLocation)
				         .Concat(node.Traits.Select(static trait => trait.SourceLocation))
				         .Concat(node.Constructors.Select(static constructor => constructor.SourceLocation)))
				diagnostics.Add(new(DiagnosticSeverity.Error, location,
					$"Cannot combine '{kind}' with other constraints"));
			
			return;
		}
		
		ReportKeywordConflicts(keywords);
	}
	
	public void ReportKeywordConflicts(ImmutableArray<Token> keywords)
	{
		foreach (var repeated in keywords.GroupBy(static keyword => keyword.Type)
			         .Where(static group => group.Count() > 1))
		{
			foreach (var keyword in repeated)
				diagnostics.Add(new(DiagnosticSeverity.Error, keyword.SourceLocation,
					$"'{keyword.Text}' is required more than once"));
		}
		
		if (keywords.All(static keyword => keyword.Type != TokenType.KeywordDrop))
			return;
		
		foreach (var copying in keywords.Where(static k => CopyingConstraints.Contains(k.Type)))
		{
			var message = $"Cannot combine '{copying.Text}' and 'drop'";
			foreach (var keyword in keywords.Where(k => k == copying || k.Type == TokenType.KeywordDrop))
				diagnostics.Add(new(DiagnosticSeverity.Error, keyword.SourceLocation, message));
		}
	}
	
	public TypeSymbol RejectValueDyn(ITypeNode node, TypeSymbol type, ParameterMode mode = ParameterMode.Value)
	{
		if (type is DynType && mode != ParameterMode.Value || TypePool.FindValueDyn(type) is not { } dyn)
			return type;
		
		diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, $"Cannot use '{dyn.Name}' by value"));
		return NativeSymbols.Invalid;
	}
}