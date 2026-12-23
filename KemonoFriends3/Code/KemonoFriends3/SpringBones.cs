using System.Collections.Concurrent;
using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// A character's loose bones (the game calls them Osage: a braid of hair): chains of hair, skirt, ears and tail, laid
/// onto the model's bones in its bind pose, in s&amp;box space and inches. <see cref="Kf3SpringBones"/> swings them.
/// </summary>
internal sealed class SpringRig
{
	internal sealed class Link
	{
		public int Bone, Parent;
		/// <summary>The bone against its parent at rest.</summary>
		public Transform Rest;
		/// <summary>From the bone toward its tip, in the bone's own frame, and as long as the game has it, in its meters.</summary>
		public Vector3 Axis;
		/// <summary>Bone to tip, in inches.</summary>
		public float Length;
		public float Stiffness, Drag;
		/// <summary>What always pulls the tip, in the world, in meters.</summary>
		public Vector3 Force;
		/// <summary>How many times its plain size the bone is, which its forces grow with.</summary>
		public float Size;
		public bool Apron;
	}

	internal readonly record struct Follower( int Bone, int Parent, Transform Rest );

	/// <summary>Each chain from the body outward.</summary>
	public List<Link[]> Chains { get; } = [];

	/// <summary>Bones below a loose one that aren't loose themselves, parents first.</summary>
	public List<Follower> Followers { get; } = [];

	/// <summary>The thighs, which lift an apron.</summary>
	public int ThighL = -1, ThighR = -1;

	static readonly ConcurrentDictionary<string, SpringRig> byModel = new( StringComparer.OrdinalIgnoreCase );

	public static void Register( string model, SpringRig rig )
	{
		if ( rig.Chains.Count == 0 ) byModel.TryRemove( model, out _ );
		else byModel[model] = rig;
	}

	public static SpringRig Find( Model model )
	{
		if ( model is null ) return null;
		if ( model.ResourcePath is { } path && byModel.TryGetValue( path, out var rig ) ) return rig;
		return model.Name is { } name && byModel.TryGetValue( name, out rig ) ? rig : null;
	}

	/// <param name="remap">Model bone per Unity bone, -1 for those left out.</param>
	/// <param name="parents">Parent per model bone.</param>
	/// <param name="bind">Model-space bind pose per model bone.</param>
	public static SpringRig Build( CharacterAssembler assembler, int[] remap, IReadOnlyList<int> parents, IReadOnlyList<Transform> bind )
	{
		var bones = assembler.Bones;
		var rig = new SpringRig { ThighL = Model( "j_thigh_l" ), ThighR = Model( "j_thigh_r" ) };
		int Model( string name ) => assembler.FindBone( name ) is >= 0 and var i ? remap[i] : -1;
		bool Loose( int i ) => i >= 0 && MotionSet.IsLoose( bones[i].Name, assembler.Motions[bones[i].Prefab] );
		var swung = new bool[bind.Count];
		for ( int i = 0; i < bones.Count; i++ )
		{
			// A loose bone below another swings with it if it is the first, and otherwise only hangs from it.
			if ( remap[i] < 0 || !Loose( i ) || Loose( bones[i].Parent ) ) continue;
			var chain = new List<Link>();
			for ( int bone = i; bone >= 0 && remap[bone] >= 0; )
			{
				var spring = assembler.Motions[bones[bone].Prefab]?.Springs.GetValueOrDefault( bones[bone].Name ) ?? MotionSet.Spring.Default;
				int next = bones.FindIndex( b => b.Parent == bone && b.Name.StartsWith( "j_osg", StringComparison.Ordinal ) );
				var world = bones[bone].World;
				N.Matrix4x4.Decompose( world, out var scale, out var rotation, out _ );
				int model = remap[bone];
				swung[model] = true;
				chain.Add( new Link
				{
					Bone = model,
					Parent = parents[model],
					Rest = bind[parents[model]].ToLocal( bind[model] ),
					// The model's bones all rest facing forward, so the bone's own frame is the model's.
					Axis = CharacterModel.Convert( N.Vector3.Transform( spring.Axis, rotation ) ),
					Length = (next >= 0 ? N.Vector3.Distance( world.Translation, bones[next].World.Translation ) : spring.Axis.Length() * scale.X) * CharacterModel.Scale,
					Stiffness = spring.Stiffness,
					Drag = spring.Drag,
					Force = CharacterModel.Convert( spring.Force ),
					Size = scale.X,
					Apron = bones[bone].Name == "j_osg_apron_a",
				} );
				bone = next;
			}
			chain.RemoveAll( l => l.Axis.IsNearZeroLength || l.Length <= 0 );
			if ( chain.Count > 0 ) rig.Chains.Add( [.. chain] );
		}
		// The rest of what hangs from a loose bone goes where it goes.
		var follows = new bool[bind.Count];
		for ( int m = 0; m < bind.Count; m++ )
		{
			if ( swung[m] || parents[m] < 0 || !(swung[parents[m]] || follows[parents[m]]) ) continue;
			follows[m] = true;
			rig.Followers.Add( new( m, parents[m], bind[parents[m]].ToLocal( bind[m] ) ) );
		}
		return rig;
	}
}

