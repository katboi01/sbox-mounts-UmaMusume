using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>A stage as a scene, under the sky and the light one of the game's own set-ups (<c>sd_*.prefab</c>) gives it.</summary>
/// <param name="stage">The stage's model in this mount.</param>
/// <param name="set">The set-up's bundle, or null for a stage the game has none for here.</param>
/// <param name="sky">The set-up's sky model in this mount, or null.</param>
internal sealed class StageScene( string title, StageModel stage, string set, StageModel sky ) : SceneLoader<GameMount>
{
	public override string Title => title;

	/// <summary>The set-up's script, which picks the stage and its sky, and lights it.</summary>
	internal static ScriptFields ReadSet( UnityData data, string bundle ) => bundle is null ? null : data.All( bundle, ClassId.MonoBehaviour )
		.Select( s => s.ReadFields() ).FirstOrDefault( f => f?.ContainsKey( "StageModelPrefab" ) == true );

	protected override void BuildScene()
	{
		var fields = ReadSet( Host.Data, set );
		var root = new GameObject( true, title );

		var ground = new GameObject( true, "Stage" ) { Parent = root };
		ground.Tags.Add( "world" );
		var model = Model.Load( stage.Path );
		ground.AddComponent<ModelRenderer>().Model = model;
		var collider = ground.AddComponent<ModelCollider>();
		collider.Static = true;
		collider.Model = model;

		var name = set ?? stage.Path;
		bool night = name.Contains( "night" ), evening = name.Contains( "evening" );
		bool overcast = name.Contains( "cloud" ) || name.Contains( "rain" );
		bool indoors = stage.Path.Contains( "room" ) || stage.Path.Contains( "gacha" );
		if ( sky is not null )
		{
			var dome = new GameObject( true, "Sky" ) { Parent = root };
			// How far the sky is moved for its horizon to be at the stage's.
			dome.LocalPosition = CharacterModel.Convert( fields?.Vector3( "OffsetPosition" ) ?? default ) * CharacterModel.Scale;
			var renderer = dome.AddComponent<ModelRenderer>();
			renderer.Model = Model.Load( sky.Path );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		// Behind the game's sky, or in place of one that isn't in the folder; it also lights what the sun doesn't.
		var background = new GameObject( true, "Background" ) { Parent = root }.AddComponent<SkyBox2D>();
		background.SkyMaterial = Material.Load( $"materials/skybox/{(night ? "skybox_dark_01" : evening ? "skybox_sunrise_01" : overcast ? "skybox_overcast_01" : "skybox_day_01")}.vmat" );

		var sun = new GameObject( true, "Sun" ) { Parent = root }.AddComponent<DirectionalLight>();
		var (color, ambient) = Light( fields );
		sun.WorldRotation = Rotation.From( indoors ? 60 : evening ? 15 : 45, 144 - 180, 0 );
		// Rooms have walls and a ceiling, which the game's light shines through.
		sun.Shadows = !indoors;
		sun.LightColor = color * (night ? 0.5f : overcast ? 0.8f : 1.5f);
		sun.SkyColor = ambient * (indoors ? 0.9f : 0.5f);

		root.Scene.NavMesh.IsEnabled = true;
		var spawn = new GameObject( true, "Spawn" ) { Parent = root, WorldPosition = Vector3.Up * 8 };
		spawn.AddComponent<SpawnPoint>();
	}

	/// <summary>The light a set-up shines on the stage, and all round it.</summary>
	(Color Light, Color Ambient) Light( ScriptFields fields )
	{
		var light = Color.White;
		if ( set is not null )
			foreach ( var source in Host.Data.All( set, ClassId.Light ) )
				if ( LightData.Read( source ) is { Type: LightData.Directional } sun ) light = sun.Color.WithAlpha( 1 );
		var ambient = fields?.Object( "ambientSkyColor" ) is { } sky ? new Color( sky.Float( "r" ), sky.Float( "g" ), sky.Float( "b" ) ) : new Color( 0.7f, 0.75f, 0.8f );
		return (light, ambient);
	}
}
