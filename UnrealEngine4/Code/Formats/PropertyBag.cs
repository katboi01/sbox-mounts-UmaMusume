namespace UnrealEngine4.Formats;

/// <summary>
/// Properties of an object or structure that differ from their defaults. Values that can't be read are left out, as every property
/// has its size next to it.
/// </summary>
internal sealed class PropertyBag
{
	public static readonly PropertyBag Empty = new();

	readonly Dictionary<(string Name, int Index), object> values;

	PropertyBag( Dictionary<(string Name, int Index), object> values = null ) => this.values = values ?? [];

	public IEnumerable<KeyValuePair<(string Name, int Index), object>> All => values;

	/// <summary>Where values come from that aren't here.</summary>
	public PropertyBag Defaults { get; private init; }

	public PropertyBag WithDefaults( PropertyBag defaults ) => defaults is null ? this : new( values ) { Defaults = defaults };
	public bool Has( string name ) => values.ContainsKey( (name, 0) ) || (Defaults?.Has( name ) ?? false);

	public T Get<T>( string name, T missing = default, int index = 0 )
	{
		if ( values.TryGetValue( (name, index), out var value ) ) return value is T result ? result : missing;
		return Defaults is null ? missing : Defaults.Get( name, missing, index );
	}

	/// <summary>A structure, which is written as the differences from its own defaults too.</summary>
	public PropertyBag Struct( string name )
	{
		var defaults = Defaults?.Struct( name );
		return values.TryGetValue( (name, 0), out var value ) && value is PropertyBag bag ? bag.WithDefaults( defaults ) : defaults ?? Empty;
	}

	public ObjectRef Reference( string name ) => Get<ObjectRef>( name );

	/// <summary>The elements of an array that have the right type.</summary>
	public IEnumerable<T> Array<T>( string name ) => Get<object[]>( name, [] ).OfType<T>();

	public static PropertyBag Read( ExportReader reader )
	{
		var bag = new PropertyBag();
		while ( true )
		{
			var name = reader.Name();
			if ( name == "None" ) return bag;
			var tag = Tag.Read( reader );
			if ( tag.Size < 0 || tag.Size > reader.Remaining ) throw new InvalidDataException( $"Property {name} is too large." );
			int end = reader.Position + tag.Size;
			try
			{
				bag.values[(name, tag.Index)] = ReadValue( reader, tag, end );
			}
			catch ( Exception e ) when ( e is InvalidDataException or ArithmeticException or NotSupportedException )
			{
				// Some structures have formats of their own.
			}
			reader.Position = end;
		}
	}

	readonly record struct Tag( string Type, int Size, int Index, string Struct = null, bool Bool = false, string Inner = null, string Value = null )
	{
		public static Tag Read( ExportReader reader )
		{
			var tag = new Tag( reader.Name(), reader.Int32(), reader.Int32() );
			switch ( tag.Type )
			{
				case "StructProperty":
					tag = tag with { Struct = reader.Name() };
					reader.Skip( 16 );
					break;
				case "BoolProperty":
					tag = tag with { Bool = reader.Byte() != 0 };
					break;
				case "ByteProperty" or "EnumProperty" or "ArrayProperty" or "SetProperty":
					tag = tag with { Inner = reader.Name() };
					break;
				case "MapProperty":
					tag = tag with { Inner = reader.Name(), Value = reader.Name() };
					break;
			}
			if ( reader.Byte() != 0 ) reader.Skip( 16 );
			return tag;
		}
	}

	static object ReadValue( ExportReader reader, Tag tag, int end )
	{
		switch ( tag.Type )
		{
			case "BoolProperty": return tag.Bool;
			case "ByteProperty": return tag.Inner == "None" ? (int)reader.Byte() : reader.Name();
			case "StructProperty": return ReadStruct( reader, tag.Struct );
			case "ArrayProperty":
				int count = reader.Count();
				if ( tag.Inner == "StructProperty" )
				{
					reader.Name();
					var inner = Tag.Read( reader );
					return Elements( count, () => ReadStruct( reader, inner.Struct ) );
				}
				if ( tag.Inner == "ByteProperty" && end - reader.Position == count ) return reader.Bytes( count ).ToArray();
				return Elements( count, () => ReadPlain( reader, tag.Inner ) );
			case "SetProperty":
				reader.Skip( 4 ); // removed elements
				return Elements( reader.Count(), () => ReadPlain( reader, tag.Inner ) );
			case "MapProperty":
				reader.Skip( 4 );
				return Elements( reader.Count(), () => new KeyValuePair<object, object>( ReadPlain( reader, tag.Inner ), ReadPlain( reader, tag.Value ) ) );
			default: return ReadPlain( reader, tag.Type );
		}
	}

