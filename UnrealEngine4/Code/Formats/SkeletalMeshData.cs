namespace UnrealEngine4.Formats;

/// <summary>A bone, with its place relative to its parent in Unreal's space.</summary>
internal readonly record struct SkeletonBone( string Name, int Parent, Transform Local );

internal static class SkeletonData
{
	public static SkeletonBone[] ReadBones( ExportReader reader )
	{
		var names = reader.Array( () => (Name: reader.Name(), Parent: reader.Int32()), 12 );
		var pose = reader.Array( reader.Transform, 40 );
		reader.Skip( reader.Count( 12 ) * 12 ); // places of the names
		var bones = new SkeletonBone[names.Length];
		for ( int i = 0; i < bones.Length; i++ ) bones[i] = new( names[i].Name, names[i].Parent, pose[i] );
		return bones;
	}

	/// <summary>Reads the bones of a skeleton that's an asset by itself, which animations count bones by.</summary>
	public static SkeletonBone[] Read( UnrealPackage package, int export ) => ReadBones( package.Open( export, out _ ) );
}

internal sealed class SkeletalMeshData
{
	/// <summary>The finest level of detail that wasn't left out while cooking, or null.</summary>
	public MeshLod Lod { get; private set; }
	public SkeletonBone[] Bones { get; private set; }
	public ObjectRef[] Materials { get; private set; }
	public ObjectRef Skeleton { get; private init; }
	public ObjectRef PhysicsAsset { get; private init; }

	public static SkeletalMeshData Read( UnrealPackage package, int export )
	{
		var reader = package.Open( export, out var properties );
		var data = new SkeletalMeshData
		{
			Skeleton = properties.Reference( "Skeleton" ),
			PhysicsAsset = properties.Reference( "PhysicsAsset" )
		};
		reader.StripFlags();
		reader.Skip( 28 ); // bounds
		data.Materials = reader.Array( () =>
		{
			var material = reader.Reference();
			reader.Name(); // slot
			if ( reader.Bool() ) reader.Name(); // slot as it was imported
			reader.Skip( 24 ); // density of the texture coordinates
			return material;
		} );
		data.Bones = SkeletonData.ReadBones( reader );
		if ( !reader.Bool() ) throw new InvalidDataException( "The mesh isn't cooked." );
		int count = reader.Count();
		for ( int i = 0; i < count && data.Lod is null; i++ ) data.ReadLod( reader );
		return data;
	}

	void ReadLod( ExportReader reader )
	{
		var (global, type) = reader.StripFlags();
		if ( reader.Package.Version >= EngineVersion.V4_27 )
		{
			ReadNewLod( reader, (global & 2) != 0 );
			return;
		}
		var lod = new MeshLod { Sections = reader.Array( () => ReadSection( reader ) ) };
		lod.ReadSizedIndices( reader );
		reader.Skip( reader.Count( 2 ) * 2 ); // active bones
		reader.Skip( reader.Count( 2 ) * 2 ); // required bones
		if ( (global & 2) != 0 || (type & 2) != 0 ) return;
		lod.ReadVertices( reader );
		lod.ReadWeights( reader );
		// What's left are colors and data for tessellation and cloth.
		Lod = lod;
	}

	void ReadNewLod( ExportReader reader, bool isStripped )
	{
		bool isLeftOut = reader.Bool(), isInlined = reader.Bool();
		reader.Skip( reader.Count( 2 ) * 2 ); // required bones
		if ( isStripped || isLeftOut ) return;
		var lod = new MeshLod { Sections = reader.Array( () => ReadSection( reader ) ) };
		reader.Skip( reader.Count( 2 ) * 2 ); // active bones
		reader.Skip( 4 ); // size of the buffers
		var buffers = isInlined ? reader : new ByteReader( reader.Bulk().Read() );
		buffers.StripFlags();
		lod.ReadSizedIndices( buffers );
		lod.ReadVertices( buffers );
		lod.ReadPackedWeights( buffers );
		Lod = lod;
	}

	static MeshSection ReadSection( ExportReader reader )
	{
		var (_, type) = reader.StripFlags();
		int material = reader.Int16(), firstIndex = reader.Int32(), triangles = reader.Int32();
		reader.Skip( reader.Package.Version >= EngineVersion.V4_27 ? 5 : 4 ); // whether tangents are recomputed, and with which color
		reader.Skip( 4 ); // shadows
		int firstVertex = reader.Int32();
		reader.Skip( reader.Count( 64 ) * 64 ); // cloth
		var bones = reader.Array( reader.UInt16, 2 );
		int vertices = reader.Int32();
		reader.Skip( 4 ); // most bones of a vertex
		reader.Skip( 2 + 16 + 4 ); // cloth asset
		if ( (type & 1) == 0 )
		{
			// Vertices that are at the same place, for recomputing tangents.
			reader.Skip( reader.Count( 4 ) * 4 );
			reader.Skip( reader.Count( 8 ) * 8 );
		}
		bool isDisabled = reader.Bool();
		return new( material, firstIndex, isDisabled ? 0 : triangles * 3, firstVertex, firstVertex + vertices - 1, bones );
	}
}