/// <summary>
/// Swings a character's hair, skirt, ears and tail behind the body the way the game does: each loose bone's tip keeps
/// moving as it was, is pulled toward where the bone would rest, and held at the bone's length. The bones that an
/// animation moves itself are left to it.
/// </summary>
[Title( "Kemono Friends 3 Spring Bones" )]
[Category( "Kemono Friends 3" )]
[Icon( "air" )]
public sealed class Kf3SpringBones : Component
{
	/// <summary>The game steps them once a frame.</summary>
	const float Step = 1f / 60;
	const int MaxSteps = 4;
	/// <summary>Meters to inches: the game's forces move points in meters.</summary>
	const float Meters = 39.3701f;
	/// <summary>A chain that moves further than this in a step was moved, not swung, and starts over, in meters.</summary>
	const float Teleport = 0.1f;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>Turns the simulation off, leaving the bones as animated.</summary>
	[Property] public bool Simulate { get; set; } = true;

	struct State
	{
		public Vector3 Tip, Previous;
		public Rotation Turn;
	}

	Model model;
	SpringRig rig;
	BoneCollection.Bone[] bones;
	State[][] states;
	Vector3[] roots;
	Transform[] pose, modelPose;
	float[] modelScale;
	bool[] posed, modelKnown;
	Transform basis;
	float accumulated;
	bool initialized;

	protected override void OnEnabled() => initialized = false;

	/// <summary>Starts the chains over from the current pose.</summary>
	internal void Restart() => initialized = false;

