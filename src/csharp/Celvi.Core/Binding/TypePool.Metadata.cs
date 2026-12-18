using System.Collections.Immutable;
using Celvi.Core.Symbols;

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
		
		var type = new TypeInfoType(described, name ?? $"typeOf({described.Name})");
		_typeInfoTypes[described] = type;
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.TypeName, NativeSymbols.Str);
		RegisterNativeMember(type, "fields", NativeMemberIntrinsic.TypeFields,
			GetMetadataListType(type, MetadataListKind.Fields, "fields"));
		
		RegisterNativeMember(type, "cases", NativeMemberIntrinsic.TypeCases,
			GetMetadataListType(type, MetadataListKind.Cases, "cases"));
		
		RegisterNativeMember(type, "typeArguments", NativeMemberIntrinsic.TypeArguments,
			GetMetadataListType(type, MetadataListKind.TypeArguments, "typeArguments"));
		
		return type;
	}
	
	private MetadataListType GetMetadataListType(TypeInfoType info, MetadataListKind kind, string member)
	{
		if (_metadataListTypes.TryGetValue((info.Described, kind), out var existing))
			return existing;
		
		var type = new MetadataListType(info.Described, kind, $"{info.Name}.{member}");
		_metadataListTypes[(info.Described, kind)] = type;
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		return type;
	}
	
	public TypeSymbol CreateLoopVariableType(MetadataLoop loop)
	{
		if (loop.Kind == MetadataListKind.TypeArguments)
			return GetTypeInfoType(loop.ItemType, loop.ItemType.Name);
		
		var type = new LoopItemType(loop);
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.ItemName, NativeSymbols.Str);
		if (loop.Kind == MetadataListKind.Cases)
		{
			RegisterNativeMember(type, "value", NativeMemberIntrinsic.CaseValue, loop.Described);
			return type;
		}
		
		RegisterNativeMember(type, "of", NativeMemberIntrinsic.FieldOf, loop.ItemType);
		RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType,
			GetTypeInfoType(loop.ItemType, loop.ItemType.Name));
		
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
	
	private ImmutableArray<AttributeValue> GetAttributes(object? node) =>
		node is not null && _attributes.TryGetValue(node, out var attributes) ? attributes : [];
	
	public IEnumerable<FieldSymbol> GetRecordFields(TypeSymbol type, FieldView view) =>
		type is RecordSymbol { IsUnion: false }
			? GetMembers(type).OfType<FieldSymbol>().Where(field => view.CanRead(type, field))
			: [];
	
	public int CountItems(TypeSymbol type, MetadataListKind kind, FieldView view) => kind switch
	{
		MetadataListKind.Fields => GetRecordFields(type, view).Count(),
		MetadataListKind.Cases => type is EnumSymbol enumType ? enumType.Cases.Length : 0,
		_ => type.TypeArguments.Length
	};
	
	public static bool IsMetadataType(TypeSymbol type) => type is TypeInfoType or MetadataListType or LoopItemType;
}