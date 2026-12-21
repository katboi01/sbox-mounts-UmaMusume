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

	/// <summary>
	/// The direction that a skeleton faces, in our space, or null if nothing tells. What's on the left and right side has names that
	/// only differ by that, and the front is between the two.
	/// </summary>
	public static Vector3? Facing( SkeletonBone[] bones )
	{
		var places = new Transform[bones.Length];
		var byName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < bones.Length; i++ )
		{
			places[i] = bones[i].Parent < 0 ? bones[i].Local : bones[i].Local.Within( places[bones[i].Parent] );
			byName.TryAdd( bones[i].Name, i );
		}
		var left = Vector3.Zero;
		foreach ( var (name, bone) in byName )
			if ( OtherSide( name ) is { } other && byName.TryGetValue( other, out int right ) )
				left += Space.Direction( places[bone].Position - places[right].Position );
		float across = Math.Max( Math.Abs( left.x ), Math.Abs( left.y ) );
		if ( across < 1 || across < Math.Abs( left.z ) ) return null;
		// Models are always built along an axis.
		return Math.Abs( left.x ) > Math.Abs( left.y ) ? new( 0, -MathF.Sign( left.x ), 0 ) : new( MathF.Sign( left.y ), 0, 0 );
	}

	/// <summary>What the bone on the right is called, given one on the left.</summary>
	static string OtherSide( string name )
	{
		if ( name.StartsWith( "L_", StringComparison.OrdinalIgnoreCase ) ) return "R_" + name[2..];
		if ( name.EndsWith( "_L", StringComparison.OrdinalIgnoreCase ) ) return name[..^2] + "_R";
		int at = name.IndexOf( "_L_", StringComparison.OrdinalIgnoreCase );
		if ( at >= 0 ) return name[..at] + "_R_" + name[(at + 3)..];
		at = name.IndexOf( "left", StringComparison.OrdinalIgnoreCase );
		return at >= 0 ? name[..at] + "right" + name[(at + 4)..] : null;
	}

	/// <summary>Reads the bones of a skeleton that's an asset by itself, which animations count bones by.</summary>
	public static SkeletonBone[] Read( UnrealPackage package, int export ) => ReadBones( package.Open( export, out _ ) );

	/// <summary>Reads the poses of the characters that animations of a skeleton were made with, by the names that animations have for them.</summary>
	public static Dictionary<string, Transform[]> ReadSources( UnrealPackage package, int export )
	{
		var reader = package.Open( export, out _ );
		ReadBones( reader );
		var sources = new Dictionary<string, Transform[]>( StringComparer.OrdinalIgnoreCase );
		for ( int count = reader.Count( 20 ); count > 0; count-- )
		{
			var name = reader.Name();
			reader.Name(); // the same again
			sources[name] = reader.Array( reader.Transform, 40 );
		}
		return sources;
	}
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
