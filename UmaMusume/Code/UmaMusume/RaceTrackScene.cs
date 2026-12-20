using System;
using System.Runtime.InteropServices;
using N = System.Numerics;
using MaterialRef = UmaUnity.UmaMusume.CharacterAssembler.MaterialRef;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A racecourse as a scene: its prefabs' static meshes, merged by material into one model in world space, with
/// collision on the solid parts and a spawn point on the track. It opens in its first environment; a
/// <see cref="UmaRaceCourse"/> switches to the one the server settings choose, from all of them built with the map.
/// </summary>
internal sealed class RaceTrackScene( RaceTrack track, RaceTrack.Set set ) : SceneLoader<Mount>
{
	/// <summary>The scene refers to the built models by name, which only resolve while something holds on to them.</summary>
	RaceEnvironments built;

	protected override void OnSceneUnloaded() => built = null;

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

		var course = RaceEnvironments.For( Host, track )?.Get( track.Resource )?.Course.Model;
		if ( course is null ) return null;
		var bitmap = course.RenderThumbnail( new Resource.ThumbnailOptions { Width = 512, Height = 512 } );
		return bitmap?.ToTexture();
	}

	public override string Title => set.Cutscene ? $"{track.Name} Racecourse (cutscene)" : $"{track.Name} Racecourse";

	protected override void BuildScene()
	{
		built = RaceEnvironments.For( Host, track, named: true );
		var first = built?.Get( track.Resource );
		var root = new GameObject( true, Title );
		var switcher = root.AddComponent<UmaRaceCourse>();
		switcher.TrackId = track.Id;
		switcher.Resource = track.Resource;

		// Present even when this environment has nothing there, so another one can fill them in.
		var course = new GameObject( true, "Course" ) { Parent = root };
		switcher.Course = course.AddComponent<ModelRenderer>();
		switcher.Course.Model = first?.Course.Model;
		switcher.Course.MaterialGroup = first?.Group;
		course.Tags.Add( "world" );
		switcher.Collider = course.AddComponent<ModelCollider>();
		switcher.Collider.Static = true;
		switcher.Collider.Model = first?.Course.Collides == true ? first.Course.Model : null;

		var backdrop = new GameObject( true, "Backdrop" ) { Parent = root };
		switcher.Backdrop = backdrop.AddComponent<ModelRenderer>();
		switcher.Backdrop.Model = first?.Backdrop;
		// Kilometres of cards around the course: their shadows would only darken it at random.
		switcher.Backdrop.RenderType = ModelRenderer.ShadowRenderType.Off;

		var sky = new GameObject( true, "Sky" ) { Parent = root };
		switcher.Sky = sky.AddComponent<SkyBox2D>();
		var sun = new GameObject( true, "Sun" ) { Parent = root };
		switcher.Sun = sun.AddComponent<DirectionalLight>();
		switcher.Sun.Shadows = true;
		if ( first is not null ) RaceEnvironments.Light( first, switcher.Sun, switcher.Sky );

		// NPCs path over the course and the infield; the sandbox's followers need it as much as its monsters.
		root.Scene.NavMesh.IsEnabled = true;

		// On the track, at its inside edge nearest the middle of the course.
		if ( first?.Course.Turf is { Count: > 0 } turf )
		{
			var center = BBox.FromPoints( turf ).Center;
			var spot = turf.MinBy( p => p.WithZ( 0 ).Distance( center.WithZ( 0 ) ) );
			var spawn = new GameObject( true, "Spawn" ) { Parent = root, WorldPosition = spot + Vector3.Up * 16 };
			spawn.AddComponent<SpawnPoint>();
		}
	}
}

/// <summary>
/// Every environment of a racecourse (its seasons, weather and times of day), built together so switching between them
/// is instant. They share a lot: one course model per layout, whose environments differ only in the textures the game
/// swaps onto its course materials (a material group each), and one ring of painted scenery per sky.
/// </summary>
internal sealed class RaceEnvironments
{
	/// <summary>Unity meters to inches.</summary>
	const float Scale = 39.3701f;

