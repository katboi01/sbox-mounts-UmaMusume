namespace UnrealEngine4.Formats;

/// <summary>The engine that a game was made with. Its files don't say it.</summary>
internal enum EngineVersion { V4_23, V4_27 }

/// <summary>
/// An object, by the package that it's in and its name there. Parts of other objects can share a name, so
/// <paramref name="Export"/> is the place in the table if the object is in the package that refers to it, or -1.
/// </summary>
internal readonly record struct ObjectRef( string Package, string Name, string Class, string Outer = null, int Export = -1 )
{
	public bool IsNull => Package is null;

	/// <summary>Compares the names, which is enough for assets. Paths to objects don't have the rest.</summary>
	public bool Equals( ObjectRef other ) => string.Equals( Package, other.Package, StringComparison.OrdinalIgnoreCase )
		&& string.Equals( Name, other.Name, StringComparison.OrdinalIgnoreCase );

	public override int GetHashCode() => IsNull ? 0 : HashCode.Combine( StringComparer.OrdinalIgnoreCase.GetHashCode( Package ),
		StringComparer.OrdinalIgnoreCase.GetHashCode( Name ) );

	public override string ToString() => IsNull ? "None" : $"{Class} {Package}.{Name}";
}

/// <summary>
/// A cooked package: a .uasset or .umap with the tables, a .uexp with the objects, and sometimes a .ubulk with large data.
/// </summary>
internal sealed class UnrealPackage
{
	const uint Magic = 0x9E2A83C1;
	const uint EditorOnlyStripped = 0x80000000;

	public readonly record struct Import( string Class, int Outer, string Name );
	public readonly record struct Export( int Class, int Super, int Template, int Outer, string Name, long Offset, int Size );

	/// <summary>The name that other packages know it by, like /Game/Models/Chair.</summary>
	public string Name { get; }
	public EngineVersion Version { get; }
	public string[] Names { get; }
	public Import[] Imports { get; }
	public Export[] Exports { get; }
	readonly PakFile pak;
	readonly string file;
	readonly int headerSize;
	readonly long bulkStart;

	public UnrealPackage( PakFile pak, string file, string name, EngineVersion engine )
	{
		this.pak = pak;
		Name = name;
		Version = engine;
		this.file = file[..file.LastIndexOf( '.' )];

		var reader = new ByteReader( pak.Read( file ) );
		if ( reader.UInt32() != Magic ) throw new InvalidDataException( $"{file} isn't a package." );
		int version = reader.Int32();
		if ( version != -7 ) throw new NotSupportedException( $"{file} has version {version}." );
		reader.Skip( 12 ); // engine versions, which are zero in cooked packages
		reader.Skip( reader.Count( 20 ) * 20 ); // custom versions
		headerSize = reader.Int32();
		reader.String(); // folder name
		if ( (reader.UInt32() & EditorOnlyStripped) == 0 ) throw new NotSupportedException( $"{file} isn't cooked." );
		int nameCount = reader.Int32(), nameOffset = reader.Int32();
		reader.Skip( 8 ); // localised text
		int exportCount = reader.Int32(), exportOffset = reader.Int32();
		int importCount = reader.Int32(), importOffset = reader.Int32();
		reader.Skip( 4 + 8 + 4 + 4 + 16 ); // dependencies, soft references, searchable names, thumbnails and guid
		reader.Skip( reader.Count( 8 ) * 8 ); // generations
		for ( int i = 0; i < 2; i++ )
		{
			reader.Skip( 10 ); // engine version
			reader.String();
		}
		reader.Skip( 4 ); // compression flags
		reader.Skip( reader.Count( 16 ) * 16 );
		reader.Skip( 4 ); // package source
		reader.Array( reader.String, 4 ); // more packages to cook
		reader.Skip( 4 ); // asset registry data
		bulkStart = reader.Int64();

		reader.Position = nameOffset;
		Names = new string[nameCount];
		for ( int i = 0; i < nameCount; i++ )
		{
			Names[i] = reader.String();
			reader.Skip( 4 ); // hashes
		}

		reader.Position = importOffset;
		Imports = new Import[importCount];
		for ( int i = 0; i < importCount; i++ )
		{
			reader.Skip( 8 ); // package of the class
			Imports[i] = new( ReadName( reader ), reader.Int32(), ReadName( reader ) );
		}

		reader.Position = exportOffset;
		Exports = new Export[exportCount];
		for ( int i = 0; i < exportCount; i++ )
		{
			int type = reader.Int32(), super = reader.Int32(), template = reader.Int32(), outer = reader.Int32();
			var exportName = ReadName( reader );
			reader.Skip( 4 ); // flags
			long size = reader.Int64(), offset = reader.Int64();
			reader.Skip( 3 * 4 + 16 + 4 + 2 * 4 + 5 * 4 ); // client and server flags, guid, package flags, asset flags and preload dependencies
			Exports[i] = new( type, super, template, outer, exportName, offset, checked((int)size) );
		}
	}

