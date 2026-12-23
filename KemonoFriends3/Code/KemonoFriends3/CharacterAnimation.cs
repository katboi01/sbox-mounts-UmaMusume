using System;
using Sandbox.Animation;
using Sandbox.Npcs;
using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// What a character model's clips are baked against: every Unity bone the model was assembled from, in Unity space,
/// and the model's bones in s&amp;box space. Kept by the model so its clips can be built after it.
/// </summary>
internal sealed class CharacterRig
{
	readonly record struct UnityBone( int Prefab, int Parent, uint? Hash, N.Vector3 Position, N.Quaternion Rotation, N.Vector3 Scale, N.Matrix4x4 Local );

	readonly UnityBone[] unity;
	readonly int[] unityOf;   // per model bone, -1 for bones the model added
	readonly int[] parentOf;  // per model bone, -1 for roots
	readonly Transform[] bindLocal; // per model bone, against its parent
	readonly Rotation[] turn; // per model bone, from the game's axes to the model's
	readonly bool[] keepBind; // eyes, which only slide
	public string[] Names { get; }

	public CharacterRig( CharacterAssembler assembler, IReadOnlyList<int> unityOf, IReadOnlyList<int> parentOf, IReadOnlyList<Transform> bind, IReadOnlyList<string> names )
	{
		unity = assembler.Bones.Select( b =>
		{
			N.Matrix4x4.Decompose( b.Local, out var scale, out var rotation, out var position );
			return new UnityBone( b.Prefab, b.Parent, b.Path is null ? null : MotionClip.PathHash( b.Path ), position, rotation, scale, b.Local );
		} ).ToArray();
		this.unityOf = unityOf.ToArray();
		this.parentOf = parentOf.ToArray();
		Names = names.ToArray();
		bindLocal = bind.Select( ( b, m ) => parentOf[m] >= 0 ? bind[parentOf[m]].ToLocal( b ) : b ).ToArray();
		turn = bind.Select( ( b, m ) => unityOf[m] < 0 ? Rotation.Identity : CharacterModel.ConvertBone( assembler.Bones[unityOf[m]].World ).Rotation.Inverse * b.Rotation ).ToArray();
		keepBind = Names.Select( n => n is "eye_L" or "eye_R" ).ToArray();
	}

	/// <summary>
	/// One frame of a clip as the model's local bone transforms. Bones the clip moves are placed where Unity puts them and
	/// converted the way the model's bind pose was; the rest keep their bind offset from their parent.
	/// </summary>
	/// <param name="tracks">The clip of each of the prefabs the character is made of, or null for those without one.</param>
	/// <param name="world">Where every bone of the model ends up.</param>
	public Transform[] Pose( Dictionary<uint, MotionClip.Track>[] tracks, int frame, Transform[] world )
	{
		var unityWorld = new N.Matrix4x4[unity.Length];
		var moved = new bool[unity.Length];
		for ( int i = 0; i < unity.Length; i++ )
		{
			ref var bone = ref unity[i];
			var local = bone.Local;
			if ( bone.Hash is { } hash && bone.Prefab < tracks.Length && tracks[bone.Prefab]?.TryGetValue( hash, out var track ) == true )
			{
				// Sizes stay as the character's own: the clips' only switch parts of the face and weapons on and off.
				var position = track.Position is { } p ? p[Math.Min( frame, p.Length - 1 )] : bone.Position;
				var rotation = track.Rotation is { } r ? r[Math.Min( frame, r.Length - 1 )] : bone.Rotation;
				local = N.Matrix4x4.CreateScale( bone.Scale ) * N.Matrix4x4.CreateFromQuaternion( rotation ) * N.Matrix4x4.CreateTranslation( position );
				moved[i] = true;
			}
			unityWorld[i] = bone.Parent >= 0 ? local * unityWorld[bone.Parent] : local;
		}

		var locals = new Transform[bindLocal.Length];
		for ( int m = 0; m < locals.Length; m++ )
		{
			int parent = parentOf[m], source = unityOf[m];
			if ( source >= 0 && moved[source] && !keepBind[m] )
			{
				var placed = CharacterModel.ConvertBone( unityWorld[source] );
				world[m] = placed.WithRotation( placed.Rotation * turn[m] );
			}
			else world[m] = parent >= 0 ? world[parent].ToWorld( bindLocal[m] ) : bindLocal[m];
			locals[m] = parent >= 0 ? world[parent].ToLocal( world[m] ) : world[m];
		}
		return locals;
	}

	public int Find( string name ) => Array.IndexOf( Names, name );
}

