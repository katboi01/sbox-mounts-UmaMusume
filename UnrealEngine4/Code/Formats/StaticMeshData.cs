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
				if ( reader.Package.Version >= EngineVersion.V4_27 ) reader.Skip( 2 * 4 ); // opacity and ray tracing
				return section;
			} )
		};
		reader.Skip( 4 ); // deviation from the finest level
		bool isLeftOut = reader.Bool(), isInlined = reader.Bool();
		if ( (global & 2) == 0 && !isLeftOut )
		{
			if ( isInlined ) ReadBuffers( reader, lod );
			else
			{
				var bulk = reader.Bulk();
				if ( !bulk.IsEmpty ) ReadBuffers( new( bulk.Read() ), lod );
				reader.Skip( reader.Package.Version >= EngineVersion.V4_27 ? 80 : 88 ); // sizes of the buffers, as they would be in the bulk data
			}
			if ( lod.Positions?.Length > 0 )
			{
				// Nothing is needed of what comes after this.
				Lod = lod;
				return;
			}
			reader.Skip( 3 * 4 ); // sizes of the buffers
		}
	}

	static void ReadBuffers( ByteReader reader, MeshLod lod )
	{
		reader.StripFlags();
		lod.ReadVertices( reader );
		MeshLod.SkipColors( reader );
		lod.ReadIndices( reader );
	}
}
