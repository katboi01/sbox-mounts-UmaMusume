using System;

namespace UmaUnity.UmaMusume;

/// <summary>
/// Swings a character's hair, skirt, ribbons, tail and bust behind the body the way the game's CySpring does: each
/// bone's tip is a Verlet point pulled back toward where the animation holds it, slowed by drag, pulled down by gravity,
/// kept at the bone's length, pushed out of the body's colliders and held within the bone's angle limits. Steps at 60 Hz
/// like the game, in its units, and writes the result over the animated bones.
/// </summary>
[Title( "Uma Musume Spring Bones" )]
[Category( "Uma Musume" )]
[Icon( "air" )]
public sealed class UmaSpringBones : Component
{
	const float Step = 1f / 60;
	const int MaxSteps = 4;
	/// <summary>Unity meters to inches: the game's forces move points in meters.</summary>
	const float Meters = 39.3701f;
	/// <summary>A root that jumps further than this in a frame was moved, not swung: the chains start over.</summary>
	const float Teleport = 100;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>Turns the simulation off, leaving the bones as animated.</summary>
	[Property] public bool Simulate { get; set; } = true;

	/// <summary>Multiplies every bone's gravity, as the game's gravity rate does.</summary>
	[Property, Range( 0, 3 )] public float GravityRate { get; set; } = 1;

	struct State
	{
		public Vector3 Self, Target, PrevTarget;
		public Rotation Final;
	}

	Model model;
	SpringRig rig;
	BoneCollection.Bone[] bones;
	State[][] states;
	Transform[] pose, modelPose;
	float[] modelScale;
	bool[] posed, modelKnown;
	Transform basis;
	float accumulated;
	Vector3 lastHip;
	bool initialized;

	protected override void OnEnabled() => initialized = false;

	/// <summary>Starts the chains over from the current pose.</summary>
	internal void Restart() => initialized = false;

	/// <summary>Called by <see cref="UmaSpringSystem"/> once a frame, after animation has placed the bones.</summary>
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

		// A copy bone-merged onto another body of the same model, like an overlay layer, takes that body's swing this
		// frame instead of swinging on its own: merging alone would put it a frame behind.
		if ( Renderer.BoneMergeTarget is { } target && target.Model == current
			&& target.GetComponent<UmaSpringBones>() is { Active: true, posed: not null } source && source.model == current )
		{
			foreach ( var chain in rig.Chains )
			{
				if ( Hidden( chain[0].Parent ) ) continue;
				foreach ( var link in chain )
					if ( source.posed[link.Bone] ) Set( link.Bone, source.pose[link.Bone] );
			}
			foreach ( var follower in rig.Followers )
				if ( posed[follower.Parent] && source.posed[follower.Bone] ) Set( follower.Bone, source.pose[follower.Bone] );
			return;
		}

		if ( !initialized ) Reset();

		var hip = rig.Hip >= 0 ? Read( rig.Hip ).Position : WorldPosition;
		if ( (hip - lastHip).Length > Teleport * scale ) Reset();

		accumulated = Math.Min( accumulated + delta, Step * MaxSteps );
		int steps = 0;
		while ( accumulated >= Step )
		{
			accumulated -= Step;
			steps++;
		}
		float hipMove = steps > 0 ? (hip - lastHip).Length / steps / (Meters * scale) : 0;
		lastHip = hip;
		float moveRate = MoveRate( hipMove );

		for ( int c = 0; c < rig.Chains.Count; c++ )
		{
			var chain = rig.Chains[c];
			var state = states[c];
			// Parts can be hidden by scaling their bones to nothing: their chains stay hidden with them.
			if ( Hidden( chain[0].Parent ) ) continue;
			var panel = rig.Panels[c];
			for ( int s = 0; s < steps; s++ ) Solve( chain, state, moveRate, panel );
			if ( steps == 0 ) Follow( chain, state );
			Write( chain, state );
		}

