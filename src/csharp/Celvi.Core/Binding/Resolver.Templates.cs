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
		foreach (var (template, item, _) in choices)
		{
			if (template.Binding is not { } binding ||
			    FindTemplateItems(template, context with { Template = TemplateScope.Of(names) }) is not var
				    (loop, items) || item >= items.Count)
				continue;
			
			names = new(names) { [binding.Text] = BindTemplateItem(loop, items[item], binding) };
		}
		
		return names;
	}
	
	public static bool HasTemplates(IDeclarationNode owner) => owner switch
	{
		FileNode file => file.WrittenDeclarations.Any(static declaration => declaration is TemplateNode),
		RecordNode record => record.WrittenMembers.Any(static member => member is TemplateNode),
		EnumNode enumNode => enumNode.WrittenMembers.Any(static member => member is TemplateNode),
		TraitNode trait => trait.WrittenMembers.Any(static member => member is TemplateNode) ||
		                   !trait.RequirementTemplates.IsEmpty,
		ImplNode impl => impl.WrittenMembers.Any(static member => member is TemplateNode),
		_ => false
	};
	
	public static void ResetTemplates(IDeclarationNode owner)
	{
		switch (owner)
		{
			case FileNode file:
				file.Declarations = [..file.WrittenDeclarations.Where(static node => node is not TemplateNode)];
				break;
			
			case RecordNode record:
				record.Members = [..record.WrittenMembers.Where(static member => member is not TemplateNode)];
				break;
			
			case EnumNode enumNode:
				enumNode.Members = [..enumNode.WrittenMembers.Where(static member => member is not TemplateNode)];
				enumNode.Cases = enumNode.WrittenCases;
				break;
			
			case TraitNode trait:
				trait.Members = [..trait.WrittenMembers.Where(static member => member is not TemplateNode)];
				trait.Requirements.Traits = trait.Requirements.WrittenTraits;
				break;
			
			case ImplNode impl:
				impl.Members = [..impl.WrittenMembers.Where(static member => member is not TemplateNode)];
				break;
		}
	}
	
	public void ExpandTemplates(IDeclarationNode owner, ResolutionContext context)
	{
		var previous = Diagnostics.Redirect(Templates.Diagnostics);
		try
		{
			ExpandOwner(owner, context with { Diagnostics = Diagnostics }, new Dictionary<string, Symbol>(), []);
		}
		finally
		{
			Diagnostics.Redirect(previous);
		}
	}
	
	private void ExpandOwner(IDeclarationNode owner, ResolutionContext context,
		IReadOnlyDictionary<string, Symbol> names, ImmutableArray<TemplateChoice> outer)
	{
		switch (owner)
		{
			case FileNode file:
				file.Declarations = ExpandList(file.WrittenDeclarations, context, names, outer,
					new([], [], null, false) { AtTopLevel = true });
				
				break;
			
			case RecordNode record:
				record.Members = ExpandList(record.WrittenMembers, context, names, outer, new([], [], null, false));
				break;
			
			case EnumNode enumNode:
				var output = new TemplateOutput([], [..enumNode.WrittenCases], enumNode.MatchedType, true);
				enumNode.Members = ExpandList(enumNode.WrittenMembers, context, names, outer, output);
				enumNode.Cases = [..output.Cases];
				break;
			
			case TraitNode trait:
				trait.Members = ExpandList(trait.WrittenMembers, context, names, outer, new([], [], null, false));
				var requirements = new TemplateOutput([], [], null, false) { InRequirements = true };
				foreach (var template in trait.RequirementTemplates)
					Expand(template, context, names, outer, requirements);
				
				trait.Requirements.Traits = [..trait.Requirements.WrittenTraits, ..requirements.Traits];
				break;
			
			case ImplNode impl:
				var implContext = context.ContainingType is null
					? context with { ContainingType = context.ResolveType(impl.Target) }
					: context;
				
				impl.Members = ExpandList(impl.WrittenMembers, implContext, names, outer, new([], [], null, false));
				break;
		}
	}
	
	private ImmutableArray<IDeclarationNode> ExpandList(ImmutableArray<IDeclarationNode> written,
		ResolutionContext context, IReadOnlyDictionary<string, Symbol> names, ImmutableArray<TemplateChoice> outer,
		TemplateOutput output)
	{
		foreach (var member in written)
		{
			if (member is TemplateNode template)
				Expand(template, context, names, outer, output);
			else
				output.Members.Add(member);
		}
		
		return [..output.Members];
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
		public bool AtTopLevel { get; init; }
		public List<ITypeNode> Traits { get; } = [];
	}
	
	private void Expand(TemplateNode template, ResolutionContext context, IReadOnlyDictionary<string, Symbol> names,
		ImmutableArray<TemplateChoice> outer, TemplateOutput output)
	{
		if (template.Binding is not { } binding)
		{
			if (template.Condition is { } condition &&
			    EvaluateConstant(condition, context, NativeSymbols.Bool) is BoolConstant { Value: true })
				ExpandCopy(template, context, names, outer.Add(new(template, -1, null)), output);
			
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
				outer.Add(new(template, k, items[k].Name)), output);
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
		var copy = ParseCopy(parser, template, output);
		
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
				if (output.AtTopLevel && HasTemplates(member))
					ExpandOwner(member, context, names, choices);
			}
		}
		
		foreach (var enumCase in copy.Cases)
		{
			output.Cases.Add(enumCase);
			Templates.Choices[enumCase] = choices;
		}
	}
	
	private static TemplateNode? ParseCopy(FileParser parser, TemplateNode template, TemplateOutput output)
	{
		if (output.InRequirements)
			return parser.ParseRequirementTemplateAt(template.Start);
		
		return output.AtTopLevel
			? parser.ParseTopLevelTemplateAt(template.Start)
			: parser.ParseTemplateAt(template.Start, output.MatchedType, output.InEnum);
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