	/// <summary>Called by <see cref="Kf3SpringSystem"/> once a frame, after animation has placed the bones.</summary>
	internal void Tick( float delta )
	{
		if ( !Simulate || !Renderer.IsValid() || Renderer.Model is not { } current ) return;
		if ( current != model || modelKnown is null )
		{
			model = current;
			rig = SpringRig.Find( current );
			bones = current.Bones.AllBones.ToArray();
			pose = new Transform[bones.Length];
			posed = new bool[bones.Length];
			modelPose = new Transform[bones.Length];
			modelScale = new float[bones.Length];
			modelKnown = new bool[bones.Length];
			initialized = false;
		}
		if ( rig is null ) return;

		Array.Clear( posed );
		Array.Clear( modelKnown );
		float scale = Renderer.WorldScale.x;
		basis = Renderer.WorldTransform.WithScale( scale );

		// A copy bone-merged onto another body of the same model takes that body's swing instead of swinging on its own.
		if ( Renderer.BoneMergeTarget is { } target && target.Model == current
			&& target.GetComponent<Kf3SpringBones>() is { Active: true, posed: not null } source && source.model == current )
		{
			for ( int i = 0; i < bones.Length; i++ )
				if ( source.posed[i] ) Set( i, source.pose[i] );
			return;
		}

		if ( !initialized )
		{
			states = rig.Chains.Select( c => new State[c.Length] ).ToArray();
			roots = new Vector3[rig.Chains.Count];
			accumulated = 0;
		}
		accumulated = Math.Min( accumulated + delta, Step * MaxSteps );
		int steps = (int)(accumulated / Step);
		accumulated -= steps * Step;

		for ( int c = 0; c < rig.Chains.Count; c++ )
		{
			var chain = rig.Chains[c];
			var state = states[c];
			// Parts can be hidden by scaling their bones to nothing: their chains stay hidden with them.
			if ( Hidden( chain[0].Parent ) ) continue;
			var parent = Read( chain[0].Parent );
			var root = parent.PointToWorld( chain[0].Rest.Position );
			float size = parent.Scale.x;

			// An animation that turns the first bone away from its rest has the whole chain.
			var animated = Read( chain[0].Bone );
			bool loose = (parent.Rotation * chain[0].Rest.Rotation).Distance( animated.Rotation ) < 0.5f;
			bool jumped = !initialized || (root - roots[c]).Length > Teleport * Meters * chain[0].Size * size * Math.Max( steps, 1 );
			if ( !loose || jumped )
			{
				for ( int i = 0; i < chain.Length; i++ )
				{
					var bone = Read( chain[i].Bone );
					state[i].Tip = state[i].Previous = bone.Position + bone.Rotation * chain[i].Axis.Normal * chain[i].Length * size;
					state[i].Turn = bone.Rotation;
				}
				roots[c] = root;
				if ( !loose ) continue;
			}

			// Between steps the chain keeps its swing but moves with the body.
			if ( steps == 0 )
			{
				var shift = root - roots[c];
				for ( int i = 0; i < chain.Length; i++ ) { state[i].Tip += shift; state[i].Previous += shift; }
			}
			for ( int s = 0; s < steps; s++ )
				Solve( chain, state, parent.Rotation, Vector3.Lerp( roots[c], root, (s + 1f) / steps ), size );
			roots[c] = root;

			var self = root;
			for ( int i = 0; i < chain.Length; i++ )
			{
				Set( chain[i].Bone, new Transform( self, state[i].Turn, size ) );
				if ( i + 1 < chain.Length ) self += state[i].Turn * chain[i + 1].Rest.Position * size;
			}
		}
		initialized = true;

		foreach ( var follower in rig.Followers )
			if ( posed[follower.Parent] ) Set( follower.Bone, pose[follower.Parent].ToWorld( follower.Rest ) );
	}

	/// <summary>One frame of a chain, as the game's Osage.UpdateSpring does it.</summary>
	void Solve( SpringRig.Link[] chain, State[] state, Rotation parentRotation, Vector3 self, float size )
	{
		for ( int i = 0; i < chain.Length; i++ )
		{
			var link = chain[i];
			ref var s = ref state[i];
			var rest = parentRotation * link.Rest.Rotation;
			if ( link.Apron ) rest = Lifted( rest );

			float units = Meters * link.Size * size;
			var force = rest * link.Axis * link.Stiffness * units + (s.Previous - s.Tip) * link.Drag + link.Force * units;
			var next = s.Tip * 2 - s.Previous + force;
			float length = link.Length * size;
			next = self + (next - self).Normal * length;
			s.Previous = s.Tip;
			s.Tip = next;
			s.Turn = FromTo( rest * link.Axis.Normal, (next - self).Normal ) * rest;

			parentRotation = s.Turn;
			if ( i + 1 < chain.Length ) self += s.Turn * chain[i + 1].Rest.Position * size;
		}
	}

	/// <summary>An apron lies on the thighs: it rises by half of what the two of them do.</summary>
	Rotation Lifted( Rotation rest )
	{
		if ( rig.ThighL < 0 || rig.ThighR < 0 ) return rest;
		float Raised( int thigh )
		{
			var turned = ModelSpace( thigh ).Rotation * Vector3.Down;
			return Math.Max( MathF.Atan2( turned.x, -turned.z ) * 180 / MathF.PI, 0 );
		}
		float raised = (Raised( rig.ThighL ) + Raised( rig.ThighR )) / 2;
		return Rotation.FromAxis( basis.Rotation.Left, -raised ) * rest;
	}

