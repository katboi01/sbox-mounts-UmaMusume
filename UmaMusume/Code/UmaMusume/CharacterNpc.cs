using System;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A character as an NPC, laid out like the sandbox's own: unarmed unless given a weapon, behaving as its friendly soldier (a rebel), with the
/// character's model animated by its own motions instead of the citizen's graph and its arms bent to the gun
/// (<see cref="UmaWeaponPose"/>). There is none in a game without the sandbox's soldier.
/// </summary>
internal sealed class CharacterNpc( CharacterModel model, string name, string title ) : ResourceLoader<Mount>
{
	const string Soldier = "Sandbox.Npcs.CombatNpc.CombatNpc";

	/// <summary>
	/// What the sandbox arms its rebels with. She starts unarmed (<see cref="UmaUnarmedStart"/>), but the spawn menu's
	/// weapon pick only arms NPCs that have choices.
	/// </summary>
	static readonly string[] Weapons = ["weapons/usp/usp.prefab", "weapons/m4a1/m4a1.prefab", "weapons/mp5/mp5.prefab"];

	/// <summary>
	/// She walks at the sandbox scientist's pace, and runs at about the pace of her race sprint, which covers some 270
	/// inches a second, so the clip doesn't play slowed down; that also keeps her up with a player she follows, as a
	/// follower that falls far behind for a few seconds gives up. Her clips play faster or slower to match
	/// (<see cref="CharacterGraph"/>).
	/// </summary>
	internal const float WalkSpeed = 85, RunSpeed = 280;

	PrefabFile prefab;

	protected override object Load()
	{
		if ( TypeLibrary.GetType( Soldier ) is not { } soldier || !soldier.TargetType.IsAssignableTo( typeof( BaseCombatNpc ) ) )
		{
			Log.Warning( $"{Path}: the running game has no sandbox soldier ({Soldier}) to make the NPC from." );
			return null;
		}
		if ( Model.Load( model.Path ) is not { IsError: false } character ) return null;
		var height = MathF.Max( character.Bounds.Maxs.z, 40 );

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Description", $"{name}, who fights what threatens players and follows you when used." );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var root = new GameObject( true, name );
			root.Tags.Add( "npc" );

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Height = height;
			agent.Radius = 14;
			agent.MaxSpeed = 120;
			agent.Acceleration = 400;
			agent.Separation = 0.25f;
			agent.UpdatePosition = true;
			agent.UpdateRotation = false;

			var body = new GameObject( root, true, "model" );
			var renderer = body.AddComponent<SkinnedModelRenderer>();
			renderer.Model = character;
			// Shots land on the model's hitboxes while she's alive; the ragdoll takes them once she isn't.
			body.AddComponent<ModelHitboxes>().Renderer = renderer;
			AddRagdollBones( body, character );

			// Before the soldier, so it runs first.
			root.AddComponent<UmaUnarmedStart>();
			var npc = CreateRebel( root, soldier );
			npc.Renderer = renderer;
			npc.DisplayName = name;
			npc.Health = 100;

			var senses = root.AddComponent<SensesLayer>();
			senses.FieldOfView = 200;
			senses.HearingRange = 300;
			senses.SightRange = 500;

			var navigation = root.AddComponent<NavigationLayer>();
			navigation.RunDistance = 200;
			navigation.RunSpeed = RunSpeed;
			navigation.WalkSpeed = WalkSpeed;
			navigation.TurnSpeed = 4;

			root.AddComponent<AnimationLayer>();
			root.AddComponent<SpeechLayer>();

			var animator = root.AddComponent<UmaAnimator>();
			animator.Renderer = renderer;
			animator.GraphPath = $"{model.Path}/{CharacterGraph.FileName}";
			root.AddComponent<UmaLook>().Renderer = renderer;
			root.AddComponent<UmaWatchPlayers>();
			root.AddComponent<UmaWeaponPose>().Renderer = renderer;
			root.AddComponent<UmaSkin>().Renderer = renderer;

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

	/// <summary>
	/// Bone objects for the bones the ragdoll's bodies ride on, and their ancestors, saved in the prefab as the sandbox's
	/// citizen NPCs have theirs. Without them the engine makes them when she dies, as each peer's own (NotNetworked), and
	/// code that copies part of the ragdoll can leave such objects out, so the copy misses the bones below its top body.
	/// </summary>
	static void AddRagdollBones( GameObject body, Model character )
	{
		var keep = new HashSet<BoneCollection.Bone>();
		foreach ( var bone in character.Bones.AllBones.Where( b => Ragdoll.Bodies.Contains( b.Name ) ) )
			for ( var b = bone; b is not null && keep.Add( b ); b = b.Parent ) { }

		var objects = new Dictionary<BoneCollection.Bone, GameObject>();
		// AllBones lists parents before children.
		foreach ( var bone in character.Bones.AllBones.Where( keep.Contains ) )
		{
			var parent = bone.Parent is null ? body : objects[bone.Parent];
			var go = new GameObject( parent, true, bone.Name );
			go.Flags |= GameObjectFlags.Bone;
			go.LocalTransform = bone.Parent is null ? bone.LocalTransform : bone.Parent.LocalTransform.ToLocal( bone.LocalTransform );
			objects[bone] = go;
		}
	}

	/// <summary>
	/// The sandbox's soldier, friendly. Patrols around where it was put until it is used to follow, and is armed and
	/// speaks as the sandbox's rebels do.
	/// </summary>
	static BaseCombatNpc CreateRebel( GameObject root, TypeDescription soldier )
	{
		var npc = (BaseCombatNpc)root.Components.Create( soldier );
		soldier.GetProperty( "Friendly" )?.SetValue( npc, true );
		npc.Faction = Factions.Ally;
		npc.IdleBehaviour = BaseCombatNpc.IdleBehaviours.Patrol;
		npc.FollowDistance = 128;
		npc.WeaponChoices = Weapons.Select( GameObject.GetPrefab ).Where( p => p.IsValid() ).ToList();
		npc.PainLines = Lines( "pain", 5 );
		npc.SpotLines = Lines( "spot", 7 );
		npc.TauntLines = Lines( "taunt", 8 );
		npc.PatrolLines = Lines( "patrol", 8 );
		return npc;
	}

	static List<string> Lines( string kind, int count ) => Enumerable.Range( 1, count ).Select( i => $"#npc.speech.combat.{kind}.{i}" ).ToList();

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