	static object[] Elements( int count, Func<object> read )
	{
		var result = new object[count];
		for ( int i = 0; i < count; i++ ) result[i] = read();
		return result;
	}

	static object ReadPlain( ExportReader reader, string type ) => type switch
	{
		"IntProperty" => reader.Int32(),
		"UInt32Property" => (int)reader.UInt32(),
		"FloatProperty" => reader.Single(),
		"BoolProperty" => reader.Byte() != 0,
		"NameProperty" or "EnumProperty" or "ByteProperty" => reader.Name(),
		"StrProperty" => reader.String(),
		"ObjectProperty" => reader.Reference(),
		"SoftObjectProperty" => ReadPath( reader ),
		"Int64Property" => reader.Int64(),
		"UInt16Property" => (int)reader.UInt16(),
		"Int16Property" => (int)reader.Int16(),
		"Int8Property" => (int)(sbyte)reader.Byte(),
		"TextProperty" => ReadText( reader ),
		// The type of a structure is only known with a tag. Most are made of properties.
		"StructProperty" => Read( reader ),
		_ => throw new NotSupportedException( type )
	};

	/// <summary>A path like /Game/Models/Chair.Chair.</summary>
	static ObjectRef ReadPath( ExportReader reader )
	{
		var path = reader.Name();
		reader.String();
		int dot = path.IndexOf( '.' );
		return dot < 0 ? default : new( path[..dot], path[(dot + 1)..], null );
	}

	static string ReadText( ExportReader reader )
	{
		reader.Skip( 4 ); // flags
		switch ( (sbyte)reader.Byte() )
		{
			case -1: return reader.Bool() ? reader.String() : "";
			case 0:
				reader.String(); // namespace
				reader.String(); // key
				return reader.String();
			default: throw new NotSupportedException( "Formatted text." );
		}
	}

	static object ReadStruct( ExportReader reader, string type )
	{
		switch ( type )
		{
			case "Vector": return reader.Vector3();
			case "Rotator": return Space.Angles( reader.Vector3() );
			case "Vector2D": return reader.Vector2();
			case "Vector4" or "Plane": return reader.Vector4();
			case "Quat": return reader.Quaternion();
			case "Transform":
				var transform = Read( reader );
				return new Transform( transform.Get<Vector3>( "Translation" ), transform.Get( "Rotation", Rotation.Identity ), transform.Get( "Scale3D", Vector3.One ) );
			case "LinearColor": return new Color( reader.Single(), reader.Single(), reader.Single(), reader.Single() );
			case "Color":
				byte b = reader.Byte(), g = reader.Byte(), r = reader.Byte();
				return new Color32( r, g, b, reader.Byte() );
			case "IntPoint": return new Vector2( reader.Int32(), reader.Int32() );
			case "Guid": return new Guid( reader.Bytes( 16 ) );
			case "SoftObjectPath" or "SoftClassPath": return ReadPath( reader );
			case "PerPlatformFloat":
				reader.Bool();
				return reader.Single();
			case "PerPlatformInt":
				reader.Bool();
				return reader.Int32();
			case "Box":
				var box = new BBox( reader.Vector3(), reader.Vector3() );
				reader.Skip( 1 );
				return box;
			case "RichCurveKey":
				reader.Skip( 3 ); // interpolation and tangent modes
				var key = new Vector2( reader.Single(), reader.Single() );
				reader.Skip( 16 );
				return key;
			case "ExpressionInput" or "ColorMaterialInput" or "ScalarMaterialInput" or "VectorMaterialInput" or "Vector2MaterialInput" or "MaterialAttributesInput":
				throw new NotSupportedException( type );
			default: return Read( reader );
		}
	}
}
