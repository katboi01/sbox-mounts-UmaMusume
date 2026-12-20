using System;
using Sandbox.Animation;
using Sandbox.Npcs;
using N = System.Numerics;

namespace UmaUnity.UmaMusume;

/// <summary>
/// What a character model's clips are baked against: every Unity bone the model was assembled from, in Unity space,
/// and the model's bones in s&amp;box space. Kept by the model so its clips can be built after it.
/// </summary>
internal sealed class CharacterRig
{
	internal readonly record struct UnityBone( int Parent, N.Matrix4x4 Local, uint Hash );

	readonly UnityBone[] unity;
	readonly int[] unityOf;   // per model bone, -1 for bones the model added
	readonly int[] parentOf;  // per model bone, -1 for roots
	readonly Transform[] bind; // per model bone, model space
	readonly bool[] keepBind; // bones the model moved away from where Unity has them (the eyes' pivots)
	public string[] Names { get; }

	public CharacterRig( CharacterAssembler assembler, IReadOnlyList<int> unityOf, IReadOnlyList<int> parentOf, IReadOnlyList<Transform> bind, IReadOnlyList<string> names )
	{
		unity = assembler.Bones.Select( b => new UnityBone( b.Parent, b.Local, MotionClip.PathHash( b.Path ) ) ).ToArray();
		this.unityOf = unityOf.ToArray();
		this.parentOf = parentOf.ToArray();
		this.bind = bind.ToArray();
		Names = names.ToArray();
		keepBind = Names.Select( n => n is "eye_L" or "eye_R" ).ToArray();
	}

	/// <summary>
	/// One frame of a clip as the model's local bone transforms. Bones the clip moves are placed where Unity puts them and
	/// converted the way the model's bind pose was; the rest keep their bind offset from their parent.
	/// </summary>
	public Transform[] Pose( Dictionary<uint, MotionClip.Track> tracks, int frame, Transform[] world )
	{
		var unityWorld = new N.Matrix4x4[unity.Length];
		var moved = new bool[unity.Length];
		for ( int i = 0; i < unity.Length; i++ )
		{
			var bone = unity[i];
			var local = bone.Local;
			if ( tracks.TryGetValue( bone.Hash, out var track ) )
			{
				N.Matrix4x4.Decompose( local, out var scale, out var rotation, out var position );
				if ( track.Position is { } p ) position = p[Math.Min( frame, p.Length - 1 )];
				if ( track.Rotation is { } r ) rotation = r[Math.Min( frame, r.Length - 1 )];
				if ( track.Scale is { } s ) scale = s[Math.Min( frame, s.Length - 1 )];
				local = N.Matrix4x4.CreateScale( scale ) * N.Matrix4x4.CreateFromQuaternion( rotation ) * N.Matrix4x4.CreateTranslation( position );
				moved[i] = true;
			}
			unityWorld[i] = bone.Parent >= 0 ? local * unityWorld[bone.Parent] : local;
		}

		var locals = new Transform[bind.Length];
		for ( int m = 0; m < bind.Length; m++ )
		{
			int parent = parentOf[m];
			var bindLocal = parent >= 0 ? bind[parent].ToLocal( bind[m] ) : bind[m];
			world[m] = unityOf[m] >= 0 && moved[unityOf[m]] && !keepBind[m]
				? CharacterModel.ConvertBone( unityWorld[unityOf[m]] )
				: parent >= 0 ? world[parent].ToWorld( bindLocal ) : bind[m];
			locals[m] = parent >= 0 ? world[parent].ToLocal( world[m] ) : world[m];
		}
		return locals;
	}

	public int Find( string name ) => Array.IndexOf( Names, name );
}

/// <summary>
/// One of the game's body motions baked onto a character's skeleton. The game plays them in place, so the clip has no
/// root motion; how fast its grounded foot slides back is kept as the speed it walks or runs at. A reversed one, for
/// moving backwards, is the same motion from its last frame to its first.
/// </summary>
internal sealed class CharacterClip( string bundle, bool reversed ) : ResourceLoader<Mount>
{
	/// <summary>What the name of a reversed clip ends with, after the name of the motion.</summary>
	public const string Reversed = "_reversed";

	protected override object Load()
	{
		var parent = (CharacterModel)Parent;
		// Loading the model is what captures its rig.
		if ( Model.Load( Parent.Path ) is not { IsError: false } || parent.Rig is not { } rig ) return null;
		if ( Skeleton.Load( $"{Parent.Path}/{CharacterModel.SkeletonName}" ) is not { IsError: false } skeleton ) return null;
		if ( Host.Data.All( bundle, ClassId.AnimationClip ).FirstOrDefault() is not { IsNull: false } asset ) return null;

		var source = new AnimationData( asset );
		var (frames, tracks) = MotionClip.Sample( source );
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = MotionClip.SampleRate( source ) };
		var world = new Transform[rig.Names.Length];
		int left = rig.Find( "Toe_L" ), right = rig.Find( "Toe_R" );
		Vector3? lastFoot = null;
		float slide = 0;
		int sliding = 0;
		for ( int f = 0; f < frames; f++ )
		{
			builder.AddFrame( rig.Pose( tracks, reversed ? frames - 1 - f : f, world ) );
			if ( reversed || left < 0 || right < 0 ) continue;
			var foot = world[left].Position.z < world[right].Position.z ? world[left].Position : world[right].Position;
			if ( lastFoot is { } last && Math.Abs( last.y - foot.y ) < 4 && last.x > foot.x )
			{
				slide += (last.x - foot.x) * MotionClip.SampleRate( source );
				sliding++;
			}
			lastFoot = foot;
		}
		if ( !reversed ) parent.GroundSpeeds[System.IO.Path.GetFileNameWithoutExtension( Path )] = sliding > 0 ? slide / sliding : 0;
		return builder.Create( Path );
	}
}

/// <summary>
/// Stands, walks, jogs or sprints by move_speed: walking at the NPC's walk speed and sprinting as she does in a race at
/// its run speed, jogging between, each clip playing faster or slower so the feet keep up, and in reverse while she
/// moves backwards.
/// </summary>
internal sealed class CharacterGraph : ResourceLoader<Mount>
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
[Title( "Uma Musume Animator" )]
[Category( "Uma Musume" )]
[Icon( "directions_walk" )]
public sealed class UmaAnimator : Component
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