	/// <summary>The rotation turning unit vector <paramref name="from"/> onto unit vector <paramref name="to"/>.</summary>
	static Rotation FromTo( Vector3 from, Vector3 to )
	{
		float k = Vector3.Dot( from, to ) + 1;
		if ( k < 1e-6f ) return Rotation.Identity;
		k += k;
		float s = MathF.Sqrt( k );
		var cross = Vector3.Cross( from, to );
		return new Rotation( cross.x / s, cross.y / s, cross.z / s, s * 0.5f );
	}

	/// <summary>A bone's world transform this frame, with its scale: one this component already placed, or the animated one.</summary>
	Transform Read( int bone )
	{
		if ( posed[bone] ) return pose[bone];
		var local = ModelSpace( bone );
		return basis.ToWorld( local.WithScale( modelScale[bone] ) );
	}

	/// <summary>
	/// A bone relative to the renderer, built up from each bone's pose relative to its parent. The engine's own world
	/// bones go through its scene model's transform, which can be a frame behind the game object here.
	/// </summary>
	Transform ModelSpace( int bone )
	{
		if ( modelKnown[bone] ) return modelPose[bone];
		var data = bones[bone];
		if ( !Renderer.TryGetBoneTransformLocal( data.Name, out var local ) ) local = data.LocalTransform;
		var result = data.Parent is { } parent ? ModelSpace( parent.Index ).WithScale( modelScale[parent.Index] ).ToWorld( local ) : local;
		modelScale[bone] = result.Scale.x;
		result = result.WithScale( 1 );
		modelPose[bone] = result;
		modelKnown[bone] = true;
		return result;
	}

	/// <summary>Whether the bone is scaled to (next to) nothing, as a hidden part is.</summary>
	bool Hidden( int bone )
	{
		ModelSpace( bone );
		return MathF.Abs( modelScale[bone] ) < 0.01f;
	}

	void Set( int bone, Transform world )
	{
		pose[bone] = world;
		posed[bone] = true;
		// Straight into this frame's pose, after animation placed it. An override (SetBoneTransform) would only apply at
		// the next animation pass, a frame behind the body.
		Renderer.SceneModel?.SetBoneWorldTransform( bone, world );
	}
}

/// <summary>
/// Gives every character model with loose bones a <see cref="Kf3SpringBones"/>, however it was spawned, and runs them
/// once the frame's animation has placed the bones.
/// </summary>
internal sealed class Kf3SpringSystem : GameObjectSystem<Kf3SpringSystem>
{
	TimeSince lastScan = 10;
	bool wasOn = true;

	public Kf3SpringSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 10, Update, "Kf3SpringBones" );
	}

	void Update()
	{
		// Back on, the chains start from the animated pose rather than from where they were left swinging.
		bool on = Kf3Settings.SpringBones;
		if ( on && !wasOn )
			foreach ( var springs in Scene.GetAllComponents<Kf3SpringBones>() ) springs.Restart();
		wasOn = on;
		if ( !on ) return;

		if ( lastScan > 0.5f )
		{
			lastScan = 0;
			foreach ( var renderer in Scene.GetAllComponents<SkinnedModelRenderer>().ToList() )
			{
				if ( SpringRig.Find( renderer.Model ) is null || renderer.GetComponent<Kf3SpringBones>( true ).IsValid() ) continue;
				var springs = renderer.AddComponent<Kf3SpringBones>();
				springs.Flags |= ComponentFlags.NotSaved;
				springs.Renderer = renderer;
			}
		}

		// Bodies first, then the copies bone-merged onto them, which take their swing.
		float delta = Time.Delta;
		var all = Scene.GetAllComponents<Kf3SpringBones>().Where( s => s.Active && s.Renderer.IsValid() ).ToList();
		foreach ( var springs in all.OrderBy( s => s.Renderer.BoneMergeTarget.IsValid() ) ) springs.Tick( delta );
	}
}
