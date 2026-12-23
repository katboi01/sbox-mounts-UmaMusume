using System.Buffers.Binary;
using System.Collections;
using System.Text;

namespace KemonoUnity;

/// <summary>A deserialized object or nested struct: field names to values. References are <see cref="ObjectRef"/>s.</summary>
internal sealed class ScriptFields() : Dictionary<string, object>( StringComparer.Ordinal )
{
	public ScriptFields Object( string name ) => this.GetValueOrDefault( name ) as ScriptFields;
	public IList List( string name ) => this.GetValueOrDefault( name ) as IList;
	public string String( string name ) => this.GetValueOrDefault( name ) as string;
	public ObjectRef Reference( string name ) => this.GetValueOrDefault( name ) is ObjectRef value ? value : default;
	public long Long( string name ) => TryGetValue( name, out var value ) ? Convert.ToInt64( value ) : 0;
	public int Int( string name ) => (int)Long( name );
	public float Float( string name ) => TryGetValue( name, out var value ) ? Convert.ToSingle( value ) : 0;
	public bool Bool( string name ) => TryGetValue( name, out var value ) && Convert.ToBoolean( value );

	/// <summary>A nested Vector3f, as stored.</summary>
	public System.Numerics.Vector3 Vector3( string name ) =>
		Object( name ) is { } v ? new( v.Float( "x" ), v.Float( "y" ), v.Float( "z" ) ) : default;
}

/// <summary>
/// The layout of a type as a serialized file describes it. Unity's own classes are read by their known layouts;
/// this is for scripts, whose fields are the game's to choose.
/// </summary>
internal sealed class TypeTree
{
	sealed class Node
	{
		public string Type, Name;
		public bool Aligned;
		public readonly List<Node> Children = [];
	}

	readonly Node root;
	TypeTree( Node root ) => this.root = root;

	/// <summary>Reads the tree at the start of <paramref name="data"/>, in the format 22 layout.</summary>
	public static TypeTree Read( ReadOnlySpan<byte> data )
	{
		const int size = 32;
		int count = BinaryPrimitives.ReadInt32LittleEndian( data );
		int length = BinaryPrimitives.ReadInt32LittleEndian( data[4..] );
		if ( count <= 0 || length < 0 || 8 + (long)count * size + length > data.Length )
			throw new InvalidDataException( "Invalid Unity type tree." );
		var nodes = data.Slice( 8, count * size );
		var strings = data.Slice( 8 + count * size, length );

		var stack = new List<Node>();
		for ( int i = 0; i < count; i++ )
		{
			var source = nodes.Slice( i * size, size );
			int level = source[2];
			var node = new Node
			{
				Type = String( strings, BinaryPrimitives.ReadUInt32LittleEndian( source[4..] ) ),
				Name = String( strings, BinaryPrimitives.ReadUInt32LittleEndian( source[8..] ) ),
				Aligned = (BinaryPrimitives.ReadInt32LittleEndian( source[20..] ) & 0x4000) != 0
			};
			if ( level > stack.Count || i > 0 && level == 0 ) throw new InvalidDataException( "Invalid Unity type tree level." );
			if ( level > 0 ) stack[level - 1].Children.Add( node );
			if ( stack.Count > level ) stack[level] = node;
			else stack.Add( node );
		}
		return new( stack[0] );
	}

	static string String( ReadOnlySpan<byte> strings, uint offset )
	{
		if ( (offset & 0x80000000) != 0 ) return Common.GetValueOrDefault( (int)(offset & 0x7FFFFFFF), "" );
		var rest = strings[(int)offset..];
		int end = rest.IndexOf( (byte)0 );
		if ( end < 0 ) throw new InvalidDataException( "Invalid Unity type tree string." );
		return Encoding.UTF8.GetString( rest[..end] );
	}

	/// <summary>Strings that trees refer to by their offset in a table built into Unity.</summary>
	static readonly Dictionary<int, string> Common = BuildCommon();