	public string ReadName( ByteReader reader )
	{
		int index = reader.Int32(), number = reader.Int32();
		if ( (uint)index >= (uint)Names.Length ) throw new InvalidDataException( $"Name {index} at {reader.Position - 8} isn't in the table." );
		return number == 0 ? Names[index] : $"{Names[index]}_{number - 1}";
	}

	/// <summary>The class of an export, counted from zero.</summary>
	public string ClassName( int export ) => ObjectName( Exports[export].Class );

	/// <summary>The name of an object by its index, which is negative for imports and one higher than its place in the table for exports.</summary>
	public string ObjectName( int index ) => index switch
	{
		0 => null,
		> 0 => Exports[index - 1].Name,
		_ => Imports[-index - 1].Name
	};

	public ObjectRef Reference( int index )
	{
		if ( index == 0 ) return default;
		if ( index > Exports.Length || -index > Imports.Length ) throw new InvalidDataException( $"Object {index} isn't in the tables." );
		if ( index > 0 ) return new( Name, Exports[index - 1].Name, ClassName( index - 1 ), ObjectName( Exports[index - 1].Outer ), index - 1 );
		var import = Imports[-index - 1];
		var root = import;
		while ( root.Outer < 0 ) root = Imports[-root.Outer - 1];
		return new( root.Name, import.Name, import.Class, ObjectName( import.Outer ) );
	}

	/// <summary>The first export of a class, or -1.</summary>
	public int FindExport( string type )
	{
		for ( int i = 0; i < Exports.Length; i++ )
			if ( ClassName( i ) == type ) return i;
		return -1;
	}

	/// <summary>The place of an object in the table, or -1.</summary>
	public int FindExport( ObjectRef reference )
	{
		if ( reference.Export >= 0 ) return reference.Export;
		int found = -1;
		for ( int i = 0; i < Exports.Length; i++ )
		{
			if ( !string.Equals( Exports[i].Name, reference.Name, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( reference.Outer is null || string.Equals( ObjectName( Exports[i].Outer ), reference.Outer, StringComparison.OrdinalIgnoreCase ) ) return i;
			if ( found < 0 ) found = i;
		}
		return found;
	}

	/// <summary>Opens the data of an export, counted from zero.</summary>
	public ExportReader Open( int export )
	{
		var entry = Exports[export];
		return new( this, pak.Read( $"{file}.uexp", entry.Offset - headerSize, entry.Size ) );
	}

	/// <summary>Opens an export and reads its properties. What's left is the data that its class writes by itself.</summary>
	public ExportReader Open( int export, out PropertyBag properties )
	{
		var reader = Open( export );
		properties = PropertyBag.Read( reader );
		if ( reader.Remaining >= 4 && reader.Bool() ) reader.Skip( 16 ); // guid
		return reader;
	}

	public PropertyBag Properties( int export )
	{
		Open( export, out var properties );
		return properties;
	}

	public void ReadBulk( BulkData bulk, Span<byte> data )
	{
		long offset = bulk.Offset + (bulk.IsRelative ? bulkStart : 0);
		if ( bulk.IsOptional ) pak.Read( $"{file}.uptnl", offset, data );
		else if ( bulk.IsSeparate ) pak.Read( $"{file}.ubulk", offset, data );
		else pak.Read( $"{file}.uexp", offset - headerSize, data );
	}
}