	/// <summary>The course's static meshes for one layout, with a material group per set of swapped textures.</summary>
	public sealed class CourseModel
	{
		public Model Model;
		public bool Collides;
		public readonly List<Vector3> Turf = [];
	}

	/// <param name="Resource">The race_env_define resource: season, weather and time of day as digits.</param>
	/// <param name="Group">The course's material group for this environment's textures.</param>
	/// <param name="Settings">The game's environment asset (light, fog...), or null if it isn't downloaded.</param>
	public sealed record Environment( int Resource, CourseModel Course, string Group, Model Backdrop, ScriptFields Settings );

	readonly Mount Host;
	readonly RaceTrack track;
	readonly Dictionary<int, Environment> environments = [];

	public Environment Get( int resource ) => environments.GetValueOrDefault( resource );

	/// <summary>
	/// The environment closest to a season, weather and time of day among those the course has (some race_env_define
	/// rows have no environment asset): the season first, then the weather, with snow nearest rain, then the time.
	/// </summary>
	public int Pick( RaceSeason season, RaceWeather weather, RaceTime time )
	{
		int best = track.Resource, bestCost = int.MaxValue;
		foreach ( var (key, resource) in track.Resources )
		{
			if ( environments.GetValueOrDefault( resource )?.Settings is null ) continue;
			int s = key / 100, w = key / 10 % 10, t = key % 10;
			int weatherCost = w == (int)weather ? 0 : weather == RaceWeather.Snowy && w == (int)RaceWeather.Rainy ? 1 : 2 + Math.Abs( w - (int)weather );
			int cost = (s == (int)season ? 0 : 1000) + weatherCost * 10 + Math.Abs( t - (int)time );
			if ( cost < bestCost ) (best, bestCost) = (resource, cost);
		}
		return best;
	}

	/// <summary>Built once per course and kept, which also keeps the models the scene refers to by name loaded.</summary>
	static readonly Dictionary<int, RaceEnvironments> built = [];

	/// <summary>
	/// Whether the models can still be found by name. The engine forgets every name when a game closes, though the models
	/// themselves live on here.
	/// </summary>
	bool IsNamed => environments.Values.SelectMany( e => new[] { e.Course.Model, e.Backdrop } ).Distinct()
		.All( m => m is null || (m.IsValid && ResourceLibrary.Get<Model>( m.ResourcePath ) == m) );

	/// <summary>All of a course's environments, built the first time; null if the game has none of it downloaded.</summary>
	/// <param name="named">Build them again if their names are gone: a scene file refers to its models by name.</param>
	public static RaceEnvironments For( Mount host, RaceTrack track, bool named = false )
	{
		lock ( built )
		{
			if ( built.TryGetValue( track.Id, out var all ) && all.Host == host && (!named || all.IsNamed) ) return all;
			all = new RaceEnvironments( host, track );
			return all.environments.Count == 0 ? null : built[track.Id] = all;
		}
	}