/// <summary>
/// One of the game's motions baked onto a character's skeleton. The game plays them in place, so the clip has no
/// root motion; how fast its grounded foot slides back is kept as the speed it walks or runs at. A reversed one, for
/// moving backwards, is the same motion from its last frame to its first.
/// </summary>
/// <param name="motion">The name the game plays it by, which its ears and tail may have a motion for too.</param>
internal sealed class CharacterClip( string motion, ObjectRef body, bool reversed ) : ResourceLoader<GameMount>
{
	/// <summary>What the name of a reversed clip ends with, after the name of the motion.</summary>
	public const string Reversed = "_reversed";

	protected override object Load()
	{
		var parent = (CharacterModel)Parent;
		// Loading the model is what captures its rig.
		if ( Model.Load( Parent.Path ) is not { IsError: false } || parent.Rig is not { } rig ) return null;
		if ( Skeleton.Load( $"{Parent.Path}/{CharacterModel.SkeletonName}" ) is not { IsError: false } skeleton ) return null;

		var source = new AnimationData( body );
		var (frames, tracks) = MotionClip.Sample( source );
		var all = new List<Dictionary<uint, MotionClip.Track>> { tracks };
		foreach ( var (bundle, motions) in new[] { (parent.Files.Ears, parent.Files.EarsMotion), (parent.Files.Tail, parent.Files.TailMotion) } )
		{
			if ( bundle is null ) continue;
			var clip = parent.PartMotion( motions, motion );
			all.Add( clip.IsNull ? null : MotionClip.Sample( new AnimationData( clip ) ).Tracks );
		}
		var parts = all.ToArray();

		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = MotionClip.SampleRate( source ) };
		var world = new Transform[rig.Names.Length];
		int left = rig.Find( "toe_L" ), right = rig.Find( "toe_R" );
		Vector3? lastFoot = null;
		bool lastLeft = false;
		float slide = 0;
		int sliding = 0;
		for ( int f = 0; f < frames; f++ )
		{
			builder.AddFrame( rig.Pose( parts, reversed ? frames - 1 - f : f, world ) );
			if ( reversed || left < 0 || right < 0 ) continue;
			bool onLeft = world[left].Position.z < world[right].Position.z;
			var foot = world[onLeft ? left : right].Position;
			if ( lastFoot is { } last && lastLeft == onLeft && last.x > foot.x )
			{
				slide += (last.x - foot.x) * MotionClip.SampleRate( source );
				sliding++;
			}
			(lastFoot, lastLeft) = (foot, onLeft);
		}
		if ( !reversed ) parent.GroundSpeeds[System.IO.Path.GetFileNameWithoutExtension( Path )] = sliding > 0 ? slide / sliding : 0;
		return builder.Create( Path );
	}
}

/// <summary>
/// Stands, walks, jogs or sprints by move_speed: walking at the NPC's walk speed and sprinting at its run speed, jogging
/// between, each clip playing faster or slower so the feet keep up, and in reverse while she
/// moves backwards.
/// </summary>
internal sealed class CharacterGraph : ResourceLoader<GameMount>
{
	public const string FileName = "locomotion.ag";
	public const string Speed = "move_speed";
	public const string Backwards = "move_backwards";

