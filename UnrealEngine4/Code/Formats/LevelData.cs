namespace UnrealEngine4.Formats;

/// <summary>What's in a level, with places already in the space of s&amp;box.</summary>
internal sealed class LevelData
{
	/// <summary>A part of an actor that has a place.</summary>
	public sealed record Component( Actor Owner, int Export, string Class, PropertyBag Properties )
	{
		public T Get<T>( string name, T missing = default ) => Properties.Get( name, missing );
	}

	public sealed record Actor( int Export, string Name, string Class, PropertyBag Properties )
	{
		public List<Component> Components { get; } = [];

		/// <summary>Whether players take control of it when the level starts.</summary>
		public bool IsPlayer => Properties.Get( "AutoPossessPlayer", "Disabled" ) is not ("Disabled" or "EAutoReceiveInput::Disabled");
	}

	readonly AssetLibrary library;
	readonly Dictionary<int, Component> components = [];
	readonly Dictionary<int, Transform> places = [];

	public UnrealPackage Package { get; }
	public List<Actor> Actors { get; } = [];

	public LevelData( AssetLibrary library, UnrealPackage package )
	{
		this.library = library;
		Package = package;
		int level = package.FindExport( "Level" ) + 1;
		var actors = new Dictionary<int, Actor>();
		for ( int i = 0; i < package.Exports.Length; i++ )
		{
			if ( level == 0 || package.Exports[i].Outer != level ) continue;
			var actor = new Actor( i, package.Exports[i].Name, package.ClassName( i ), library.Resolve( package, i ) );
			Actors.Add( actor );
			actors[i + 1] = actor;
		}
		for ( int i = 0; i < package.Exports.Length; i++ )
		{
			if ( !actors.TryGetValue( package.Exports[i].Outer, out var actor ) ) continue;
			var component = new Component( actor, i, package.ClassName( i ), library.Resolve( package, i ) );
			actor.Components.Add( component );
			components[i] = component;
		}
	}

	/// <summary>The levels that this one can load.</summary>
	public IEnumerable<(string Name, Transform Place)> Parts() => Parts( library, Package );

	/// <summary>The levels that a level can load, without reading what's in it.</summary>
	public static IEnumerable<(string Name, Transform Place)> Parts( AssetLibrary library, UnrealPackage package )
	{
		for ( int i = 0; i < package.Exports.Length; i++ )
		{
			if ( !package.ClassName( i ).StartsWith( "LevelStreaming" ) ) continue;
			var streaming = library.Resolve( package, i );
			if ( streaming.Reference( "WorldAsset" ).Package is { } name )
				yield return (name, Space.Place( streaming.Get( "LevelTransform", Transform.Zero ) ));
		}
	}

	/// <summary>Where a component is in the level.</summary>
	public Transform Place( Component component )
	{
		if ( places.TryGetValue( component.Export, out var place ) ) return place;
		var local = new Transform( Space.Position( component.Get<Vector3>( "RelativeLocation" ) ),
			Space.Rotate( component.Get( "RelativeRotation", Rotation.Identity ) ).Normal, component.Get( "RelativeScale3D", Vector3.One ) );
		places[component.Export] = local; // in case that something is attached to itself
		if ( Parent( component ) is { } parent )
		{
			var world = Place( parent );
			if ( component.Get<string>( "AttachSocketName" ) is { } socket and not "None" ) world = Socket( parent, socket ).Within( world );
			place = local.Within( world );
			if ( component.Get( "bAbsoluteLocation", false ) ) place.Position = local.Position;
			if ( component.Get( "bAbsoluteRotation", false ) ) place.Rotation = local.Rotation;
			if ( component.Get( "bAbsoluteScale", false ) ) place.Scale = local.Scale;
			local = place;
		}
		return places[component.Export] = local;
	}

	/// <summary>Turns the leaf of a door around its hinge until it's out of the way. This has to come before anything else is placed.</summary>
	/// <param name="center">The middle of the leaf.</param>
	public void Open( Component leaf, Vector3 center )
	{
		var place = Place( leaf );
		// Some blueprints have an object for the hinge. Other leaves start at theirs.
		var hinge = Parent( leaf ) is { } parent && Package.Exports[parent.Export].Name.StartsWith( "Rotator" ) ? Place( parent ) : place;
		float side = (hinge.Rotation.Inverse * (center - hinge.Position)).y;
		var turn = Rotation.FromAxis( hinge.Rotation.Up, side > 0 ? -90 : 90 );
		places[leaf.Export] = new( hinge.Position + turn * (place.Position - hinge.Position), turn * place.Rotation, place.Scale );
	}

	public Component Parent( Component component )
	{
		var reference = component.Properties.Reference( "AttachParent" );
		if ( reference.IsNull ) return null;
		if ( reference.Package.Equals( Package.Name, StringComparison.OrdinalIgnoreCase ) )
			return components.GetValueOrDefault( reference.Export >= 0 ? reference.Export : Package.FindExport( reference ) );
		// When it's the same as in the blueprint it's a reference to the blueprint's own component.
		return component.Owner.Components.Find( c => c.Export != component.Export && Package.Exports[c.Export].Name == reference.Name );
	}

	/// <summary>The place of a bone or a socket in the space of its component.</summary>
	Transform Socket( Component component, string name )
	{
		if ( component.Class == "SkeletalMeshComponent" )
		{
			if ( !library.TryFind( component.Properties.Reference( "SkeletalMesh" ), out var package, out int export ) ) return Transform.Zero;
			var bones = SkeletalMeshData.Read( package, export ).Bones;
			int bone = Array.FindIndex( bones, b => b.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
			var place = Transform.Zero;
			for ( ; bone >= 0; bone = bones[bone].Parent ) place = place.Within( Space.Place( bones[bone].Local ) );
			return place;
		}
		if ( !library.TryFind( component.Properties.Reference( "StaticMesh" ), out var source, out int mesh ) ) return Transform.Zero;
		foreach ( var reference in source.Properties( mesh ).Array<ObjectRef>( "Sockets" ) )
		{
			var socket = library.Properties( reference );
			if ( name.Equals( socket.Get<string>( "SocketName" ), StringComparison.OrdinalIgnoreCase ) )
				return new( Space.Position( socket.Get<Vector3>( "RelativeLocation" ) ), Space.Rotate( socket.Get( "RelativeRotation", Rotation.Identity ) ).Normal,
					socket.Get( "RelativeScale", Vector3.One ) );
		}
		return Transform.Zero;
	}

	/// <summary>The copies of a mesh that a component places, relative to the component.</summary>
	public Transform[] Instances( Component component )
	{
		var reader = Package.Open( component.Export, out _ );
		int count = reader.Count();
		for ( int i = 0; i < count; i++ )
		{
			var (_, type) = reader.StripFlags();
			reader.Skip( 16 ); // lightmap
			if ( (type & 1) == 0 && reader.Byte() != 0 ) return []; // painted colors
		}
		reader.Skip( 4 ); // cooked
		if ( reader.Int32() != 64 ) return [];
		return reader.Array( () =>
		{
			Span<float> m = stackalloc float[16];
			for ( int i = 0; i < 16; i++ ) m[i] = reader.Single();
			new System.Numerics.Matrix4x4( m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15] ).TryDecompose( out var place );
			return Space.Place( place );
		} );
	}
}
