using System;
using System.Runtime.InteropServices;
using N = System.Numerics;
using MaterialRef = UmaUnity.UmaMusume.CharacterAssembler.MaterialRef;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A racecourse as a scene: its prefabs' static meshes, merged by material into one model in world space, with
/// collision on the solid parts and a spawn point on the track.
/// </summary>
internal sealed class RaceTrackScene( RaceTrack track, RaceTrack.Set set ) : SceneLoader<Mount>
{
	/// <summary>Unity meters to inches.</summary>
	const float Scale = 39.3701f;

	/// <summary>The scene refers to the built model by name, which only resolves while something holds on to it.</summary>
	readonly List<Model> models = [];

	protected override void OnSceneUnloaded()
	{
		models.Clear();
		swapped.Clear();
	}

	/// <summary>
	/// The game's own picture of the course, as its race menus show it; failing that, the backdrop of its finish
	/// screen; failing that (Longchamp has neither), the course itself rendered from above.
	/// </summary>
	protected override Texture GetThumbnail()
	{
		var bundle = new[] { $"race/courseimage/course_race_thumb_{track.Id}" }
			.Concat( Host.Index.Entries.Keys.Where( n => n.StartsWith( $"bg/vertical_bg_race_goal_{track.Id}_", StringComparison.Ordinal ) ).Order() )
			.FirstOrDefault( Host.IsAvailable );
		if ( bundle is not null && Host.Data.All( bundle, ClassId.Texture2D ).FirstOrDefault() is { IsNull: false } image )
			return TextureLoader.Load( Host.Data, image, upright: true );

		var course = BuildModels().Course;
		if ( course is null ) return null;
		var bitmap = course.RenderThumbnail( new Resource.ThumbnailOptions { Width = 512, Height = 512 } );
		swapped.Clear();
		return bitmap?.ToTexture();
	}

	public override string Title => set.Cutscene ? $"{track.Name} Racecourse (cutscene)" : $"{track.Name} Racecourse";

	/// <summary>Unity (x right, y up, z forward) to s&amp;box (x forward, y left, z up). A reflection, as the handedness differs.</summary>
	static Vector3 Convert( N.Vector3 v ) => new( v.Z, -v.X, v.Y );

	sealed class Batch
	{
		public MaterialRef Source;
		public bool Solid;
		public readonly List<Vertex> Vertices = [];
		public readonly List<int> Indices = [];
	}

	/// <summary>
	/// The course's meshes merged by material: the course itself, lit by the scene and with collision on its solid parts,
	/// and the ring of distant scenery around it, drawn as painted.
	/// </summary>
	(Model Course, Model Backdrop, bool Collides, List<Vector3> Turf) BuildModels()
	{
		var batches = new Dictionary<MaterialRef, Batch>();
		var turf = new List<Vector3>();
		foreach ( var prefab in set.Prefabs )
		{
			var files = Host.Data.Load( prefab );
			if ( files is null ) continue;
			foreach ( var file in files )
				foreach ( var top in SceneNode.Roots( file ).ToList() )
					Collect( top, N.Matrix4x4.Identity, false, batches, turf );
		}

		var course = Model.Builder.WithName( $"{Host.Ident}/race{track.Id}/course" );
		var backdrop = Model.Builder.WithName( $"{Host.Ident}/race{track.Id}/backdrop" );
		int courseMeshes = 0, backdropMeshes = 0;
		var collisionVertices = new List<Vector3>();
		var collisionIndices = new List<int>();
		foreach ( var batch in batches.Values )
		{
			if ( batch.Indices.Count == 0 ) continue;
			bool distant = Backdrop( batch.Source );
			var mesh = new Mesh( CreateMaterial( batch.Source, distant ) );
			mesh.CreateVertexBuffer( batch.Vertices.Count, batch.Vertices );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			mesh.Bounds = BBox.FromPoints( batch.Vertices.Select( v => v.position ) );
			if ( distant ) { backdrop.AddMesh( mesh ); backdropMeshes++; continue; }
			course.AddMesh( mesh );
			courseMeshes++;

			if ( !batch.Solid ) continue;
			int offset = collisionVertices.Count;
			collisionVertices.AddRange( batch.Vertices.Select( v => v.position ) );
			collisionIndices.AddRange( batch.Indices.Select( i => i + offset ) );
		}
		if ( collisionIndices.Count > 0 ) course.AddCollisionMesh( collisionVertices, collisionIndices );
		return (courseMeshes > 0 ? course.Create() : null, backdropMeshes > 0 ? backdrop.Create() : null, collisionIndices.Count > 0, turf);
	}

