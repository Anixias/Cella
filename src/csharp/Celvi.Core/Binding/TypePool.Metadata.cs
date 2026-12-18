using System.Collections.Immutable;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed partial class TypePool
{
	private readonly Dictionary<TypeSymbol, TypeInfoType> _typeInfoTypes = [];
	private readonly Dictionary<(TypeSymbol, MetadataListKind), MetadataListType> _metadataListTypes = [];
	
	private readonly Dictionary<object, ImmutableArray<AttributeValue>> _attributes =
		new(ReferenceEqualityComparer.Instance);
	
	public TypeInfoType GetTypeInfoType(TypeSymbol described, string? name = null)
	{
		if (_typeInfoTypes.TryGetValue(described, out var existing))
			return existing;
		
		var type = new TypeInfoType(described, name ?? $"typeOf[{described.Name}]");
		_typeInfoTypes[described] = type;
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.TypeName, NativeSymbols.Str);
		RegisterNativeMember(type, "fields", NativeMemberIntrinsic.TypeFields,
			GetMetadataListType(type, MetadataListKind.Fields, "fields"));
		
		RegisterNativeMember(type, "cases", NativeMemberIntrinsic.TypeCases,
			GetMetadataListType(type, MetadataListKind.Cases, "cases"));
		
		RegisterNativeMember(type, "typeArguments", NativeMemberIntrinsic.TypeArguments,
			GetMetadataListType(type, MetadataListKind.TypeArguments, "typeArguments"));
		
		RegisterNativeMember(type, "functions", NativeMemberIntrinsic.TypeFunctions,
			GetMetadataListType(type, MetadataListKind.Functions, "functions"));
		
		RegisterNativeMember(type, "methods", NativeMemberIntrinsic.TypeMethods,
			GetMetadataListType(type, MetadataListKind.Methods, "methods"));
		
		return type;
	}
	
	private MetadataListType GetMetadataListType(TypeInfoType info, MetadataListKind kind, string member)
	{
		if (_metadataListTypes.TryGetValue((info.Described, kind), out var existing))
			return existing;
		
		var type = new MetadataListType(info.Described, kind, $"typeOf[{info.Described.Name}].{member}");
		_metadataListTypes[(info.Described, kind)] = type;
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		return type;
	}
	
	public MetadataListType GetPayloadListType(MetadataLoop caseLoop)
	{
		if (caseLoop.PayloadList is { } existing)
			return existing;
		
		var type = new MetadataListType(caseLoop.Described, MetadataListKind.Payload,
			$"typeOf[{caseLoop.Described.Name}].case.fields")
		{
			CaseLoop = caseLoop
		};
		
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		caseLoop.PayloadList = type;
		return type;
	}
	
	public TypeSymbol CreateLoopVariableType(MetadataLoop loop)
	{
		if (loop.Kind == MetadataListKind.TypeArguments)
			return GetTypeInfoType(loop.ItemType, loop.ItemName);
		
		var type = new LoopItemType(loop);
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.ItemName, NativeSymbols.Str);
		if (loop.Kind is MetadataListKind.Functions or MetadataListKind.Methods)
		{
			RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType, GetTypeInfoType(loop.ItemType));
			if (loop.Kind == MetadataListKind.Functions)
				RegisterNativeMember(type, "value", NativeMemberIntrinsic.FunctionValue, loop.ItemType);
			else
			{
				RegisterNativeMember(type, "of", NativeMemberIntrinsic.MethodOf, loop.ItemType);
				RegisterNativeMember(type, "isMut", NativeMemberIntrinsic.MethodIsMut, NativeSymbols.Bool);
			}
			
			return type;
		}
		
		if (loop.Kind == MetadataListKind.Cases)
		{
			RegisterNativeMember(type, "value", NativeMemberIntrinsic.CaseValue, loop.Described);
			RegisterNativeMember(type, "fields", NativeMemberIntrinsic.CaseFields, GetPayloadListType(loop));
			RegisterNativeMember(type, "hasDefault", NativeMemberIntrinsic.CaseHasDefault, NativeSymbols.Bool);
			return type;
		}
		
		RegisterNativeMember(type, "of", NativeMemberIntrinsic.FieldOf, loop.ItemType);
		RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType, GetTypeInfoType(loop.ItemType));
		
		RegisterNativeMember(type, "isWritable", NativeMemberIntrinsic.FieldIsWritable, NativeSymbols.Bool);
		
		_memberTypes[loop.Member] = loop.ItemType;
		_memberTypes[loop.WritableMember] = loop.ItemType;
		return type;
	}
	
	private void RegisterNativeMember(TypeSymbol type, string name, NativeMemberIntrinsic intrinsic,
		TypeSymbol memberType)
	{
		var member = new PropertySymbol(name) { Getter = new NativeAccessor(intrinsic) };
		_members.GetOrAdd(type)[member.Name] = member;
		_memberTypes[member] = memberType;
	}
	
	public void SetAttributes(object node, ImmutableArray<AttributeValue> attributes) => _attributes[node] = attributes;
	
	public ImmutableArray<AttributeValue> GetAttributes(FieldSymbol field) => GetAttributes(field.Node);
	
	public ImmutableArray<AttributeValue> GetAttributes(EnumCaseSymbol enumCase) => GetAttributes(enumCase.Node);
	
	public ImmutableArray<AttributeValue> GetAttributes(TypeSymbol type) => type switch
	{
		RecordSymbol record => GetAttributes(record.Node),
		EnumSymbol enumType => GetAttributes(enumType.Node),
		_ => []
	};
	
	public Action<object>? ResolveAttributes { get; set; }
	
	private ImmutableArray<AttributeValue> GetAttributes(object? node)
	{
		if (node is null)
			return [];
		
		if (!_attributes.ContainsKey(node))
			ResolveAttributes?.Invoke(node);
		
		return _attributes.TryGetValue(node, out var attributes) ? attributes : [];
	}
	
	public IEnumerable<FieldSymbol> GetRecordFields(TypeSymbol type, FieldView view) =>
		type is RecordSymbol { IsUnion: false }
			? GetMembers(type).OfType<FieldSymbol>().Where(field => view.CanRead(type, field))
			: [];
	
	public int CountItems(TypeSymbol type, MetadataListKind kind, FieldView view) => kind switch
	{
		MetadataListKind.Fields => GetRecordFields(type, view).Count(),
		MetadataListKind.Cases => type is EnumSymbol enumType ? enumType.Cases.Length : 0,
		MetadataListKind.TypeArguments => type.TypeArguments.Length,
		MetadataListKind.Functions or MetadataListKind.Methods => GetListedFunctions(type, kind, view).Count(),
		_ => throw new InvalidOperationException()
	};
	
	public Func<FunctionSymbol, FunctionInfo?>? FunctionInfos { get; set; }
	
	private IEnumerable<FunctionInfo> GetListedFunctions(TypeSymbol type, MetadataListKind kind, FieldView view) =>
		type.Methods
			.Select(static method => method.Function)
			.Where(function => function is
			                   {
				                   Syntax: FunctionNode { Identifier.Type: TokenType.Identifier },
				                   DeclaredTypeParameters.IsEmpty: true
			                   } &&
			                   function.Kind == (kind == MetadataListKind.Methods
				                   ? FunctionKind.Method
				                   : FunctionKind.Free) &&
			                   view.CanUse(type, function.Visibility))
			.Select(function => FunctionInfos?.Invoke(function) is { } info
				? InstantiateFunction(info, GetWitnessArguments(type, function, default, []))
				: (FunctionInfo?)null)
			.OfType<FunctionInfo>()
			.Where(static info => info.Symbol.Kind == FunctionKind.Free ||
			                      info.DeclaredSignature.GetMode(0) != ParameterMode.Value);
	
	private TypeSymbol GetListedFunctionType(FunctionInfo function)
	{
		var signature = function.Signature;
		var receivers = function.Symbol.Kind == FunctionKind.Method ? 1 : 0;
		var type = GetFunctionType(false, [..signature.ParameterTypes.Skip(receivers)], signature.ReturnType,
			signature.IsVariadic, signature.HasVariadicParameter);
		
		return receivers == 0 && FunctionInfos?.Invoke(function.Symbol)?.MangledName is { } name
			? GetLambdaType(type, function, name)
			: type;
	}
	
	public List<MetadataItem> FindItems(MetadataLoop loop, TypeSymbol described,
		IReadOnlyDictionary<MetadataLoop, MetadataItem> active) => loop.Kind switch
	{
		MetadataListKind.Fields =>
		[
			..GetRecordFields(described, loop.View).Select((field, k) =>
				new MetadataItem(k, field.Name, field, null, GetTypeOfMember(field)))
		],
		MetadataListKind.Cases => described is EnumSymbol enumType
			?
			[
				..enumType.Cases.Select(static (enumCase, k) =>
					new MetadataItem(k, enumCase.Name, null, enumCase, null))
			]
			: [],
		MetadataListKind.TypeArguments =>
		[
			..described.TypeArguments.Select(static (argument, k) =>
				new MetadataItem(k, argument.Name, null, null, argument))
		],
		MetadataListKind.Functions or MetadataListKind.Methods =>
		[
			..GetListedFunctions(described, loop.Kind, loop.View).Select((function, k) =>
				new MetadataItem(k, function.Symbol.DeclaredName, null, null, GetListedFunctionType(function))
				{
					Function = function
				})
		],
		_ => FindPayloadItems((EnumSymbol)described, active[loop.CaseLoop!].Case!)
	};
	
	private List<MetadataItem> FindPayloadItems(EnumSymbol enumType, EnumCaseSymbol enumCase)
	{
		var types = GetPayloadTypes(enumType, enumCase);
		return [..enumCase.Fields.Select((field, k) => new MetadataItem(k, field.Name, field, null, types[k]))];
	}
	
	public AttributeValue? FindAttribute(MetadataItem? item, TypeSymbol? owner, TypeSymbol tested)
	{
		var attributes = item switch
		{
			{ Field: { } field } => GetAttributes(field),
			{ Case: { } enumCase } => GetAttributes(enumCase),
			{ Function: { } function } => GetAttributes(function.Symbol.Syntax),
			_ when owner is not null => GetAttributes(owner),
			_ => []
		};
		
		return attributes.FirstOrDefault(attribute => attribute.Type == tested);
	}
	
	public bool? FoldMetadataTest(MetadataKind kind, MetadataLoop? loop, MetadataItem? item,
		IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>? substitution, TypeSymbol? tested, TypeSymbol? owner,
		bool requiresConstant)
	{
		if (kind == MetadataKind.ConstraintTest && loop is null)
			return Concrete(owner!) is var concrete && !ContainsTypeParameters(concrete)
				? FindConstraintViolation((TypeParameterSymbol)tested!, concrete, substitution) is null
				: null;
		
		if (kind == MetadataKind.AttributeTest && loop is null && owner is not null)
			return Concrete(owner) is var described && !ContainsTypeParameters(described)
				? FindAttribute(null, described, Concrete(tested!)) is not null
				: null;
		
		if (loop is null || item is null || item.Type is { } type && ContainsTypeParameters(type) ||
		    ContainsTypeParameters(Concrete(loop.Described)))
			return null;
		
		return kind switch
		{
			MetadataKind.HasItem => true,
			MetadataKind.CaseHasDefault => GetPayloadTypes((EnumSymbol)Concrete(loop.Described), item.Case!)
				.All(HasDefault),
			MetadataKind.FieldIsWritable => loop.View.CanWrite(Concrete(loop.Described), item.Field!),
			MetadataKind.AttributeTest => FindAttribute(item, null, Concrete(tested!)) is not null,
			MetadataKind.TraitTest => Concrete(tested!) is TraitType trait && (requiresConstant
				? IsConstantConformance(item.Type!, trait)
				: Conforms(item.Type!, trait)),
			MetadataKind.ConstraintTest =>
				FindConstraintViolation((TypeParameterSymbol)tested!, item.Type!, substitution) is null,
			MetadataKind.MethodIsMut => item.Function?.DeclaredSignature.GetMode(0) == ParameterMode.Mut,
			_ => null
		};
		
		TypeSymbol Concrete(TypeSymbol type) => substitution is null ? type : Substitute(type, substitution);
	}
	
	public static bool IsMetadataType(TypeSymbol type) => type is TypeInfoType or MetadataListType or LoopItemType;
}