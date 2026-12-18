using System.Collections.Immutable;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class SignatureCollector
{
	private readonly List<object> _attributeOrder = [];
	
	private readonly Dictionary<object, (IDeclarationNode Owner, ImmutableArray<AttributeNode> Attributes,
		ResolutionContext Context)> _pendingAttributes = [];
	
	private readonly HashSet<object> _evaluatingAttributes = [];
	
	private void AddAttributeOwner(object node, IDeclarationNode owner, ImmutableArray<AttributeNode> attributes,
		ResolutionContext context)
	{
		_attributeOrder.Add(node);
		_pendingAttributes[node] = (owner, attributes, context);
	}
	
	private void AddMemberAttributes(IEnumerable<IDeclarationNode> members)
	{
		foreach (var member in members)
		{
			if (!_symbolTable.DeclarationSymbols.TryGetValue(member, out var symbol) ||
			    !_declarations.TryGetValue(symbol, out var declaration))
				continue;
			
			var attributes = member switch
			{
				FunctionNode function => function.Attributes,
				PropertyNode property => property.Attributes,
				GlobalNode { IsConstant: true } constant => constant.Attributes,
				_ => []
			};
			
			if (!attributes.IsEmpty)
				AddAttributeOwner(member, member, attributes, declaration.Context);
			
			if (member is not FunctionNode owner)
				continue;
			
			foreach (var parameter in owner.Parameters.Where(static parameter => !parameter.Attributes.IsEmpty))
				AddAttributeOwner(parameter, owner, parameter.Attributes, declaration.Context);
		}
	}
	
	private void ReportUnreadAttributes()
	{
		var registered = _attributeOrder.ToHashSet(ReferenceEqualityComparer.Instance);
		foreach (var (_, declaration) in _declarations)
		{
			var node = declaration.Node;
			var attributes = node switch
			{
				FunctionNode written => written.Attributes,
				PropertyNode property => property.Attributes,
				GlobalNode constant => constant.Attributes,
				_ => []
			};
			
			if (!attributes.IsEmpty && !registered.Contains(node))
				Diagnostics.Add(new(DiagnosticSeverity.Error, attributes[0].Hash.SourceLocation,
					"Cannot give attributes to members of traits and 'impl' blocks"));
			
			if (node is not IFunctionNode function)
				continue;
			
			foreach (var parameter in function.Parameters.Where(parameter =>
				         !parameter.Attributes.IsEmpty && !registered.Contains(parameter)))
				Diagnostics.Add(new(DiagnosticSeverity.Error, parameter.Attributes[0].Hash.SourceLocation,
					"Cannot give attributes to these parameters"));
		}
	}
	
	private void EvaluateAttributes()
	{
		foreach (var node in _attributeOrder)
			EvaluateAttributes(node);
	}
	
	private void EvaluateAttributes(object node)
	{
		if (_pendingAttributes.ContainsKey(node))
			Evaluator.Isolate(() => EvaluatePendingAttributes(node));
	}
	
	private void EvaluatePendingAttributes(object node)
	{
		if (!_pendingAttributes.TryGetValue(node, out var pending))
			return;
		
		var (owner, written, context) = pending;
		using var frame = Own(owner);
		if (!_evaluatingAttributes.Add(node))
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, written[0].Value.SourceLocation,
				"Attributes cannot depend on themselves"));
			
			_pendingAttributes.Remove(node);
			_typePool.SetAttributes(node, []);
			return;
		}
		
		var attributes = new List<AttributeValue>();
		foreach (var attribute in written)
		{
			if (EvaluateAttribute(attribute, context) is { } evaluated)
				attributes.Add(evaluated);
		}
		
		_evaluatingAttributes.Remove(node);
		if (!_pendingAttributes.Remove(node))
			return;
		
		foreach (var group in attributes.GroupBy(static attribute => attribute.Type)
			         .Where(static g => g.Count() > 1))
		{
			foreach (var repeated in group)
				Diagnostics.Add(new(DiagnosticSeverity.Error, repeated.Location,
					$"'{repeated.Type.Name}' is given more than once"));
		}
		
		_typePool.SetAttributes(node, [..attributes]);
	}
	
	private AttributeValue? EvaluateAttribute(AttributeNode attribute, ResolutionContext context)
	{
		var value = attribute.Value;
		if (value is CallExpressionNode { Arguments.IsEmpty: true, CloseParen: { } close } call &&
		    context.TryResolveExpressionAsType(call.Target) is not null)
		{
			var (source, range) = call.OpenParen.SourceLocation;
			var parentheses = new SourceLocation(source, range.Join(close.SourceLocation.Range));
			Diagnostics.Add(new(DiagnosticSeverity.Hint, parentheses, "Redundant '()'")
			{
				Lint = Lints.Redundant,
				Fixes = [DiagnosticFix.RemoveExactly("Remove redundant '()'", parentheses)]
			});
		}
		else if (context.TryResolveExpressionAsType(value) is not null)
			value = new CallExpressionNode(value, [], value.SourceLocation)
			{
				OpenParen = new Token(TokenType.OpOpenParen, value.SourceLocation, "(")
			};
		
		var errors = Diagnostics.ErrorCount;
		if (EvaluateConstant(value, context, null) is not { } constant || constant is InvalidConstant)
		{
			if (Diagnostics.ErrorCount == errors)
				Diagnostics.Add(new(DiagnosticSeverity.Error, attribute.Value.SourceLocation,
					"Attributes must be constants"));
			
			return null;
		}
		
		if (DescribeInvalidAttribute(constant.Type) is { } message)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, attribute.Value.SourceLocation, message));
			return null;
		}
		
		return new(constant.Type, constant, attribute.Value.SourceLocation);
	}
	
	private static string? DescribeInvalidAttribute(TypeSymbol type) => type switch
	{
		RecordSymbol { IsUnion: true } => "Cannot use unions as attributes",
		NamedTypeSymbol { IsOwn: true } => "Cannot use 'own' types as attributes",
		RecordSymbol or EnumSymbol => null,
		_ => $"Cannot use '{type.Name}' as an attribute"
	};
}