	RaceEnvironments( Mount host, RaceTrack track )
	{
		Host = host;
		this.track = track;

		// The first environment first, so it is each model's default.
		var plans = new List<(int Resource, RaceTrack.Set Set, ScriptFields Settings)>();
		foreach ( var resource in track.Resources.Values.Prepend( track.Resource ).Distinct() )
			if ( RaceTrack.FindSet( host, track, resource ) is { } set )
				plans.Add( (resource, set, RaceTrack.Environment( host, track, resource )) );

		var skies = new Dictionary<string, Model>();
		foreach ( var layout in plans.GroupBy( p => string.Join( "|", p.Set.Prefabs.Where( x => !IsSky( x ) ) ) ) )
		{
			// Environments with the same swapped textures share a material group.
			var looks = new List<IReadOnlyDictionary<string, string>>();
			int LookOf( IReadOnlyDictionary<string, string> swaps )
			{
				int index = looks.FindIndex( l => l.Count == swaps.Count && l.All( x => swaps.GetValueOrDefault( x.Key ) == x.Value ) );
				if ( index < 0 ) { looks.Add( swaps ); index = looks.Count - 1; }
				return index;
			}
			var lookOf = layout.ToDictionary( p => p.Resource, p => LookOf( p.Set.Swaps ) );
			var prefabs = layout.Key.Split( '|', StringSplitOptions.RemoveEmptyEntries );
			var course = BuildCourse( prefabs, looks, out var cutsceneBackdrop );

			foreach ( var (resource, set, settings) in layout )
			{
				// The sky's painted scenery, or for the cutscene copy, the scenery it holds itself.
				var skyPrefab = set.Prefabs.FirstOrDefault( IsSky );
				Model backdrop = cutsceneBackdrop;
				if ( skyPrefab is not null && !skies.TryGetValue( skyPrefab, out backdrop ) )
					skies[skyPrefab] = backdrop = BuildBackdrop( skyPrefab, set.Swaps );
				environments[resource] = new Environment( resource, course, Group( lookOf[resource] ), backdrop, settings );
			}
		}
		swapped.Clear();
		materialAssets.Clear();
	}

	static string Group( int look ) => look == 0 ? "default" : $"look{look}";

	/// <summary>The scenery ring the race set places around the course (race{id}_6000): hills and buildings painted on cards.</summary>
	static bool IsSky( string prefab ) => prefab.Contains( "_6000/", StringComparison.Ordinal );
	static bool IsBackdrop( MaterialRef material ) => material.Name.Contains( "_6000_", StringComparison.Ordinal );

	/// <summary>Unity (x right, y up, z forward) to s&amp;box (x forward, y left, z up). A reflection, as the handedness differs.</summary>
	static Vector3 Convert( N.Vector3 v ) => new( v.Z, -v.X, v.Y );

	sealed class Batch
	{
		public MaterialRef Source;
		public bool Solid;
		public readonly List<Vertex> Vertices = [];
		public readonly List<int> Indices = [];
	}

	/// <summary>The textures to look in while collecting: a material is drawn if any of them gives it a colour.</summary>
	List<IReadOnlyDictionary<string, string>> collecting = [];

	Dictionary<MaterialRef, Batch> CollectAll( IEnumerable<string> prefabs, List<IReadOnlyDictionary<string, string>> looks, List<Vector3> turf )
	{
		collecting = looks;
		var batches = new Dictionary<MaterialRef, Batch>();
		foreach ( var prefab in prefabs )
		{
			var files = Host.Data.Load( prefab );
			if ( files is null ) continue;
			foreach ( var file in files )
				foreach ( var top in SceneNode.Roots( file ).ToList() )
					Collect( top, N.Matrix4x4.Identity, false, batches, turf );
		}
		return batches;
	}

	static Mesh MeshOf( Batch batch, Material material )
	{
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( batch.Vertices.Count, batch.Vertices );
		mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
		mesh.Bounds = BBox.FromPoints( batch.Vertices.Select( v => v.position ) );
		return mesh;
	}