	protected override object Load()
	{
		var parent = (CharacterModel)Parent;
		if ( Skeleton.Load( $"{Parent.Path}/{CharacterModel.SkeletonName}" ) is not { IsError: false } skeleton ) return null;
		Clip Get( string name ) => Clip.Load( $"{Parent.Path}/{name}.anim" ) is { IsError: false } clip ? clip : null;
		var idle = Get( "idle" );
		var walk = Get( "walk" );
		var run = Get( "run" );
		var sprint = Get( "sprint" );
		if ( idle is null ) return null;

		var graph = Graph.Builder.WithSkeleton( skeleton );
		var speed = graph.FloatParameter( Speed, 0, 1000 );
		// How far it has changed over to the reversed clips. Clips can play in reverse by themselves, but ones that are
		// blended, as these are, ignore it.
		var backwards = graph.FloatParameter( Backwards, 0, 1 );
		GraphBuilder.Node Loop( Clip clip ) => graph.Clip( clip, new GraphBuilder.ClipSettings { Looping = true } );
		GraphBuilder.Node Weight( float from, float to ) => graph.Clamp( graph.Remap( speed, new Vector2( from, to ), new Vector2( 0, 1 ) ), 0, 1 );
		float walkSpeed = Math.Max( parent.GroundSpeeds.GetValueOrDefault( "walk" ), 20 );
		float runSpeed = Math.Max( parent.GroundSpeeds.GetValueOrDefault( "run" ), walkSpeed * 1.5f );
		float sprintSpeed = Math.Max( parent.GroundSpeeds.GetValueOrDefault( "sprint" ), runSpeed * 1.5f );
		// The jog is fully in halfway from her walk to her run speed, and gives way to the sprint by her run speed.
		float jogging = (CharacterNpc.WalkSpeed + CharacterNpc.RunSpeed) / 2;

		// VelocityScale reads the clip's root motion, and these clips have none, so it would hold them still.
		GraphBuilder.Node Paced( Clip clip, float clipSpeed ) =>
			graph.SpeedScale( Loop( clip ), graph.Clamp( graph.Remap( speed, new Vector2( 0, clipSpeed ), new Vector2( 0, 1 ) ), 0.5f, 3 ) );

		var root = Loop( idle );
		if ( walk is not null )
		{
			GraphBuilder.Node Moving( Clip walk, Clip run, Clip sprint )
			{
				GraphBuilder.Node moving = Paced( walk, walkSpeed );
				var fastest = CharacterNpc.WalkSpeed;
				if ( run is not null )
				{
					fastest = sprint is null ? CharacterNpc.RunSpeed : jogging;
					moving = graph.Blend( moving, Paced( run, runSpeed ), Weight( CharacterNpc.WalkSpeed, fastest ) );
				}
				if ( sprint is not null )
					moving = graph.Blend( moving, Paced( sprint, sprintSpeed ), Weight( fastest, CharacterNpc.RunSpeed ) );
				return moving;
			}
			var moving = Moving( walk, run, sprint );
			if ( Get( "walk" + CharacterClip.Reversed ) is { } back )
				moving = graph.Blend( moving, Moving( back, Get( "run" + CharacterClip.Reversed ), Get( "sprint" + CharacterClip.Reversed ) ), backwards );
			root = graph.Blend( root, moving, Weight( 0, walkSpeed * 0.5f ) );
		}
		return graph.Create( root, Path );
	}
}

/// <summary>
/// Plays a character's locomotion graph from how fast its NPC moves, or how fast it moves at all when it isn't one, and
/// whether that is backwards, as NPCs step away from a player who crowds them.
/// </summary>
[Title( "Kemono Friends 3 Animator" )]
[Category( "Kemono Friends 3" )]
[Icon( "directions_walk" )]
public sealed class Kf3Animator : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>The locomotion graph the mount builds below the character's model.</summary>
	[Property] public string GraphPath { get; set; }

	/// <summary>How far from where she faces she has to move to walk backwards, and to walk forwards again, in degrees.</summary>
	const float BackwardsAngle = 110, ForwardsAngle = 90;

	/// <summary>How long she has to, in seconds: she sets off before she has turned when she is to go the other way.</summary>
	const float BackwardsDelay = 0.2f;

	/// <summary>How fast she changes over between the two, per second.</summary>
	const float ChangeRate = 6;

	Graph graph;
	Vector3 lastPosition;
	float behind, change;
	bool backwards;

	protected override void OnEnabled()
	{
		lastPosition = WorldPosition;
		Apply();
	}

	void Apply()
	{
		if ( !Renderer.IsValid() || string.IsNullOrEmpty( GraphPath ) ) return;
		graph ??= Graph.Load( GraphPath );
		if ( graph is not { IsValid: true } ) return;
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
		Renderer.UseAnimGraph = true;
	}

	protected override void OnUpdate()
	{
		// A ragdoll turns the graph off; leave it off.
		if ( !Renderer.IsValid() || !Renderer.UseAnimGraph ) return;
		if ( Renderer.Animation.Graph is null ) Apply();

		var npc = GetComponent<BaseNpc>();
		Vector3 velocity;
		if ( npc.IsValid() && npc.Animation.IsValid() ) velocity = npc.Animation.MoveVelocity;
		else velocity = Time.Delta > 0 ? (WorldPosition - lastPosition) / Time.Delta : Vector3.Zero;
		lastPosition = WorldPosition;
		if ( npc is { IsSeated: true } ) velocity = Vector3.Zero;
		velocity = velocity.WithZ( 0 );
		Renderer.Animation.Parameters?.TrySet( CharacterGraph.Speed, velocity.Length );
		change = Math.Clamp( change + (MovesBackwards( velocity ) ? Time.Delta : -Time.Delta) * ChangeRate, 0, 1 );
		Renderer.Animation.Parameters?.TrySet( CharacterGraph.Backwards, change );
	}

	bool MovesBackwards( Vector3 velocity )
	{
		// Slowing to a stop, she keeps the way she went.
		if ( velocity.Length < 5 ) return backwards;
		float angle = Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), velocity );
		behind = angle > (backwards ? ForwardsAngle : BackwardsAngle) ? behind + Time.Delta : 0;
		return backwards = behind > (backwards ? 0 : BackwardsDelay);
	}
}