	static Dictionary<int, string> BuildCommon()
	{
		const string table = "AABB|AnimationClip|AnimationCurve|AnimationState|Array|Base|BitField|bitset|bool|char|ColorRGBA|Component|data|deque|double|dynamic_array|FastPropertyName|first|float|Font|GameObject|Generic Mono|GradientNEW|GUID|GUIStyle|int|list|long long|map|Matrix4x4f|MdFour|MonoBehaviour|MonoScript|m_ByteSize|m_Curve|m_EditorClassIdentifier|m_EditorHideFlags|m_Enabled|m_ExtensionPtr|m_GameObject|m_Index|m_IsArray|m_IsStatic|m_MetaFlag|m_Name|m_ObjectHideFlags|m_PrefabInternal|m_PrefabParentObject|m_Script|m_StaticEditorFlags|m_Type|m_Version|Object|pair|PPtr<Component>|PPtr<GameObject>|PPtr<Material>|PPtr<MonoBehaviour>|PPtr<MonoScript>|PPtr<Object>|PPtr<Prefab>|PPtr<Sprite>|PPtr<TextAsset>|PPtr<Texture>|PPtr<Texture2D>|PPtr<Transform>|Prefab|Quaternionf|Rectf|RectInt|RectOffset|second|set|short|size|SInt16|SInt32|SInt64|SInt8|staticvector|string|TextAsset|TextMesh|Texture|Texture2D|Transform|TypelessData|UInt16|UInt32|UInt64|UInt8|unsigned int|unsigned long long|unsigned short|vector|Vector2f|Vector3f|Vector4f|m_ScriptingClassIdentifier|Gradient|Type*|int2_storage|int3_storage|BoundsInt|m_CorrespondingSourceObject|m_PrefabInstance|m_PrefabAsset|FileSize|Hash128";
		var result = new Dictionary<int, string>();
		int offset = 0;
		foreach ( var text in table.Split( '|' ) )
		{
			result[offset] = text;
			offset += text.Length + 1;
		}
		return result;
	}

	public ScriptFields ReadObject( ObjectReader reader ) => (ScriptFields)Value( root, reader );

	static object Value( Node node, ObjectReader reader )
	{
		object value;
		bool align = node.Aligned;
		switch ( node.Type )
		{
			case "SInt8": value = (sbyte)reader.Byte(); break;
			case "UInt8" or "char": value = reader.Byte(); break;
			case "bool": value = reader.Bool(); break;
			case "SInt16" or "short": value = reader.Int16(); break;
			case "UInt16" or "unsigned short": value = reader.UInt16(); break;
			case "SInt32" or "int": value = reader.Int32(); break;
			case "UInt32" or "unsigned int" or "Type*": value = reader.UInt32(); break;
			case "SInt64" or "long long": value = reader.Int64(); break;
			case "UInt64" or "unsigned long long" or "FileSize": value = (ulong)reader.Int64(); break;
			case "float": value = reader.Single(); break;
			case "double": value = BitConverter.Int64BitsToDouble( reader.Int64() ); break;
			case "string":
				value = Encoding.UTF8.GetString( reader.Take( reader.Count() ) );
				align |= node.Children.Count > 0 && node.Children[0].Aligned;
				break;
			case "TypelessData":
				value = reader.Take( reader.Count() ).ToArray();
				break;
			case "map":
			{
				var array = node.Children[0];
				align |= array.Aligned;
				var pair = array.Children[1];
				int count = reader.Count();
				var list = new List<KeyValuePair<object, object>>();
				for ( int i = 0; i < count; i++ )
					list.Add( new( Value( pair.Children[0], reader ), Value( pair.Children[1], reader ) ) );
				value = list;
				break;
			}
			default:
				if ( node.Type == "Array" || node.Children.Count == 1 && node.Children[0].Type == "Array" )
				{
					var array = node.Type == "Array" ? node : node.Children[0];
					align |= array.Aligned;
					int count = reader.Count();
					var list = new List<object>();
					for ( int i = 0; i < count; i++ ) list.Add( Value( array.Children[1], reader ) );
					value = list;
				}
				else if ( node.Type.StartsWith( "PPtr<", StringComparison.Ordinal ) )
				{
					value = reader.Reference();
				}
				else
				{
					var fields = new ScriptFields();
					foreach ( var child in node.Children ) fields[child.Name] = Value( child, reader );
					value = fields;
				}
				break;
		}
		if ( align ) reader.Align();
		return value;
	}
}
