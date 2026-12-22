using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal sealed class MapLoader( string package, string title ) : SceneLoader<GameMount>
{
	public override string Title => title;

	/// <summary>A static mesh that's ready to be placed.</summary>
	sealed record Shape( StaticMeshData Data, StaticGeometry.Part[] Parts, BBox Bounds, CollisionShapes Collision );

	/// <summary>
	/// In units. Rooms are often a single box in collisions, as players with a headset have no body. Everything that's larger than this
	/// collides with its triangles instead.
	/// </summary>
	const float LargestSimple = 48;

	readonly System.Collections.Concurrent.ConcurrentDictionary<ObjectRef, Shape> shapes = [];
	readonly Dictionary<ObjectRef, DecalDefinition> decals = [];
	readonly Dictionary<ObjectRef, Material> materials = [];
	readonly Dictionary<string, Material> changedMaterials = [];
	readonly HashSet<LevelData.Component> openDoors = [];
	readonly HashSet<string> visited = new( StringComparer.OrdinalIgnoreCase );
	StaticGeometry geometry;
	List<Model> models = [];
	PhysicsGroupDescription physics;
	Transform? start;

	protected override void BuildScene()
	{
		geometry = new();
		start = standIn = null;
		try
		{
			var levels = new List<(LevelData Level, Transform Origin)>();
			Visit( package, Transform.Zero, levels );
			ReadShapes( levels );
			foreach ( var (level, origin) in levels ) Add( level, origin );
			var world = new GameObject( true, "World" );
			models = geometry.Build( world, Path );
			physics = geometry.CreatePhysics( Path );
			if ( physics is not null )
			{
				var collider = world.AddComponent<PhysicsCollider>();
				collider.Physics = physics;
				collider.Static = true;
			}
			if ( (start ?? standIn) is { } place ) AddSpawn( place );
			new GameObject( true, "Ambient light" ).AddComponent<AmbientLight>().Color = Color.White * Host.Ambience;
		}
		finally
		{
			geometry = null;
			loaded.Clear();
			shapes.Clear();
			decals.Clear();
			materials.Clear();
			changedMaterials.Clear();
			openDoors.Clear();
			visited.Clear();
		}
	}

	protected override void OnSceneUnloaded()
	{
		models = [];
		physics = null;
	}

	/// <summary>Finds the levels that are loaded along with a level, and reads what's in them.</summary>
	void Visit( string name, Transform origin, List<(LevelData, Transform)> levels )
	{
		if ( !visited.Add( name ) || Host.Library.Open( name ) is not { } source ) return;
		var level = new LevelData( Host.Library, source );
		levels.Add( (level, origin) );
		if ( name != package && Host.IsMaster( package ) ) return;
		foreach ( var (part, place) in level.Parts() )
			if ( !Host.IsAlternative( part ) ) Visit( part, place.Within( origin ), levels );
	}

	/// <summary>Reads the meshes of the levels all at once, which takes most of the time.</summary>
	void ReadShapes( List<(LevelData Level, Transform Origin)> levels )
	{
		var meshes = levels.SelectMany( x => x.Level.Actors ).SelectMany( a => a.Components ).Select( c => c.Properties.Reference( "StaticMesh" ) )
			.Where( m => !m.IsNull ).Distinct().ToArray();
		Sandbox.Utility.Parallel.ForEach( meshes, mesh =>
		{
			try
			{
				ShapeOf( mesh );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{mesh.Package} can't be read. {e.Message}" );
				shapes[mesh] = null;
			}
		} );

		// Textures take longest to read, and only making them has to happen here.
		var used = levels.SelectMany( x => x.Level.Actors ).SelectMany( a => a.Components )
			.SelectMany( c => c.Properties.Array<ObjectRef>( "OverrideMaterials" ) )
			.Concat( shapes.Values.Where( s => s is not null ).SelectMany( s => s.Data.Materials ) )
			.Where( m => Host.LoaderFor( m ) is MaterialLoader || IsChanged( m ) ).Distinct().ToArray();
		var textures = new System.Collections.Concurrent.ConcurrentDictionary<TextureLoader, bool>();
		Sandbox.Utility.Parallel.ForEach( used, material =>
		{
			try
			{
				foreach ( var texture in MaterialLoader.Textures( Host, MaterialData.Read( Host.Library, material ) ) )
					if ( Host.LoaderFor( texture ) is TextureLoader loader ) textures.TryAdd( loader, true );
			}
			catch ( Exception ) { } // the material says so itself when it's loaded
		} );
		// All of them at once take several gigabytes, and as much again while they're made.
		foreach ( var group in textures.Keys.Chunk( TexturesAtOnce ) )
		{
			Sandbox.Utility.Parallel.ForEach( group, texture =>
			{
				try
				{
					texture.Prepare();
				}
				catch ( Exception ) { } // so does the texture
			} );
			foreach ( var texture in group )
			{
				if ( texture.IsReady ) loaded.Add( Texture.Load( texture.Path ) );
				texture.Discard();
			}
		}
	}

	const int TexturesAtOnce = 48;

	/// <summary>Keeps textures until the materials that use them are there.</summary>
	readonly List<Texture> loaded = [];

	void Add( LevelData level, Transform origin )
	{
		var name = level.Package.Name;
		foreach ( var component in level.Actors.SelectMany( a => a.Components ) ) OpenDoor( level, component );
		foreach ( var actor in level.Actors )
		{
			// What players carry isn't part of the level.
			if ( actor.IsPlayer || actor.Class == "PlayerStart" )
			{
				FindStart( level, actor, origin );
				continue;
			}
			if ( Host.IsStandInStart( actor.Class ) ) FindStandIn( level, actor, origin );
			if ( actor.Properties.Get( "bHidden", false ) || Host.IsHidden( actor.Class ) ) continue;
			foreach ( var component in actor.Components )
			{
				if ( !component.Get( "bVisible", true ) || component.Get( "bHiddenInGame", false ) || IsGone( level, component ) ) continue;
				try
				{
					Add( level, component, origin );
				}
				catch ( Exception e )
				{
					Log.Warning( $"{name}: {actor.Name} has a {component.Class} that can't be read. {e.Message}" );
				}
			}
		}
	}

	void OpenDoor( LevelData level, LevelData.Component component )
	{
		var mesh = component.Properties.Reference( component.Class == "SkeletalMeshComponent" ? "SkeletalMesh" : "StaticMesh" );
		if ( mesh.IsNull ) return;
		var leaf = Host.DoorLeafOf( component.Owner.Class, mesh.Name );
		if ( leaf == GameMount.DoorLeaf.Slides ) openDoors.Add( component );
		else if ( leaf == GameMount.DoorLeaf.Swings && ShapeOf( mesh ) is { } shape ) level.Open( component, level.Place( component ).PointToWorld( shape.Bounds.Center ) );
	}

	/// <summary>Whether something is a door that slid away, or attached to one.</summary>
	bool IsGone( LevelData level, LevelData.Component component )
	{
		for ( int depth = 0; component is not null && depth < 16; depth++, component = level.Parent( component ) )
			if ( openDoors.Contains( component ) ) return true;
		return false;
	}

	void Add( LevelData level, LevelData.Component component, Transform origin )
	{
		Transform Place() => level.Place( component ).Within( origin );
		switch ( component.Class )
		{
			case "StaticMeshComponent": AddMesh( component, Place() ); break;
			case "SplineMeshComponent": AddSpline( component, Place() ); break;
			case "InstancedStaticMeshComponent" or "HierarchicalInstancedStaticMeshComponent" or "FoliageInstancedStaticMeshComponent":
				foreach ( var instance in level.Instances( component ) ) AddMesh( component, instance.Within( Place() ) );
				break;
			case "LandscapeComponent": AddLandscape( level, component, Place() ); break;
			case "SkeletalMeshComponent": AddCharacter( component, Place() ); break;
			case "PointLightComponent" or "SpotLightComponent" or "RectLightComponent" or "DirectionalLightComponent": AddLight( component, Place() ); break;
			case "DecalComponent": AddDecal( component, Place() ); break;
			case "AudioComponent": AddSound( component, Place() ); break;
			case "SphereReflectionCaptureComponent" or "BoxReflectionCaptureComponent": AddProbe( component, Place() ); break;
		}
	}

	Shape ShapeOf( ObjectRef asset )
	{
		if ( shapes.TryGetValue( asset, out var shape ) ) return shape;
		if ( !Host.Library.TryFind( asset, out var source, out int export ) ) return shapes[asset] = null;
		var data = StaticMeshData.Read( source, export );
		if ( data.Lod is not { } lod ) return shapes[asset] = null;
		var parts = lod.Sections.Select( s => Part( Geometry.Vertices( lod, s ), Geometry.Indices( lod, s ) ) ).ToArray();
		var bounds = parts.Where( p => p.Indices.Length > 0 ).Select( p => p.Bounds ).DefaultIfEmpty().Aggregate( ( a, b ) => a.AddBBox( b ) );
		return shapes[asset] = new( data, parts, bounds, CollisionShapes.Read( data.Collision ) );
	}

	static StaticGeometry.Part Part( Vertex[] vertices, int[] indices ) => new( vertices, indices, Geometry.Bounds( vertices, indices ) );

	/// <summary>Whether a level has its own copy of a material, with other colors or textures.</summary>
	static bool IsChanged( ObjectRef asset ) => asset.Class == "MaterialInstanceDynamic";

	Material LoadMaterial( ObjectRef asset )
	{
		if ( !IsChanged( asset ) ) return Host.LoadMaterial( asset );
		if ( materials.TryGetValue( asset, out var material ) ) return material;
		if ( !Host.Library.TryFind( asset, out var source, out int export ) ) return materials[asset] = null;
		var properties = source.Properties( export );
		var parent = properties.Reference( "Parent" );
		if ( !new[] { "ScalarParameterValues", "VectorParameterValues", "TextureParameterValues" }.Any( properties.Has ) ) return materials[asset] = LoadMaterial( parent );
		// Most copies are the same as many others, and everything with one material is drawn at once.
		var data = MaterialData.Read( Host.Library, asset );
		if ( data.Domain is not (null or "MD_Surface") ) return materials[asset] = null;
		var key = string.Join( '|', data.Scalars.Select( x => $"{x.Key}={x.Value:0.###}" ).Concat( data.Vectors.Select( x => $"{x.Key}={x.Value}" ) )
			.Concat( data.Textures.Select( x => $"{x.Name}={x.Texture.Package}" ) ).Prepend( parent.Package ) );
		if ( !changedMaterials.TryGetValue( key, out material ) )
			changedMaterials[key] = material = MaterialLoader.Create( Host, $"{Path}/material_{changedMaterials.Count}", data );
		return materials[asset] = material;
	}

	Material MaterialOf( LevelData.Component component, StaticMeshData mesh, int slot )
	{
		var replacement = component.Properties.Array<ObjectRef>( "OverrideMaterials" ).ElementAtOrDefault( slot );
		return LoadMaterial( replacement.IsNull ? mesh.Materials.ElementAtOrDefault( slot ) : replacement );
	}

	static bool IsSolid( LevelData.Component component )
	{
		var body = component.Properties.Struct( "BodyInstance" );
		return body.Get( "CollisionEnabled", "QueryAndPhysics" ).EndsWith( "Physics" )
			&& body.Get( "CollisionProfileName", "" ) is not ("NoCollision" or "OverlapAll" or "OverlapAllDynamic" or "OverlapOnlyPawn" or "Trigger" or "Spectator" or "UI");
	}

	void AddMesh( LevelData.Component component, Transform place )
	{
		if ( place.Scale.x * place.Scale.y * place.Scale.z == 0 ) return;
		var asset = component.Properties.Reference( "StaticMesh" );
		if ( asset.IsNull ) return;
		if ( component.Properties.Struct( "BodyInstance" ).Get( "bSimulatePhysics", false ) && Host.PathOf( asset ) is { } path )
		{
			var go = new GameObject( false, component.Owner.Name ) { WorldTransform = place };
			var prop = go.AddComponent<Prop>();
			prop.Model = Model.Load( path );
			Replace( go.GetComponent<ModelRenderer>(), component, asset );
			go.Enabled = true;
			return;
		}

		if ( ShapeOf( asset ) is not { } shape ) return;
		bool shadows = component.Get( "CastShadow", true );
		for ( int i = 0; i < shape.Parts.Length; i++ )
			geometry.Add( shape.Parts[i], place, MaterialOf( component, shape.Data, shape.Data.Lod.Sections[i].Material ), shadows );
		if ( !IsSolid( component ) ) return;
		var size = (shape.Bounds.Size * place.Scale).Abs();
		if ( Math.Max( size.x, Math.Max( size.y, size.z ) ) > LargestSimple && !Host.HasSolidRooms || shape.Collision.IsEmpty || shape.Data.Collision.Get( "CollisionTraceFlag", "" ).EndsWith( "UseComplexAsSimple" ) )
			Geometry.AddTriangles( geometry.Body( Surface ), shape.Data.Lod, place );
		else
			Geometry.AddShapes( geometry.Body( Surface ), shape.Collision, place );
	}

	const string Surface = "default";

	/// <summary>A mesh that's bent along a curve.</summary>
	void AddSpline( LevelData.Component component, Transform place )
	{
		if ( ShapeOf( component.Properties.Reference( "StaticMesh" ) ) is not { } shape ) return;
		var curve = SplineCurve.Read( component.Properties );
		for ( int i = 0; i < shape.Parts.Length; i++ )
		{
			var part = shape.Parts[i];
			var vertices = Array.ConvertAll( part.Vertices, v => curve.Bend( v, shape.Bounds ) );
			geometry.Add( Part( vertices, part.Indices ), place, MaterialOf( component, shape.Data, shape.Data.Lod.Sections[i].Material ), component.Get( "CastShadow", true ) );
			if ( IsSolid( component ) && part.Indices.Length > 0 )
				geometry.Body( Surface ).AddMesh( Array.ConvertAll( vertices, v => place.PointToWorld( v.Position ) ), Array.ConvertAll( part.Indices, x => (uint)x ), default );
		}
	}

	void AddLandscape( LevelData level, LevelData.Component component, Transform place )
	{
		if ( !Host.Library.TryFind( component.Properties.Reference( "HeightmapTexture" ), out var source, out int export ) ) return;
		var texture = TextureData.Read( source, export );
		if ( texture.Format != "PF_B8G8R8A8" ) return;
		var (data, width, _) = texture.Mips[0];
		var pixels = data.Read();
		int quads = component.Get( "ComponentSizeQuads", 0 ), size = component.Get( "SubsectionSizeQuads", quads ), side = quads + 1;
		var bias = component.Get<Vector4>( "HeightmapScaleBias" );
		int left = (int)MathF.Round( bias.z * width ), top = (int)MathF.Round( bias.w * width );

		// Neighboring sections have the pixels at their edge twice.
		int Pixel( int i ) => i + Math.Min( i / size, quads / size - 1 );
		float Height( int x, int y )
		{
			int at = ((top + Pixel( Math.Clamp( y, 0, quads ) )) * width + left + Pixel( Math.Clamp( x, 0, quads ) )) * 4;
			return ((pixels[at + 2] << 8 | pixels[at + 1]) - 32768) / 128f;
		}

		int baseX = component.Get( "SectionBaseX", 0 ), baseY = component.Get( "SectionBaseY", 0 );
		var vertices = new Vertex[side * side];
		for ( int y = 0; y < side; y++ )
			for ( int x = 0; x < side; x++ )
			{
				// The scale is part of the normal, because these triangles are far from square before it.
				float dx = (Height( x + 1, y ) - Height( x - 1, y )) / 2 * place.Scale.z / place.Scale.x, dy = (Height( x, y + 1 ) - Height( x, y - 1 )) / 2 * place.Scale.z / place.Scale.y;
				var normal = Space.Direction( new Vector3( -dx, -dy, 1 ) ).Normal;
				vertices[y * side + x] = new()
				{
					Position = place.PointToWorld( Space.Position( new( x, y, Height( x, y ) ) ) ),
					Normal = place.Rotation * normal,
					Tangent = new( place.Rotation * new Vector3( normal.z, 0, -normal.x ).Normal, 1 ),
					TexCoord = new( baseX + x, baseY + y )
				};
			}
		var indices = new List<int>( quads * quads * 6 );
		for ( int y = 0; y < quads; y++ )
			for ( int x = 0; x < quads; x++ )
			{
				int i = y * side + x;
				indices.AddRange( [i, i + side + 1, i + 1, i, i + side, i + side + 1] );
			}

		int[] triangles = [.. indices];
		var parent = level.Actors.First( a => a == component.Owner ).Properties.Reference( "LandscapeMaterial" );
		geometry.Add( Part( vertices, triangles ), Transform.Zero, Host.LoadMaterial( parent ), component.Get( "CastShadow", true ) );
		geometry.Body( Surface ).AddMesh( Array.ConvertAll( vertices, v => v.Position ), Array.ConvertAll( triangles, x => (uint)x ), default );
	}

	void AddCharacter( LevelData.Component component, Transform place )
	{
		var asset = component.Properties.Reference( "SkeletalMesh" );
		if ( Host.PathOf( asset ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( false, component.Owner.Name ) { WorldTransform = place };
		// Models face another way than in the game, and their scale has to turn along.
		if ( Host.LoaderFor( asset ) is SkeletalModelLoader { Turn: var turn } && turn != Rotation.Identity )
			go.WorldTransform = new( place.Position, place.Rotation * turn.Inverse, new Vector3( place.Scale.y, place.Scale.x, place.Scale.z ) );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.RenderType = component.Get( "CastShadow", true ) ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		Replace( renderer, component, asset );
		var animation = component.Properties.Struct( "AnimationData" ).Reference( "AnimToPlay" );
		if ( !component.Get( "AnimationMode", "" ).EndsWith( "AnimationSingleNode" ) && component.Properties.Reference( "AnimClass" ) is { IsNull: false } blueprint )
			animation = AnimationBlueprint.Start( Host.Library, blueprint );
		if ( !animation.IsNull && SkeletalModelLoader.AnimationName( animation.Package ) is var name
			&& Enumerable.Range( 0, model.AnimationCount ).Any( i => model.GetAnimationName( i ) == name ) )
		{
			renderer.Sequence.Name = name;
			renderer.Sequence.Looping = true;
		}
		go.Enabled = true;
	}

	/// <summary>Puts the materials of a component on a model instead of those that it comes with.</summary>
	void Replace( ModelRenderer renderer, LevelData.Component component, ObjectRef mesh )
	{
		if ( renderer?.Model is not { } model || !Host.Library.TryFind( mesh, out var source, out int export ) ) return;
		var replacements = component.Properties.Array<ObjectRef>( "OverrideMaterials" ).ToArray();
		if ( replacements.All( r => r.IsNull ) ) return;
		var slots = source.ClassName( export ) == "SkeletalMesh" ? SkeletalMeshData.Read( source, export ).Materials : StaticMeshData.Read( source, export ).Materials;
		for ( int i = 0; i < Math.Min( slots.Length, replacements.Length ); i++ )
		{
			int index = model.Materials.IndexOf( Host.LoadMaterial( slots[i] ) );
			if ( index >= 0 && LoadMaterial( replacements[i] ) is { } material ) renderer.Materials.SetOverride( index, material );
		}
	}

	/// <summary>Makes lights have their intensity at a distance of one meter.</summary>
	const float Attenuation = 100 * 100 * Space.Scale * Space.Scale / 240;

	void AddLight( LevelData.Component component, Transform place )
	{
		if ( !component.Get( "bAffectsWorld", true ) ) return;
		var tint = (Color)component.Get( "LightColor", (Color32)Color.White );
		tint = new( SrgbToLinear( tint.r ), SrgbToLinear( tint.g ), SrgbToLinear( tint.b ) );
		// Rectangles shine forwards too, and to the sides less and less.
		bool isRectangle = component.Class == "RectLightComponent", isSpot = component.Class == "SpotLightComponent" || isRectangle, isSun = component.Class == "DirectionalLightComponent";
		float intensity = component.Get( "Intensity", isSun ? 10f : 5000f );
		float inner = component.Get( "InnerConeAngle", 0f ), outer = isRectangle ? 80 : Math.Clamp( component.Get( "OuterConeAngle", 44f ), 1, 80 );
		bool isPhysical = component.Get( "bUseInverseSquaredFalloff", true );
		if ( !isSun )
		{
			// The brightness is that at one centimeter.
			intensity *= !isPhysical ? 1 : component.Get( "IntensityUnits", "Unitless" ).Split( "::" )[^1] switch
			{
				"Candelas" => 1,
				"Lumens" when isRectangle => 1 / MathF.PI,
				"Lumens" => isSpot ? 1 / (2 * MathF.PI * (1 - MathF.Cos( outer.DegreeToRadian() ))) : 1 / (4 * MathF.PI),
				_ => 16 / 10000f
			};
		}
		if ( intensity <= 0 ) return;

		// Surfaces reflect all light here, and only its share in one direction in Unreal.
		var color = tint * (intensity / MathF.PI);
		float radius = component.Get( "AttenuationRadius", 1000f ) * Space.Scale;
		var go = new GameObject( true, component.Owner.Name ) { WorldTransform = new( place.Position, place.Rotation ) };
		Light light;
		if ( isSun ) light = go.AddComponent<DirectionalLight>();
		else if ( isSpot )
		{
			var spot = go.AddComponent<SpotLight>();
			spot.Radius = radius;
			spot.Attenuation = isPhysical ? Attenuation : 0;
			spot.ConeOuter = outer;
			spot.ConeInner = Math.Min( inner, outer );
			light = spot;
		}
		else
		{
			var point = go.AddComponent<PointLight>();
			point.Radius = radius;
			point.Attenuation = isPhysical ? Attenuation : 0;
			light = point;
		}
		light.LightColor = color;
		light.Shadows = component.Get( "CastShadows", true );
	}

	static float SrgbToLinear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );

	void AddDecal( LevelData.Component component, Transform place )
	{
		var asset = component.Properties.Reference( "DecalMaterial" );
		if ( !decals.TryGetValue( asset, out var definition ) ) decals[asset] = definition = (Host.LoaderFor( asset ) as MaterialLoader)?.CreateDecal();
		if ( definition is null ) return;
		// The image has its right side along Z and its lower side along Y.
		var size = component.Get( "DecalSize", new Vector3( 128, 256, 256 ) ) * place.Scale.Abs() * 2 * Space.Scale;
		var go = new GameObject( true, component.Owner.Name )
		{
			WorldTransform = new( place.Position, place.Rotation * Rotation.LookAt( Vector3.Forward, Vector3.Left ) )
		};
		var decal = go.AddComponent<Decal>();
		decal.Decals = [definition];
		decal.Rotation = 0; // it's random otherwise
		decal.Size = new( size.z, size.y );
		decal.Depth = size.x;
		decal.SortLayer = (uint)Math.Max( component.Get( "SortOrder", 0 ), 0 );
	}

	void AddSound( LevelData.Component component, Transform place )
	{
		var asset = component.Properties.Reference( "Sound" );
		if ( !component.Get( "bAutoActivate", true ) || Host.PathOf( asset ) is not { } path || !Host.Library.Properties( asset ).Get( "bLooping", false ) ) return;
		if ( SoundFile.Load( path ) is not { } file ) return;
		var attenuation = component.Get( "bOverrideAttenuation", false ) ? component.Properties.Struct( "AttenuationOverrides" )
			: Host.Library.Properties( component.Properties.Reference( "AttenuationSettings" ) ).Struct( "Attenuation" );
		bool isEverywhere = !component.Get( "bAllowSpatialization", true ) || !component.Get( "bOverrideAttenuation", false ) && component.Properties.Reference( "AttenuationSettings" ).IsNull;
		var sound = new GameObject( true, component.Owner.Name ) { WorldPosition = place.Position }.AddComponent<SoundPointComponent>();
		sound.SoundEvent = new()
		{
			Sounds = [file],
			Volume = component.Get( "VolumeMultiplier", 1f ) * Host.Library.Properties( asset ).Get( "Volume", 1f ),
			Pitch = component.Get( "PitchMultiplier", 1f ) * Host.Library.Properties( asset ).Get( "Pitch", 1f ),
			UI = isEverywhere,
			Distance = (attenuation.Get( "AttenuationShapeExtents", new Vector3( 400, 0, 0 ) ).x + attenuation.Get( "FalloffDistance", 3600f )) * Space.Scale,
			EmbeddedResource = new() { ResourceCompiler = "embed" }
		};
	}

	static void AddProbe( LevelData.Component component, Transform place )
	{
		bool isBox = component.Class == "BoxReflectionCaptureComponent";
		var size = isBox ? place.Scale.Abs() * 2 * Space.Scale : component.Get( "InfluenceRadius", 3000f ) * 2 * Space.Scale;
		var probe = new GameObject( true, "Reflections" ) { WorldTransform = new( place.Position, place.Rotation ) }.AddComponent<EnvmapProbe>( false );
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.Projection = isBox ? SceneCubemap.ProjectionMode.Box : SceneCubemap.ProjectionMode.Sphere;
		probe.Bounds = BBox.FromPositionAndSize( 0, size );
		probe.Feathering = Math.Max( isBox ? component.Get( "BoxTransitionDistance", 100f ) * Space.Scale : size.x / 10, 1 );
		probe.Enabled = true;
	}

	void FindStart( LevelData level, LevelData.Actor actor, Transform origin )
	{
		// The place of a player who's already there counts more than one where players would appear.
		if ( start is not null && !actor.IsPlayer ) return;
		var root = actor.Properties.Reference( "RootComponent" );
		if ( (actor.Components.Find( c => c.Export == root.Export ) ?? actor.Components.FirstOrDefault()) is { } component )
			start = level.Place( component ).Within( origin );
	}

	/// <summary>Where players can start if there's no place for that.</summary>
	Transform? standIn;

	void FindStandIn( LevelData level, LevelData.Actor actor, Transform origin )
	{
		if ( standIn is null && actor.Components.FirstOrDefault() is { } component ) standIn = level.Place( component ).Within( origin );
	}

	static readonly BBox player = new( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) );

	void AddSpawn( Transform start )
	{
		var spawn = new GameObject( true, "Spawn" ) { WorldTransform = new( FindRoom( start.Position ), Rotation.FromYaw( start.Rotation.Yaw() ) ) };
		spawn.AddComponent<SpawnPoint>();
	}

	/// <summary>Players with a headset have no body, so they can start in furniture. This looks for the nearest place where one fits.</summary>
	Vector3 FindRoom( Vector3 start )
	{
		if ( physics is null ) return start;
		// Nothing can be found in the scene's own world until the scene is complete.
		var world = new PhysicsWorld();
		var body = new PhysicsBody( world ) { BodyType = PhysicsBodyType.Static };
		foreach ( var part in physics.Parts )
		{
			foreach ( var hull in part.Hulls ) body.AddShape( hull, Transform.Zero );
			foreach ( var mesh in part.Meshes ) body.AddShape( mesh, Transform.Zero, false );
		}
		Vector3? furniture = null;
		try
		{
			for ( int distance = 0; distance <= 96; distance += 16 )
				for ( int angle = 0; angle < (distance == 0 ? 1 : 360); angle += 45 )
					for ( int height = 2; height <= 80; height += 13 )
					{
						var from = start + Rotation.FromYaw( angle ) * Vector3.Forward * distance + Vector3.Up * height;
						var trace = world.Trace.Box( player, from, from + Vector3.Down * 120 ).Run();
						if ( trace.StartedSolid || !trace.Hit ) continue;
						if ( Math.Abs( trace.EndPosition.z - start.z ) < 12 ) return trace.EndPosition;
						furniture ??= trace.EndPosition;
						break;
					}
			return furniture ?? start;
		}
		finally
		{
			world.Delete();
		}
	}
}
