namespace UnrealEngine4.Formats;

internal sealed class StaticMeshData
{
	/// <summary>The finest level of detail that wasn't left out while cooking, or null.</summary>
	public MeshLod Lod { get; private set; }
	public ObjectRef[] Materials { get; private init; }

	/// <summary>Shapes for collisions, or null.</summary>
	public PropertyBag Collision { get; private init; }

	public static StaticMeshData Read( UnrealPackage package, int export )
	{
		var reader = package.Open( export, out var properties );
		reader.StripFlags();
		if ( !reader.Bool() ) throw new InvalidDataException( "The mesh isn't cooked." );
		var body = reader.Reference();
		var data = new StaticMeshData
		{
			Materials = [.. properties.Array<PropertyBag>( "StaticMaterials" ).Select( x => x.Reference( "MaterialInterface" ) )],
			Collision = body.Export >= 0 ? package.Properties( body.Export ) : null
		};
		reader.Skip( 4 + 16 ); // navigation and lighting guid
		reader.Array( reader.Int32, 4 ); // sockets
		int count = reader.Count();
		for ( int i = 0; i < count && data.Lod is null; i++ ) data.ReadLod( reader );
		return data;
	}

	void ReadLod( ExportReader reader )
	{
		var (global, _) = reader.StripFlags();
		var lod = new MeshLod
		{
			Sections = reader.Array( () =>
			{
				var section = new MeshSection( reader.Int32(), reader.Int32(), reader.Int32() * 3, reader.Int32(), reader.Int32() );
				reader.Skip( 2 * 4 ); // collisions and shadows
				return section;
			} )
		};
		reader.Skip( 4 ); // deviation from the finest level
		bool isLeftOut = reader.Bool(), isInlined = reader.Bool();
		if ( (global & 2) == 0 && !isLeftOut )
		{
			if ( isInlined ) ReadBuffers( reader, lod, true );
			else
			{
				var bulk = reader.Bulk();
				if ( !bulk.IsEmpty )
				{
					ReadBuffers( new ByteReader( bulk.Read() ), lod, false );
					// Sizes of the buffers, as they would be in the bulk data.
					reader.Skip( 8 + 4 * 4 + 2 * 4 + 2 * 4 + 6 * 2 * 4 );
				}
			}
			if ( lod.Positions?.Length > 0 ) Lod = lod;
		}
		reader.Skip( 3 * 4 ); // sizes of the buffers
	}

	static void ReadBuffers( ByteReader reader, MeshLod lod, bool isFollowed )
	{
		var (global, type) = reader.StripFlags();
		lod.ReadVertices( reader );
		MeshLod.SkipColors( reader );
		lod.ReadIndices( reader );
		if ( !isFollowed ) return;

		// Index buffers for special cases and for tessellation.
		bool hasReversed = (type & 4) == 0;
		int buffers = 1 + (hasReversed ? 2 : 0) + ((global & 1) == 0 ? 1 : 0) + ((type & 1) == 0 ? 1 : 0);
		for ( int i = 0; i < buffers; i++ )
		{
			reader.Skip( 4 );
			reader.BulkArray( out _ );
		}
		// Samplers for placing particles, for each section and for the whole.
		for ( int i = 0; i <= lod.Sections.Length; i++ )
		{
			reader.Skip( reader.Count( 4 ) * 4 );
			reader.Skip( reader.Count( 4 ) * 4 );
			reader.Skip( 4 );
		}
	}
}
