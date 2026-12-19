using System.Collections.Immutable;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private readonly Dictionary<object, TemplateScope> _templateScopes = new(ReferenceEqualityComparer.Instance);
	
	public TemplateTable Templates { get; init; } = new();
	
	public ResolutionContext WithTemplate(ResolutionContext context, object member)
	{
		if (!Templates.Choices.TryGetValue(member, out var choices))
			return context;
		
		if (!_templateScopes.TryGetValue(member, out var scope))
			_templateScopes[member] = scope = new(() => BindChoices(context, choices));
		
		return context with { Template = scope };
	}
	
	private Dictionary<string, Symbol> BindChoices(ResolutionContext context, ImmutableArray<TemplateChoice> choices)
	{
		var names = new Dictionary<string, Symbol>();
		foreach (var (template, item) in choices)
		{
			if (template.Binding is not { } binding ||
			    FindTemplateItems(template, context with { Template = TemplateScope.Of(names) }) is not var
				    (loop, items) || item >= items.Count)
				continue;
			
			names = new(names) { [binding.Text] = BindTemplateItem(loop, items[item], binding) };
		}
		
		return names;
	}
	
	public (ImmutableArray<IDeclarationNode> Members, ImmutableArray<EnumCaseNode> Cases) ExpandTemplates(
		ImmutableArray<IDeclarationNode> written, ImmutableArray<EnumCaseNode> writtenCases, ITypeNode? matchedType,
		bool inEnum, ResolutionContext context)
	{
		var members = new List<IDeclarationNode>();
		var cases = new List<EnumCaseNode>(writtenCases);
		var previous = Diagnostics.Redirect(Templates.Diagnostics);
		try
		{
			var output = new TemplateOutput(members, cases, matchedType, inEnum);
			var reporting = context with { Diagnostics = Diagnostics };
			foreach (var member in written)
			{
				if (member is TemplateNode template)
					Expand(template, reporting, new Dictionary<string, Symbol>(), [], output);
				else
					members.Add(member);
			}
		}
		finally
		{
			Diagnostics.Redirect(previous);
		}
		
		return ([..members], [..cases]);
	}
	
	public ImmutableArray<ITypeNode> ExpandRequirements(ImmutableArray<TemplateNode> templates,
		ResolutionContext context)
	{
		var output = new TemplateOutput([], [], null, false) { InRequirements = true };
		var previous = Diagnostics.Redirect(Templates.Diagnostics);
		try
		{
			var reporting = context with { Diagnostics = Diagnostics };
			foreach (var template in templates)
				Expand(template, reporting, new Dictionary<string, Symbol>(), [], output);
		}
		finally
		{
			Diagnostics.Redirect(previous);
		}
		
		return [..output.Traits];
	}
	
	private sealed record TemplateOutput
	(
		List<IDeclarationNode> Members,
		List<EnumCaseNode> Cases,
		ITypeNode? MatchedType,
		bool InEnum
	)
	{
		public bool InRequirements { get; init; }
		public List<ITypeNode> Traits { get; } = [];
	}
	
	private void Expand(TemplateNode template, ResolutionContext context, IReadOnlyDictionary<string, Symbol> names,
		ImmutableArray<TemplateChoice> outer, TemplateOutput output)
	{
		if (template.Binding is not { } binding)
		{
			if (template.Condition is { } condition &&
			    EvaluateConstant(condition, context, NativeSymbols.Bool) is BoolConstant { Value: true })
				ExpandCopy(template, context, names, outer.Add(new(template, -1)), output);
			
			return;
		}
		
		if (FindTemplateItems(template, context) is not var (loop, items))
			return;
		
		for (var k = 0; k < items.Count; k++)
		{
			var bound = new Dictionary<string, Symbol>(names)
			{
				[binding.Text] = BindTemplateItem(loop, items[k], binding)
			};
			
			ExpandCopy(template, context with { Template = TemplateScope.Of(bound) }, bound,
				outer.Add(new(template, k)), output);
		}
	}
	
	private void ExpandCopy(TemplateNode template, ResolutionContext context,
		IReadOnlyDictionary<string, Symbol> names, ImmutableArray<TemplateChoice> choices, TemplateOutput output)
	{
		var tokens = template.SourceTokens.ToBuilder();
		foreach (var index in template.NameIndexes)
		{
			if (ComputeName(tokens[index], context) is not { } name)
				return;
			
			tokens[index] = new(TokenType.Identifier, tokens[index].SourceLocation, name);
		}
		
		var parser = new FileParser(tokens.ToImmutable(), template.FileName, template.FullPath, template.Flags);
		var copy = output.InRequirements
			? parser.ParseRequirementTemplateAt(template.Start)
			: parser.ParseTemplateAt(template.Start, output.MatchedType, output.InEnum);
		
		if (copy is null)
			return;
		
		foreach (var trait in copy.Traits)
		{
			output.Traits.Add(trait);
			Templates.Choices[trait] = choices;
		}
		
		foreach (var member in copy.Members)
		{
			if (member is TemplateNode nested)
				Expand(nested, context, names, choices, output);
			else
			{
				output.Members.Add(member);
				Templates.Choices[member] = choices;
			}
		}
		
		foreach (var enumCase in copy.Cases)
		{
			output.Cases.Add(enumCase);
			Templates.Choices[enumCase] = choices;
		}
	}
	
	private string? ComputeName(Token token, ResolutionContext context)
	{
		var index = 0;
		var expression = new ExpressionParser([token, new(TokenType.EndOfFile, token.SourceLocation)]).Parse(ref index);
		if (EvaluateConstant(expression, context, NativeSymbols.Str) is not StringConstant name)
			return null;
		
		var scanned = new Scanner(new StringSource(name.Text, "")).ScanToken(0);
		if (scanned.Token.Type == TokenType.Identifier && scanned.Token.Text == name.Text && !scanned.Token.IsDiscard)
			return name.Text;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, token.SourceLocation, $"'{name.Text}' is not a valid name"));
		return null;
	}
	
	private void ResolveTemplateHeaders(ImmutableArray<IDeclarationNode> written)
	{
		var previous = Diagnostics.Redirect([]);
		try
		{
			foreach (var template in written.OfType<TemplateNode>())
				ResolveTemplateHeader(template);
		}
		finally
		{
			Diagnostics.Redirect(previous);
		}
	}
	
	private void ResolveTemplateHeader(TemplateNode template)
	{
		var context = CurrentResolutionContext;
		if (template.Condition is { } condition)
			VisitNode(condition, NativeSymbols.Bool);
		else if (VisitNode(template.Source!, null) is ResolvedTypeOfExpressionNode { Type: MetadataListType list })
		{
			var loop = new MetadataLoop(list, template.Binding!.Value.Text)
			{
				View = ViewFields(list.Described)
			};
			
			if (loop.Kind is MetadataListKind.Types or MetadataListKind.TypeArguments)
			{
				RecordName?.Invoke(template.Binding.Value, loop.ItemType);
				context = context with
				{
					ScopedTypes = [..context.ScopedTypes.IsDefault ? [] : context.ScopedTypes, loop.ItemType]
				};
			}
			else
			{
				_fieldTypeLoops[loop.ItemType] = loop;
				var variable = new LocalVariableSymbol(template.Binding.Value, _typePool.CreateLoopVariableType(loop),
					false) { IsLoopBinding = true };
				
				context = context with { LocalScope = CurrentScope.With(variable) };
			}
		}
		
		_resolutionContexts.Push(context);
		foreach (var nested in template.Members.OfType<TemplateNode>())
			ResolveTemplateHeader(nested);
		
		_resolutionContexts.Pop();
	}
	
	private (MetadataLoop Loop, List<MetadataItem> Items)? FindTemplateItems(TemplateNode template,
		ResolutionContext context)
	{
		_resolutionContexts.Push(context);
		try
		{
			var source = VisitNode(template.Source!, null);
			if (source is not ResolvedTypeOfExpressionNode { Type: MetadataListType list })
			{
				if (!IsInvalid(source))
					Diagnostics.Add(new(DiagnosticSeverity.Error, template.Source!.SourceLocation,
						$"Cannot generate {DescribeGenerated(template)} from type '{source.Type.Name}'"));
				
				return null;
			}
			
			if (list.Kind is not (MetadataListKind.Fields or MetadataListKind.Cases or MetadataListKind.Types
			    or MetadataListKind.TypeArguments))
			{
				Diagnostics.Add(new(DiagnosticSeverity.Error, template.Source!.SourceLocation,
					$"Cannot generate {DescribeGenerated(template)} from {DescribeList(list.Kind)}"));
				
				return null;
			}
			
			var loop = new MetadataLoop(list, template.Binding!.Value.Text) { View = ViewFields(list.Described) };
			return (loop, _typePool.FindItems(loop, list.Described, new Dictionary<MetadataLoop, MetadataItem>()));
		}
		finally
		{
			_resolutionContexts.Pop();
		}
	}
	
	private static string DescribeGenerated(TemplateNode template) =>
		template.IsRequirement ? "requirements" : "declarations";
	
	private Symbol BindTemplateItem(MetadataLoop loop, MetadataItem item, Token binding) =>
		loop.Kind is MetadataListKind.Types or MetadataListKind.TypeArguments
			? item.Type!
			: new LocalVariableSymbol(binding, _typePool.CreateFixedItemType(loop, item), false);
}