		foreach ( var follower in rig.Followers )
		{
			if ( !posed[follower.Parent] ) continue;
			Set( follower.Bone, pose[follower.Parent].ToWorld( follower.Local.WithScale( 1 ) ) );
		}

	}

	/// <summary>The game's hip move rate: 1 while the hips barely move, falling to 0 as they move fast.</summary>
	float MoveRate( float hipMove )
	{
		if ( !rig.HipMove ) return -1;
		if ( rig.HipMoveDistance >= hipMove ) return 1;
		if ( hipMove <= rig.HipMoveMaxDistance )
			return 1 - (rig.HipMoveMaxDistance - hipMove) / (rig.HipMoveMaxDistance - rig.HipMoveDistance);
		return 0;
	}

	void Reset()
	{
		states = new State[rig.Chains.Count][];
		for ( int c = 0; c < rig.Chains.Count; c++ )
		{
			var chain = rig.Chains[c];
			var state = states[c] = new State[chain.Length];
			var parent = Read( chain[0].Parent );
			float scale = parent.Scale.x;
			var self = parent.PointToWorld( chain[0].InitOffset );
			var rotation = parent.Rotation;
			for ( int i = 0; i < chain.Length; i++ )
			{
				var link = chain[i];
				rotation *= link.InitLocal;
				var target = self + rotation * link.Axis * link.Length * scale;
				state[i] = new State { Self = self, Target = target, PrevTarget = target, Final = rotation };
				self = target;
			}
		}
		lastHip = rig.Hip >= 0 ? Read( rig.Hip ).Position : WorldPosition;
		accumulated = 0;
		initialized = true;
	}

	/// <summary>One 60 Hz step of a chain, as CySpringSolver.SolveChain and SolveBone do it.</summary>
	void Solve( SpringRig.Link[] chain, State[] state, float moveRate, SpringRig.Panel panel )
	{
		var parent = Read( chain[0].Parent );
		var parentRotation = parent.Rotation;
		// The chain is as big as the bone it hangs from, which may be scaled apart from the rest of the body.
		float scale = parent.Scale.x;
		var self = parent.PointToWorld( chain[0].InitOffset );
		float units = Meters * scale;
		bool kneePlane = panel is not null && KneePlane( chain, panel, parentRotation, self, scale, out kneeNormal );
		var kneeOrigin = self;

		for ( int i = 0; i < chain.Length; i++ )
		{
			var link = chain[i];
			ref var s = ref state[i];
			s.Self = self;
			var rest = parentRotation * link.InitLocal;
			float length = link.Length * scale;
			if ( !link.Simulate )
			{
				s.Final = rest;
				s.Target = self + rest * link.Axis * length;
				s.PrevTarget = s.Target;
				parentRotation = s.Final;
				self = s.Target;
				continue;
			}

			// Velocity as the game keeps it: previous minus current.
			var velocity = s.PrevTarget - s.Target;
			s.PrevTarget = s.Target;
			var aim = rest * link.Axis;

			float stiffness = link.Stiffness / 1000 / 30;
			float drag = link.Drag / 100 / 30;
			float gravity = GravityRate * link.Gravity / 10000 / 30;
			var force = aim * stiffness * units + velocity * drag + Vector3.Down * gravity * units;
			var p = s.Target - velocity + force * 1.5f;

			// Pulled back toward the rest pose when the hips move fast, so the chains don't trail behind a run.
			float springRate = 1;
			if ( moveRate >= 0 ) springRate = (1 - link.MoveSpringApplyRate) * moveRate + link.MoveSpringApplyRate;
			springRate = MathF.Sqrt( springRate );
			if ( springRate < 1 )
			{
				var restTip = self + aim * length;
				p = (p - restTip) * springRate + restTip;
			}

			p = self + (p - self).Normal * length;
			p = Collide( link, p, self, length, scale );

			// A skirt panel stays in front of the plane its legs open it to.
			if ( kneePlane )
			{
				float radius = link.CollisionRadius * scale;
				float h = Vector3.Dot( p - kneeOrigin, kneeNormal );
				if ( h < radius ) p = self + (p + kneeNormal * (radius - h) - self).Normal * length;
			}

			var direction = (p - self).Normal;
			var final = FromTo( aim, direction ) * rest;
			if ( link.IsLimit )
			{
				final = Limit( link, rest, final );
				p = self + final * link.Axis * length;
			}
			s.Final = final;
			s.Target = p;

			parentRotation = final;
			self = p;
		}
	}

	Vector3 kneeNormal;

	/// <summary>
	/// A skirt panel's knee plane, as CySpringSolver.ApplyKneePlane makes it: the panel opens about its root by the
	/// largest angle any checked knee or ankle needs to stay outside it, and its bones keep in front of the opened plane.
	/// Worked in Unity's axes, which the model mirrors, so each turn goes the way the game's does.
	/// </summary>
	bool KneePlane( SpringRig.Link[] chain, SpringRig.Panel panel, Rotation parentRotation, Vector3 root, float scale, out Vector3 normal )
	{
		normal = default;
		var legs = rig.SkirtLegs;
		var rest = parentRotation * chain[0].InitLocal;
		// The panel at rest: its root, its first child, its face (the bone's Unity up) and the axis it opens about (Unity left).
		var child = Unity( root + rest * chain[1].InitOffset * scale );
		var up = Unity( rest * Vector3.Up );
		var axis = Unity( rest * Vector3.Left );
		var origin = Unity( root );
		var center = Unity( Read( legs.Center ).Position );

		float evaluation = -360;
		void Joint( int bone, float radius )
		{
			if ( bone < 0 || Hidden( bone ) ) return;
			var joint = Read( bone );
			EvaluateJoint( ref evaluation, up, axis, origin, child, Unity( joint.Position ), radius * joint.Scale.x, legs.InfluenceAngle, legs.InfluenceMaxAngle, center );
		}
		if ( panel.Left ) { Joint( legs.KneeL, legs.KneeRadius ); Joint( legs.AnkleL, legs.AnkleRadius ); }
		if ( panel.Right ) { Joint( legs.KneeR, legs.KneeRadius ); Joint( legs.AnkleR, legs.AnkleRadius ); }
		if ( !(evaluation > -360) ) return false;

		var turned = System.Numerics.Vector3.Transform( up, AxisAngle( axis, evaluation - panel.OffsetAngle ) );
		normal = new Vector3( turned.Z, -turned.X, turned.Y );
		return true;
	}

	/// <summary>An s&amp;box vector in Unity's axes (the inverse of the model's (z, -x, y)), keeping its units.</summary>
	static System.Numerics.Vector3 Unity( Vector3 v ) => new( -v.y, v.z, v.x );

	static System.Numerics.Quaternion AxisAngle( System.Numerics.Vector3 axis, float degrees )
	{
		float half = degrees * MathF.PI / 360;
		float sin = MathF.Sin( half );
		return new System.Numerics.Quaternion( axis.X * sin, axis.Y * sin, axis.Z * sin, MathF.Cos( half ) );
	}

	/// <summary>
	/// CySpringSolver.EvaluateJoint: raises <paramref name="evaluation"/> to the angle that opens the panel until the
	/// joint's sphere touches it, weighted down for a joint far round the hips from the panel. A joint behind the panel
	/// gives a negative angle.
	/// </summary>
	static void EvaluateJoint( ref float evaluation, System.Numerics.Vector3 n, System.Numerics.Vector3 a, System.Numerics.Vector3 root,
		System.Numerics.Vector3 child, System.Numerics.Vector3 joint, float radius, float influenceAngle, float influenceMaxAngle, System.Numerics.Vector3 center )
	{
		const float Epsilon = 1.1920929e-07f;
		var d = joint - root;
		float height = System.Numerics.Vector3.Dot( joint - child, n ) + radius;

		float distSq = d.LengthSquared();
		float dist = MathF.Sqrt( distSq );
		float tangent = MathF.Sqrt( distSq - radius * radius );
		float along = tangent / dist * tangent;
		float side = radius / dist * tangent;
		var e = System.Numerics.Vector3.Cross( a, d );
		float eLength = e.Length();

		var panel = child - root;
		var direction = panel / panel.Length();
		float proj = System.Numerics.Vector3.Dot( d / dist * along + e / eLength * side, direction );

		float angle;
		var v = proj * direction + height * n;
		float vLength = v.Length();
		if ( vLength < Epsilon ) angle = 0;
		else angle = (float)(Math.Acos( System.Numerics.Vector3.Dot( v, direction ) / vLength ) * 180 / Math.PI);

		if ( height < 0 ) angle = -angle;
		else
		{
			var turned = System.Numerics.Vector3.Transform( panel, AxisAngle( a, angle ) );
			var toJoint = joint - center;
			var toPanel = turned + root - center;
			float cos = System.Numerics.Vector3.Dot( toPanel / toPanel.Length(), toJoint / toJoint.Length() );
			float influence = (float)(Math.Acos( cos ) * 180 / Math.PI);
			if ( influence > influenceMaxAngle )
			{
				if ( evaluation < 0 ) evaluation = 0;
				return;
			}
			if ( influence > influenceAngle ) angle *= 1 - (influence - influenceAngle) / (influenceMaxAngle - influenceAngle);
		}

		if ( angle > evaluation ) evaluation = angle;
	}

	/// <summary>Between steps the chain keeps its swing but moves with the body.</summary>
	void Follow( SpringRig.Link[] chain, State[] state )
	{
		var parent = Read( chain[0].Parent );
		var self = parent.PointToWorld( chain[0].InitOffset );
		var shift = self - state[0].Self;
		for ( int i = 0; i < chain.Length; i++ )
		{
			state[i].Self += shift;
			state[i].Target += shift;
			state[i].PrevTarget += shift;
		}
	}

	void Write( SpringRig.Link[] chain, State[] state )
	{
		float scale = Read( chain[0].Parent ).Scale.x;
		for ( int i = 0; i < chain.Length; i++ )
			Set( chain[i].Bone, new Transform( state[i].Self, state[i].Final, scale ) );
	}

	/// <summary>Pushes the tip out of (or for an inner sphere, back into) each of the bone's colliders.</summary>
	Vector3 Collide( SpringRig.Link link, Vector3 p, Vector3 self, float length, float scale )
	{
		foreach ( var index in link.Colliders )
		{
			var c = rig.Colliders[index];
			float linkRadius = link.CollisionRadius * scale;
			if ( c.Type == 3 )
			{
				var normal = basis.Rotation * c.Normal;
				var origin = basis.PointToWorld( c.Normal * c.Distance );
				float d = Vector3.Dot( p - origin, normal );
				if ( d <= linkRadius )
					p = self + (p + normal * (linkRadius - d) - self).Normal * length;
				continue;
			}

			var bone = Read( c.Bone );
			float colliderRadius = c.Radius * bone.Scale.x;
			float r = colliderRadius + linkRadius;
			var a = bone.PointToWorld( c.A );
			if ( c.Type == 0 )
			{
				var offset = p - a;
				float distance = offset.Length;
				if ( !c.Inner && distance <= r && distance > 0 )
					p = self + (a + offset / distance * r - self).Normal * length;
				else if ( c.Inner && distance >= (colliderRadius - linkRadius) && distance > 0 )
					p = self + (a + offset / distance * (colliderRadius - linkRadius) - self).Normal * length;
				continue;
			}

			// Capsule: out from the nearest point on its segment, or off an end cap.
			var b = bone.PointToWorld( c.B );
			var ab = b - a;
			float abLength = ab.Length;
			if ( abLength <= 0 ) continue;
			var axis = ab / abLength;
			var ap = p - a;
			float t = Vector3.Dot( ap, axis );
			if ( t >= 0 && t < abLength )
			{
				var closest = a + axis * t;
				var out_ = p - closest;
				float d = out_.Length;
				if ( d < r && d > 0 )
				{
					p = self + (closest + out_ / d * r - self).Normal * length;
					continue;
				}
			}
			if ( ap.LengthSquared <= r * r && ap.Length > 0 ) p = a + ap.Normal * r;
			else if ( (p - b).LengthSquared <= r * r && (p - b).Length > 0 ) p = b + (p - b).Normal * r;
		}
		return p;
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

	/// <summary>
	/// Clamps the bone's turn from its rest pose to its limits. The game keeps them as Unity Euler angles in the bone's
	/// own frame, so the turn goes into Unity's axes and back: the model's bones look down Unity's Z with Unity's Y up,
	/// mirrored into s&amp;box, which also reverses which way each turn goes.
	/// </summary>
	static Rotation Limit( SpringRig.Link link, Rotation rest, Rotation final )
	{
		var local = rest.Inverse * final;
		// s&box local (forward, left, up) are Unity's (Z, -X, Y); a mirror reverses the turn.
		float ux = local.y, uy = -local.z, uz = -local.x, uw = local.w;

		ToEuler( ux, uy, uz, uw, out float e0, out float e1, out float e2 );
		e0 = Clamp( Wrap( e0 ), link.LimitMin.x, link.LimitMax.x );
		e1 = Clamp( Wrap( e1 ), link.LimitMin.y, link.LimitMax.y );
		e2 = Clamp( Wrap( e2 ), link.LimitMin.z, link.LimitMax.z );

		Half( e2, out float s2, out float c2 );
		Half( e0, out float s0, out float c0 );
		Half( e1, out float s1, out float c1 );
		float a = s1 * c0, b = s1 * s0, c = c1 * c0, d = c1 * s0;
		ux = d * c2 + a * s2;
		uy = a * c2 - d * s2;
		uz = c * s2 - b * c2;
		uw = c * c2 + b * s2;

		return rest * new Rotation( -uz, ux, -uy, uw );

		static float Wrap( float degrees )
		{
			float wrapped = (degrees + 360) % 360;
			return wrapped > 180 ? wrapped - 360 : wrapped;
		}
		static float Clamp( float value, float min, float max ) => value < -min ? -min : value > max ? max : value;
		static void Half( float degrees, out float sin, out float cos )
		{
			float half = degrees * MathF.PI / 360;
			sin = MathF.Sin( half );
			cos = MathF.Cos( half );
		}
	}

	/// <summary>Unity's quaternion-to-Euler (degrees): X from asin, Y and Z from atan2.</summary>
	static void ToEuler( float x, float y, float z, float w, out float e0, out float e1, out float e2 )
	{
		float zz2 = 2 * z * z, yy2 = 2 * y * y, xx2 = 2 * x * x;
		float m00 = 1 - yy2 - zz2;
		float wz2 = 2 * w * z, xy2 = 2 * x * y;
		float m01 = xy2 - wz2;
		float s = 2 * z * y - 2 * w * x;
		float r0, r1, r2;
		if ( MathF.Abs( 1 - s ) < 1.1920929e-07f )
		{
			r0 = MathF.PI / 2; r1 = 0; r2 = MathF.Atan2( m01, m00 );
		}
		else if ( MathF.Abs( -1 - s ) < 1.1920929e-07f )
		{
			r0 = -MathF.PI / 2; r1 = 0; r2 = MathF.Atan2( m01, m00 );
		}
		else
		{
			r0 = MathF.Asin( Math.Clamp( -s, -1, 1 ) );
			r1 = MathF.Atan2( 2 * w * y + 2 * z * x, 1 - xx2 - yy2 );
			r2 = MathF.Atan2( xy2 + wz2, 1 - xx2 - zz2 );
		}
		e0 = r0 * 180 / MathF.PI;
		e1 = r1 * 180 / MathF.PI;
		e2 = r2 * 180 / MathF.PI;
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
	/// bones and overrides go through its scene model's transform, which can be a frame behind the game object here;
	/// working from the model's space, through one transform both ways, keeps the two in step.
	/// </summary>
	Transform ModelSpace( int bone )
	{
		if ( modelKnown[bone] ) return modelPose[bone];
		var data = bones[bone];
		if ( !Renderer.TryGetBoneTransformLocal( data.Name, out var local ) ) local = data.LocalTransform;
		// Composed with scale, for bodies that show only one part: one shrinks its root to nothing and scales the part it keeps back up,
		// moving that part's offsets with it. The pose is kept unscaled and the scale beside it.
		var result = data.Parent is { } parent ? ModelSpace( parent.Index ).WithScale( modelScale[parent.Index] ).ToWorld( local ) : local;
		modelScale[bone] = result.Scale.x;
		result = result.WithScale( 1 );
		modelPose[bone] = result;
		modelKnown[bone] = true;
		return result;
	}

	/// <summary>
	/// Whether the bone is scaled to (next to) nothing, as a hidden part is, at 0.001. Only for bones this
	/// component doesn't write: a written bone's local scale is measured against what was written over it last frame.
	/// </summary>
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
/// Gives every character model with spring bones an <see cref="UmaSpringBones"/>, however it was spawned, and runs them
/// once the frame's animation has placed the bones.
/// </summary>
internal sealed class UmaSpringSystem : GameObjectSystem<UmaSpringSystem>
{
	TimeSince lastScan = 10;
	bool wasOn = true;

	public UmaSpringSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 10, Update, "UmaSpringBones" );
	}

	void Update()
	{
		// Off, the bones keep the pose animation gives them each frame. Back on, the chains start from that pose rather
		// than from where they were left swinging.
		bool on = UmaSettings.SpringBones;
		if ( on && !wasOn )
			foreach ( var springs in Scene.GetAllComponents<UmaSpringBones>() ) springs.Restart();
		wasOn = on;
		if ( !on ) return;

		if ( lastScan > 0.5f )
		{
			lastScan = 0;
			foreach ( var renderer in Scene.GetAllComponents<SkinnedModelRenderer>() )
			{
				if ( SpringRig.Find( renderer.Model ) is null ) continue;
				if ( renderer.GetComponent<UmaSpringBones>( true ).IsValid() ) continue;
				var springs = renderer.AddComponent<UmaSpringBones>();
				springs.Flags |= ComponentFlags.NotSaved;
				springs.Renderer = renderer;
			}
		}

		// Bodies first, then the copies bone-merged onto them, which take their swing.
		float delta = Time.Delta;
		var all = Scene.GetAllComponents<UmaSpringBones>().Where( s => s.Active ).ToList();
		foreach ( var springs in all )
			if ( !springs.Renderer.IsValid() || !springs.Renderer.BoneMergeTarget.IsValid() ) springs.Tick( delta );
		foreach ( var springs in all )
			if ( springs.Renderer.IsValid() && springs.Renderer.BoneMergeTarget.IsValid() ) springs.Tick( delta );
	}
}