	/// <summary>
	/// The course, lit by the scene and with collision on its solid parts, with a material group per look. A material
	/// one look has no texture for keeps another look's. The cutscene copy holds its painted scenery too, returned apart.
	/// </summary>
	CourseModel BuildCourse( string[] prefabs, List<IReadOnlyDictionary<string, string>> looks, out Model backdrop )
	{
		var result = new CourseModel();
		var batches = CollectAll( prefabs, looks, result.Turf );
		var builder = Model.Builder.WithName( $"{Host.Ident}/race{track.Id}/course_{string.Join( "_", prefabs.Select( p => p[(p.LastIndexOf( '_' ) + 1)..] ) )}" );
		var groups = looks.Select( ( _, i ) => builder.AddMaterialGroup( Group( i ) ) ).ToList();
		var scenery = Model.Builder.WithName( $"{Host.Ident}/race{track.Id}/scenery_{string.Join( "_", prefabs.Select( p => p[(p.LastIndexOf( '_' ) + 1)..] ) )}" );
		int meshes = 0, sceneryMeshes = 0;
		var collisionVertices = new List<Vector3>();
		var collisionIndices = new List<int>();
		foreach ( var batch in batches.Values )
		{
			if ( batch.Indices.Count == 0 ) continue;
			var textures = looks.Select( look => ColorTexture( batch.Source, look ) ).ToList();
			var fallback = textures.FirstOrDefault( t => !t.IsNull );
			if ( IsBackdrop( batch.Source ) )
			{
				scenery.AddMesh( MeshOf( batch, CreateMaterial( batch.Source, true, fallback, null ) ) );
				sceneryMeshes++;
				continue;
			}

			// One material for every look when none of them swaps its texture.
			bool swappedHere = textures.Distinct().Count() > 1;
			var materials = textures.Select( ( t, i ) => swappedHere || i == 0
				? CreateMaterial( batch.Source, false, t.IsNull ? fallback : t, swappedHere ? Group( i ) : null ) : null ).ToList();
			for ( int i = 1; i < materials.Count; i++ ) materials[i] ??= materials[0];
			builder.AddMesh( MeshOf( batch, materials[0] ) );
			for ( int i = 0; i < groups.Count; i++ ) groups[i].AddMaterial( materials[i] );
			meshes++;

			if ( !batch.Solid ) continue;
			int offset = collisionVertices.Count;
			collisionVertices.AddRange( batch.Vertices.Select( v => v.position ) );
			collisionIndices.AddRange( batch.Indices.Select( i => i + offset ) );
		}
		if ( collisionIndices.Count > 0 ) builder.AddCollisionMesh( collisionVertices, collisionIndices );
		result.Model = meshes > 0 ? builder.Create() : null;
		result.Collides = collisionIndices.Count > 0;
		backdrop = sceneryMeshes > 0 ? scenery.Create() : null;
		return result;
	}

	/// <summary>A sky's ring of painted scenery, drawn as painted.</summary>
	Model BuildBackdrop( string prefab, IReadOnlyDictionary<string, string> swaps )
	{
		var looks = new List<IReadOnlyDictionary<string, string>> { swaps };
		var batches = CollectAll( [prefab], looks, null );
		var builder = Model.Builder.WithName( $"{Host.Ident}/race{track.Id}/backdrop_{prefab[(prefab.LastIndexOf( '_' ) + 1)..]}" );
		int meshes = 0;
		foreach ( var batch in batches.Values )
		{
			if ( batch.Indices.Count == 0 || !IsBackdrop( batch.Source ) ) continue;
			builder.AddMesh( MeshOf( batch, CreateMaterial( batch.Source, true, ColorTexture( batch.Source, swaps ), null ) ) );
			meshes++;
		}
		return meshes > 0 ? builder.Create() : null;
	}

