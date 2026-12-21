using Sandbox.Npcs.Layers;

namespace UnrealEngine4.SecurityBreach;

/// <summary>An animatronic as an NPC, laid out like the sandbox's own.</summary>
internal sealed class AnimatronicPrefab( Animatronic animatronic, bool isEnemy ) : ResourceLoader<Mount>
{
	PrefabFile prefab;

	protected override object Load()
	{
		if ( Host.PathOf( $"/Game/Model_Assets/Chars/{animatronic.Model}" ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return null;
		float height = Math.Max( model.Bounds.Maxs.z, 24 );
		string title = isEnemy ? $"{animatronic.Title} (Enemy)" : animatronic.Title;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Description",
			animatronic.IsChild ? "Follows you when used, and runs from animatronics that hunt." : isEnemy ? "Hunts players and their friends." : animatronic.IsSuit ? "Fights what threatens players. Use him to climb inside." : "Fights what threatens players, and follows you when used." );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
			root.Tags.Add( "npc" );

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Height = height;
			agent.Radius = animatronic.Radius;
			agent.MaxSpeed = animatronic.RunPace;
			agent.Acceleration = 600;
			agent.Separation = 0.25f;
			agent.UpdatePosition = true;
			agent.UpdateRotation = false;

			var body = new GameObject( root, true, "model" );
			var renderer = body.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			body.AddComponent<ModelHitboxes>().Renderer = renderer;

			var npc = root.AddComponent<AnimatronicNpc>();
			npc.Character = animatronic.Name;
			npc.IsEnemy = isEnemy;
			npc.Renderer = renderer;
			npc.DisplayName = animatronic.Title;
			npc.Health = npc.MaxHealth = animatronic.Health;
			npc.EyeHeight = Animatronic.Eyes( model ).z;
			npc.Steps = animatronic.IsChild ? Host.SoundPaths( "Play_SFX_Footstep_Gregory_2D", "Walk", "Concrete" )
				: animatronic.Footsteps is null ? [] : Host.SoundPaths( "Play_SFX_Footstep_Animatronic", animatronic.Footsteps, "Walk", "Concrete" );
			npc.StunSounds = Host.SoundPaths( "Play_sfx_bot_status_stunned_lp" );
			npc.ScareSounds = Host.SoundPaths( animatronic.JumpscareSound );
			if ( animatronic.IsSuit )
			{
				npc.OpenSounds = Host.SoundPaths( "Play_SFX_Freddy_ChestOpen" );
				npc.CloseSounds = Host.SoundPaths( "Play_SFX_Freddy_ChestClose" );
				npc.SwingSounds = Host.SoundPaths( "Play_sfx_montyClaws_swing" );
				npc.ArmsModel = Host.PathOf( "/Game/Model_Assets/Chars/Freddy/RIG_Glamrock_Freddy_FirstPerson" );
			}

			var senses = root.AddComponent<SensesLayer>();
			senses.FieldOfView = 160;
			senses.HearingRange = 500;
			senses.SightRange = 1600;

			var navigation = root.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = animatronic.WalkPace;
			navigation.RunSpeed = animatronic.RunPace;
			navigation.TurnSpeed = 6;

			root.AddComponent<AnimationLayer>();
			root.AddComponent<SpeechLayer>();

			var physics = root.AddComponent<Rigidbody>();
			physics.MotionEnabled = false;
			physics.MassOverride = 200;
			physics.LinearDamping = 0.5f;
			physics.AngularDamping = 2;
			physics.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var colliders = new GameObject( root, true, AnimatronicNpc.ColliderName );
			colliders.Tags.Add( "playercontroller" );
			var box = colliders.AddComponent<BoxCollider>();
			box.Scale = new( animatronic.Radius * 1.5f, animatronic.Radius * 1.5f, height );
			box.Center = Vector3.Up * (height / 2);

			// The whole head fits, whatever its size.
			var eyes = Vector3.Up * npc.EyeHeight;
			var rotation = Rotation.FromYaw( 160 );
			var camera = new GameObject( root, true, "Thumbnail Camera" ) { LocalRotation = rotation, LocalPosition = eyes - rotation.Forward * height * 1.5f };
			camera.AddComponent<ThumbnailCamera>().FieldOfView = 20;
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
