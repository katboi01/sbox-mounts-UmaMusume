using System;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A character as an NPC, laid out like the sandbox's own scientist and driver: the sandbox's behaviour when the game
/// has it, otherwise a wanderer, with the character's model animated by its own motions instead of the citizen's graph.
/// </summary>
internal sealed class CharacterNpc( CharacterModel model, string name, string title, string behaviour ) : ResourceLoader<Mount>
{
	public const string Scientist = "Sandbox.Npcs.Scientist.ScientistNpc";
	public const string Driver = "Sandbox.Npcs.Driver.DriverNpc";

	/// <summary>Speeds that suit the game's walk and jog: the sandbox's own are set for the citizen.</summary>
	const float WalkSpeed = 55, RunSpeed = 150;

	PrefabFile prefab;

	protected override object Load()
	{
		if ( Model.Load( model.Path ) is not { IsError: false } character ) return null;
		var height = MathF.Max( character.Bounds.Maxs.z, 40 );

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Description", behaviour == Driver ? $"{name}, who wanders and drives any vehicle she finds." : $"{name}, who wanders, follows you when used and flees danger." );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var root = new GameObject( true, name );
			root.Tags.Add( "npc" );

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Height = height;
			agent.Radius = 14;
			agent.MaxSpeed = 120;
			agent.Acceleration = 250;
			agent.Separation = 0.25f;
			agent.UpdatePosition = true;
			agent.UpdateRotation = false;

			var body = new GameObject( root, true, "model" );
			var renderer = body.AddComponent<SkinnedModelRenderer>();
			renderer.Model = character;
			// Shots land on the model's hitboxes while she's alive; the ragdoll takes them once she isn't.
			body.AddComponent<ModelHitboxes>().Renderer = renderer;

			var npc = CreateBehaviour( root );
			npc.Renderer = renderer;
			npc.DisplayName = name;
			npc.Health = 20;
			if ( TypeLibrary.GetType( npc.GetType() ) is { } type && type.GetProperty( "WalkSpeed" ) is { } walk ) walk.SetValue( npc, WalkSpeed );

			var senses = root.AddComponent<SensesLayer>();
			senses.FieldOfView = 200;
			senses.HearingRange = 300;
			senses.SightRange = 500;

			var navigation = root.AddComponent<NavigationLayer>();
			navigation.RunDistance = 200;
			navigation.RunSpeed = RunSpeed;
			navigation.TurnSpeed = 4;

			root.AddComponent<AnimationLayer>();
			if ( behaviour != Driver ) root.AddComponent<SpeechLayer>();

			var animator = root.AddComponent<UmaAnimator>();
			animator.Renderer = renderer;
			animator.GraphPath = $"{model.Path}/{CharacterGraph.FileName}";

			var physics = root.AddComponent<Rigidbody>();
			physics.MotionEnabled = false;
			physics.MassOverride = 70;
			physics.LinearDamping = 0.5f;
			physics.AngularDamping = 2;
			physics.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var colliders = new GameObject( root, true, "colliders" );
			colliders.Tags.Add( "playercontroller" );
			var box = colliders.AddComponent<BoxCollider>();
			box.Scale = new Vector3( 22, 22, height );
			box.Center = Vector3.Up * (height / 2);

			// Framed on the face and shoulders, as the sandbox frames its NPCs' icons.
			var eyes = character.Bones.GetBone( "head" )?.LocalTransform.Position + Vector3.Up * 3 ?? Vector3.Up * height * 0.9f;
			var rotation = Rotation.FromYaw( 160 );
			var thumbnail = new GameObject( root, true, "Thumbnail Camera" )
			{
				LocalRotation = rotation,
				LocalPosition = eyes - Vector3.Up * 6 - rotation.Forward * 84,
			};
			thumbnail.AddComponent<ThumbnailCamera>().FieldOfView = 15;
		}
		return prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the NPC prefab." );
	}

	/// <summary>The sandbox's NPC by its type name; a wanderer where the running game doesn't have it.</summary>
	BaseNpc CreateBehaviour( GameObject root )
	{
		if ( TypeLibrary.GetType( behaviour ) is { } type && type.TargetType.IsAssignableTo( typeof( BaseNpc ) ) && root.Components.Create( type ) is BaseNpc npc )
			return npc;
		return root.AddComponent<UmaNpc>();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}

/// <summary>Wanders and shies away from danger: what a character does in a game without the sandbox's NPCs.</summary>
[Title( "Uma Musume NPC" )]
[Category( "Uma Musume" )]
[Icon( "directions_walk" )]
public sealed class UmaNpc : BaseNpc
{
	public override string Faction => Factions.Citizen;

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Enemy, Disposition.Fearful );
		SetRelationship( Factions.Monster, Disposition.Fearful );
	}

	protected override BaseSchedule SelectSchedule() => GetSchedule<WanderSchedule>();
}