	/// <summary>
	/// The environment's light: a sun of the colour the game tints its lightmaps, low and warm in the evening, a dim moon
	/// at night (the local courses' floodlit races), dimmed under cloud, and the sky's light in the shade as strong as the
	/// game's light probes make it.
	/// </summary>
	public static void Light( Environment environment, DirectionalLight sun, SkyBox2D sky )
	{
		var env = environment.Settings;
		bool evening = environment.Resource % 10 == 3;
		bool night = environment.Resource % 10 == 4;
		bool overcast = environment.Resource / 10 % 10 >= 2;
		var lightmap = ColorOf( env?.Object( "GlobalLightMapParam" )?.Object( "LightmapColor" ), new Color( 1f, 0.97f, 0.9f ) );
		var shade = ColorOf( env?.Object( "DirectionalLightParam" )?.Object( "LightProbeShadowColor" ), new Color( 0.44f, 0.5f, 0.55f ) );
		var fog = ColorOf( env?.Object( "GlobalFogShaderParam" )?.Object( "FogColor" ), Color.White );

		// The engine's day sky (skybox_day_01) paints its sun about 30° up towards yaw 144°: shine from there, so shadows
		// fall away from the sun in view. (The game's own sun, DirectionalLightParam.LightRotation, is left at zero.)
		// Evenings bring it down to the horizon.
		sun.WorldRotation = Rotation.From( evening ? 12 : night ? 50 : 30, 144 - 180, 0 );
		sun.LightColor = lightmap * (night ? 0.5f : overcast ? 0.8f : 2.2f);
		sun.SkyColor = shade * (night ? 0.5f : overcast ? 1.1f : 0.6f);
		// The engine's sky closest to it, behind the painted scenery, tinted under cloud towards the game's fog.
		sky.SkyMaterial = Material.Load( night ? "materials/skybox/skybox_dark_01.vmat" : (overcast, evening) switch
		{
			(false, false) => "materials/skybox/skybox_day_01.vmat",
			(false, true) => "materials/skybox/skybox_sunrise_01.vmat",
			(true, false) => "materials/skybox/skybox_overcast_01.vmat",
			(true, true) => "materials/skybox/skybox_overcast_02.vmat",
		} );
		sky.Tint = overcast && !night ? Color.Lerp( Color.White, fog, 0.4f ) : Color.White;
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
	/// Materials without a colour texture, here or swapped in by any of the environments, are placeholders or screens the
	/// game draws into at runtime.
	/// </summary>
	bool Drawn( MaterialRef material ) =>
		material is not null && material.Name != "Default-Material" && collecting.Any( look => !ColorTexture( material, look ).IsNull )
		// Blob shadows under the rails, which the game multiplies over the ground.
		&& !material.Name.Contains( "_shadow", StringComparison.OrdinalIgnoreCase );

	readonly Dictionary<string, ObjectRef> swapped = [];

	/// <summary>The material's own colour texture, or the environment's for its kind (base00, turf00...).</summary>
	ObjectRef ColorTexture( MaterialRef material, IReadOnlyDictionary<string, string> swaps )
	{
		if ( material.Textures.TryGetValue( "_MainTex", out var main ) ) return main;
		foreach ( var (kind, bundle) in swaps )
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

	/// <summary>
	/// Textures made so far, which several looks and materials share. Kept, with the materials, for as long as the course:
	/// a material doesn't hold its textures, so those of an environment not shown yet would be collected and come out missing.
	/// </summary>
	readonly Dictionary<ObjectRef, Texture> loaded = [];
	readonly List<Material> materials = [];

	Texture Load( ObjectRef asset )
	{
		if ( asset.IsNull ) return null;
		if ( !loaded.TryGetValue( asset, out var texture ) ) loaded[asset] = texture = TextureLoader.Load( Host.Data, asset );
		return texture;
	}

	Material CreateMaterial( MaterialRef source, bool painted, ObjectRef main, string variant )
	{
		var material = Material.Create( variant is null ? $"race{track.Id}/{source.Name}" : $"race{track.Id}/{variant}/{source.Name}", "shaders/unity/umamusume_env.shader" );
		materials.Add( material );
		if ( Load( main ) is { } color ) material.Set( "g_tColor", color );
		// Textures with alpha cut out leaves, crowds and railings, which are seen from both sides.
		if ( new TextureData( Host.Data, main ).SourceFormat is TextureFormat.DXT5 or TextureFormat.RGBA32 or TextureFormat.ARGB32 or TextureFormat.Alpha8 )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			material.Set( "g_flAlphaCutoff", source.Floats.GetValueOrDefault( "_Mode" ) >= 2 ? 0.5f : Math.Clamp( source.Floats.GetValueOrDefault( "_Cutoff", 0.5f ), 0.05f, 0.95f ) );
		}
		if ( painted ) material.SetFeature( "F_UNLIT", 1 );
		// Where the game baked shade into the course, on the second UV set.
		else if ( source.Textures.TryGetValue( "_LightTex", out var light ) && Load( light ) is { } lightmap )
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
