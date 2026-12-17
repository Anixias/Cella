using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding;

public sealed partial class TypePool
{
	private readonly Dictionary<TypeSymbol, TypeInfoType> _typeInfoTypes = [];
	private readonly Dictionary<TypeSymbol, FieldListType> _fieldListTypes = [];
	private readonly Dictionary<FieldNode, ImmutableArray<FieldAttribute>> _fieldAttributes = [];
	
	public TypeInfoType GetTypeInfoType(TypeSymbol described)
	{
		if (_typeInfoTypes.TryGetValue(described, out var existing))
			return existing;
		
		var type = new TypeInfoType(described);
		_typeInfoTypes[described] = type;
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.TypeName, NativeSymbols.Str);
		RegisterNativeMember(type, "fields", NativeMemberIntrinsic.TypeFields, GetFieldListType(described));
		return type;
	}
	
	private FieldListType GetFieldListType(TypeSymbol described)
	{
		if (_fieldListTypes.TryGetValue(described, out var existing))
			return existing;
		
		var type = new FieldListType(described);
		_fieldListTypes[described] = type;
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.FieldCount, NativeSymbols.UIntSize);
		return type;
	}
	
	public FieldInfoType CreateFieldInfoType(FieldLoop loop)
	{
		var type = new FieldInfoType(loop);
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.FieldName, NativeSymbols.Str);
		RegisterNativeMember(type, "of", NativeMemberIntrinsic.FieldOf, loop.FieldType);
		_memberTypes[loop.Member] = loop.FieldType;
		return type;
	}
	
	private void RegisterNativeMember(TypeSymbol type, string name, NativeMemberIntrinsic intrinsic,
		TypeSymbol memberType)
	{
		var member = new PropertySymbol(name) { Getter = new NativeAccessor(intrinsic) };
		_members.GetOrAdd(type)[member.Name] = member;
		_memberTypes[member] = memberType;
	}
	
	public void SetFieldAttributes(FieldNode field, ImmutableArray<FieldAttribute> attributes) =>
		_fieldAttributes[field] = attributes;
	
	public ImmutableArray<FieldAttribute> GetFieldAttributes(FieldSymbol field) =>
		field.Node is { } node ? _fieldAttributes.GetValueOrDefault(node, []) : [];
	
	public IEnumerable<FieldSymbol> GetRecordFields(TypeSymbol type) => type is RecordSymbol { IsUnion: false }
		? GetMembers(type).OfType<FieldSymbol>()
		: [];
	
	public static bool IsMetadataType(TypeSymbol type) => type is TypeInfoType or FieldListType or FieldInfoType;
}