	/// <summary>The scenery ring the race set places around the course (race{id}_6000): hills and buildings painted on cards.</summary>
	static bool Backdrop( MaterialRef material ) => material.Name.Contains( "_6000_", StringComparison.Ordinal );

	protected override void BuildScene()
	{
		var (courseModel, backdropModel, collides, turf) = BuildModels();
		var root = new GameObject( true, Title );

		if ( courseModel is not null )
		{
			models.Add( courseModel );
			var course = new GameObject( true, "Course" ) { Parent = root };
			course.AddComponent<ModelRenderer>().Model = courseModel;
			if ( collides )
			{
				course.Tags.Add( "world" );
				var collider = course.AddComponent<ModelCollider>();
				collider.Model = courseModel;
				collider.Static = true;
			}
		}
		if ( backdropModel is not null )
		{
			models.Add( backdropModel );
			var backdrop = new GameObject( true, "Backdrop" ) { Parent = root };
			var renderer = backdrop.AddComponent<ModelRenderer>();
			renderer.Model = backdropModel;
			// Kilometres of cards around the course: their shadows would only darken it at random.
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		AddLighting( root );

		// NPCs path over the course and the infield; the sandbox's followers need it as much as its monsters.
		root.Scene.NavMesh.IsEnabled = true;

		// On the track, at its inside edge nearest the middle of the course.
		if ( turf.Count > 0 )
		{
			var center = BBox.FromPoints( turf ).Center;
			var spot = turf.MinBy( p => p.WithZ( 0 ).Distance( center.WithZ( 0 ) ) );
			var spawn = new GameObject( true, "Spawn" ) { Parent = root, WorldPosition = spot + Vector3.Up * 16 };
			spawn.AddComponent<SpawnPoint>();
		}
	}

	/// <summary>
	/// A clear afternoon: a sun that casts shadows, and the sky's light around it, as strong as the game's environment
	/// makes the shade (its light probes' shadow colour).
	/// </summary>
	void AddLighting( GameObject root )
	{
		var env = RaceTrack.Environment( Host, track );
		var shade = ColorOf( env?.Object( "DirectionalLightParam" )?.Object( "LightProbeShadowColor" ), new Color( 0.44f, 0.5f, 0.55f ) );

		var sky = new GameObject( true, "Sky" ) { Parent = root };
		var skybox = sky.AddComponent<SkyBox2D>();
		skybox.Tint = Color.White;

		// The sky is the engine's default (skybox_day_01), whose painted sun stands about 30° up towards yaw 144°: shine from there,
		// so shadows fall away from the sun in view. (The game's own sun, DirectionalLightParam.LightRotation, is left at zero.)
		var sun = new GameObject( true, "Sun" ) { Parent = root, WorldRotation = Rotation.From( 30, 144 - 180, 0 ) };
		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = new Color( 1f, 0.97f, 0.9f ) * 2.2f;
		light.SkyColor = shade * 0.6f;
		light.Shadows = true;
	}

	static Color ColorOf( ScriptFields value, Color fallback ) =>
		value is null ? fallback : new Color( value.Float( "r" ), value.Float( "g" ), value.Float( "b" ) );

	/// <summary>Adds the renderers under a transform to the batches, in world space.</summary>
	readonly Dictionary<ObjectRef, MaterialRef> materialAssets = [];

	MaterialRef MaterialOf( ObjectRef asset )
	{
		if ( asset.IsNull ) return null;
		if ( !materialAssets.TryGetValue( asset, out var material ) )
			materialAssets[asset] = material = CharacterAssembler.ReadMaterial( asset );
		return material;
	}

	static N.Vector3 Numeric( Vector3 v ) => new( v.x, v.y, v.z );

	void Collect( SceneNode node, N.Matrix4x4 parent, bool billboard, Dictionary<MaterialRef, Batch> batches, List<Vector3> turf )
	{
		if ( !node.IsActive ) return;
		var world = node.UnityLocal * parent;
		var name = node.Name;
		// Trees and other cards: no collision, nothing to stand on.
		billboard |= name.StartsWith( "_billboard", StringComparison.Ordinal );

		var component = node.Component( ClassId.MeshRenderer );
		var renderer = component.IsNull ? null : new RendererData( component );
		if ( renderer is { IsEnabled: true } && CharacterAssembler.MeshOf( renderer ) is { IsNull: false } asset
			&& new MeshData( Host.Data, asset ) is { Positions: not null } data )
		{
			// A mirrored transform turns the triangles inside out; Unity flips them back, and so must we.
			bool flip = world.GetDeterminant() < 0;
			var materials = renderer.Materials;
			bool isTurf = name.StartsWith( "turf", StringComparison.Ordinal );
			for ( int s = 0; s < data.SubMeshes.Length && s < materials.Length; s++ )
			{
				var material = MaterialOf( materials[s] );
				if ( !Drawn( material ) ) continue;
				if ( !batches.TryGetValue( material, out var batch ) )
					batches[material] = batch = new Batch { Source = material, Solid = !billboard && Solid( material ) };
				else if ( billboard ) batch.Solid = false;
				Append( batch, data, data.Indices.AsSpan( data.SubMeshes[s].FirstIndex, data.SubMeshes[s].IndexCount ).ToArray(), world, flip, isTurf ? turf : null );
			}
		}

		foreach ( var child in node.Children )
			if ( child.Object.File == node.Object.File ) Collect( child, world, billboard, batches, turf );
	}

	static void Append( Batch batch, MeshData data, int[] triangles, N.Matrix4x4 world, bool flip, List<Vector3> turf )
	{
		if ( triangles.Length == 0 ) return;
		var remap = new Dictionary<int, int>();
		int Vertex( int source )
		{
			if ( remap.TryGetValue( source, out var index ) ) return index;
			var position = Convert( N.Vector3.Transform( Numeric( data.Positions[source] ), world ) ) * Scale;
			var normal = data.Normals is null ? Vector3.Up : Convert( N.Vector3.Normalize( N.Vector3.TransformNormal( Numeric( data.Normals[source] ), world ) ) );
			var uv = data.TexCoords?[source] ?? default;
			var uv1 = data.TexCoords1?[source] ?? uv;
			turf?.Add( position );
			index = batch.Vertices.Count;
			batch.Vertices.Add( new Vertex( position, normal, uv, uv1 ) );
			return remap[source] = index;
		}

		// Unity's front faces are clockwise in a left-handed space; mirrored into s&box they need reversing.
		for ( int i = 0; i + 2 < triangles.Length; i += 3 )
		{
			int a = Vertex( triangles[i] ), b = Vertex( triangles[i + 1] ), c = Vertex( triangles[i + 2] );
			if ( flip ) batch.Indices.AddRange( [a, b, c] );
			else batch.Indices.AddRange( [c, b, a] );
		}
	}

	/// <summary>
	/// Materials without a colour texture, here or swapped in by the environment, are placeholders or screens the game
	/// draws into at runtime.
	/// </summary>
	bool Drawn( MaterialRef material ) =>
		material is not null && material.Name != "Default-Material" && !ColorTexture( material ).IsNull
		// Blob shadows under the rails, which the game multiplies over the ground.
		&& !material.Name.Contains( "_shadow", StringComparison.OrdinalIgnoreCase );

	readonly Dictionary<string, ObjectRef> swapped = [];

	/// <summary>The material's own colour texture, or the environment's for its kind (base00, turf00...).</summary>
	ObjectRef ColorTexture( MaterialRef material )
	{
		if ( material.Textures.TryGetValue( "_MainTex", out var main ) ) return main;
		foreach ( var (kind, bundle) in set.Swaps )
		{
			if ( !material.Name.Contains( $"_{kind}", StringComparison.Ordinal ) ) continue;
			if ( !swapped.TryGetValue( bundle, out var texture ) )
			{
				var name = bundle[(bundle.LastIndexOf( '/' ) + 1)..];
				var textures = Host.Data.All( bundle, ClassId.Texture2D ).ToList();
				swapped[bundle] = texture = textures.FirstOrDefault( t => t.Name == name ) is { IsNull: false } named ? named : textures.FirstOrDefault();
			}
			if ( !texture.IsNull ) return texture;
		}
		return default;
	}

	/// <summary>Opaque materials that aren't crowds: something to stand on or bump into.</summary>
	static bool Solid( MaterialRef material ) =>
		material.Floats.GetValueOrDefault( "_Mode" ) < 2 && !material.Name.Contains( "audience", StringComparison.OrdinalIgnoreCase );

	Material CreateMaterial( MaterialRef source, bool painted )
	{
		var material = Material.Create( $"race{track.Id}/{source.Name}", "shaders/unity/umamusume_env.shader" );
		var main = ColorTexture( source );
		if ( TextureLoader.Load( Host.Data, main ) is { } color ) material.Set( "g_tColor", color );
		// Textures with alpha cut out leaves, crowds and railings, which are seen from both sides.
		if ( new TextureData( Host.Data, main ).SourceFormat is TextureFormat.DXT5 or TextureFormat.RGBA32 or TextureFormat.ARGB32 or TextureFormat.Alpha8 )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			material.Set( "g_flAlphaCutoff", source.Floats.GetValueOrDefault( "_Mode" ) >= 2 ? 0.5f : Math.Clamp( source.Floats.GetValueOrDefault( "_Cutoff", 0.5f ), 0.05f, 0.95f ) );
		}
		if ( painted ) material.SetFeature( "F_UNLIT", 1 );
		// Where the game baked shade into the course, on the second UV set.
		else if ( source.Textures.TryGetValue( "_LightTex", out var light ) && TextureLoader.Load( Host.Data, light ) is { } lightmap )
		{
			material.SetFeature( "F_LIGHTMAP", 1 );
			material.Set( "g_tLightmap", lightmap );
		}
		var tint = source.Colors.GetValueOrDefault( "_Color", N.Vector4.One ) * source.Colors.GetValueOrDefault( "_MulColor0", N.Vector4.One );
		material.Set( "g_vColorTint", Linear( tint ) );
		return material;
	}

	/// <summary>A gamma-space colour from the game as a linear one, as the engine shades in linear space.</summary>
	static Vector3 Linear( N.Vector4 c ) => new( MathF.Pow( c.X, 2.2f ), MathF.Pow( c.Y, 2.2f ), MathF.Pow( c.Z, 2.2f ) );

	[StructLayout( LayoutKind.Sequential )]
	struct Vertex( Vector3 position, Vector3 normal, Vector2 texcoord, Vector2 texcoord1 )
	{
		[VertexLayout.Position] public Vector3 position = position;
		[VertexLayout.Normal] public Vector3 normal = normal;
		[VertexLayout.TexCoord( 0 )] public Vector2 texcoord = texcoord;
		[VertexLayout.TexCoord( 1 )] public Vector2 texcoord1 = texcoord1;
	}
}
