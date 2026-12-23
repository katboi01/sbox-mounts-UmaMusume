using System.Text.RegularExpressions;

namespace UnrealEngine4;

/// <summary>
/// How far the joints of characters bend. The games never let go of theirs, so nearly all joints still have what the engine starts with:
/// 45 degrees in every direction. Here they bend like the part of the body that they belong to.
/// </summary>
internal sealed class JointLimits
{
	/// <summary>A bone in the space of the model.</summary>
	public readonly record struct Bone( string Name, int Parent, Transform Pose );

	enum Part { None, Spine, Neck, Head, Jaw, Clavicle, Shoulder, Elbow, Wrist, Palm, Finger, Thumb, Hip, Knee, Ankle, Toe, Eye, Ear, Loose, Rigid }

	/// <summary>Limbs that are bent further than this show by themselves which way they bend.</summary>
	const float ClearBend = 20;

	readonly Bone[] bones;
	readonly Part[] parts;
	readonly Vector3 forward = Vector3.Forward;

	public JointLimits( Bone[] bones )
	{
		this.bones = bones;
		parts = [.. bones.Select( b => PartOf( b.Name ) )];
		// Spiders have no neck to speak of, so their head can go by another name.
		int limbs = parts.Where( p => p is Part.Shoulder or Part.Elbow or Part.Wrist or Part.Palm or Part.Hip or Part.Knee or Part.Ankle ).Distinct().Count();
		IsCharacter = limbs > 1 || (limbs > 0 && parts.Contains( Part.Head ));
		if ( Across( Part.Hip ) is { } hips ) forward = Vector3.Cross( hips, Vector3.Up ).Normal;
		else if ( Across( Part.Shoulder ) is { } shoulders ) forward = Vector3.Cross( shoulders, Vector3.Up ).Normal;
	}

	/// <summary>Whether this is a character. Everything else keeps its limits.</summary>
	public bool IsCharacter { get; }

	/// <summary>Whether tools for poses move a bone, such as those of fingers. They leave bones with a body alone.</summary>
	public bool IsPosed( int bone ) => IsCharacter && parts[bone] is Part.Finger or Part.Thumb or Part.Jaw or Part.Eye;

	/// <summary>Joins two bodies, by the numbers of their bones. Returns false if nothing is known about the joint.</summary>
	/// <param name="hasBody">Whether a bone has a body.</param>
	public bool TryJoin( ModelBuilder builder, int childBody, int parentBody, int child, int parent, Vector3 anchor, Func<int, bool> hasBody )
	{
		var part = parts[child];
		var along = Along( child );
		var side = Side( child );
		// Spiders have legs that are built like arms.
		bool isArm = IsBelowChest( child ) && !IsSpider( child );
		switch ( part )
		{
			case Part.Spine: Ball( along, Lean( along, forward, 6 ), 18, 14 ); break;
			case Part.Neck: Ball( along, Lean( along, forward, 4 ), 14, 18 ); break;
			case Part.Head: Ball( along, Lean( along, forward, 8 ), 30, 40 ); break;
			case Part.Jaw: Hinge( forward, Vector3.Down, 20, 2 ); break;
			// Without a body for the upper arm, this one has all of it.
			case Part.Clavicle when !Next( child, Part.Shoulder, hasBody ): Ball( along, Lean( along, Vector3.Down, 15 ), 35, 20 ); break;
			case Part.Clavicle: Ball( along, along, 10, 8 ); break;
			// The cone can't be wider than this, so it faces out, forward and down: Arms hang at the side and reach forward and up.
			case Part.Shoulder when isArm: Ball( along, (side + forward * 0.8f + Vector3.Down * 0.2f).Normal, 85, 60 ); break;
			case Part.Shoulder: Ball( along, along, 40, 20 ); break;
			case Part.Elbow: Bend( isArm ? forward : Vector3.Down, 140 ); break;
			case Part.Wrist: Ball( along, along, 50, 45 ); break;
			case Part.Palm: Ball( along, along, 25, 15 ); break;
			case Part.Finger: Bend( Math.Abs( along.z ) < 0.7f ? Vector3.Down : -side, 85 ); break;
			case Part.Thumb: Ball( along, along, 25, 10 ); break;
			case Part.Hip: Ball( along, Lean( Lean( along, forward, 45 ), side, 10 ), 65, 25 ); break;
			case Part.Knee: Bend( -forward, 135 ); break;
			case Part.Ankle: Ball( along, along, 28, 15 ); break;
			case Part.Toe: Ball( along, along, 20, 5 ); break;
			case Part.Ear: Ball( along, along, 12, 5 ); break;
			case Part.Loose: Ball( along, along, 22, 10 ); break;
			case Part.Rigid or Part.Eye:
				var place = new Transform( anchor, Rotation.Identity );
				builder.AddFixedJoint( childBody, parentBody, bones[child].Pose.ToLocal( place ), bones[parent].Pose.ToLocal( place ) );
				break;
			default: return false;
		}
		return true;

		// Keeps the child within a cone. It can lean away from how the child rests, which lets it bend further to one side.
		void Ball( Vector3 rest, Vector3 center, float swing, float twist )
		{
			var parentFrame = new Transform( anchor, Around( center ) );
			var childFrame = new Transform( anchor, Rotation.FromToRotation( center, rest ) * parentFrame.Rotation );
			builder.AddBallJoint( childBody, parentBody, bones[child].Pose.ToLocal( childFrame ), bones[parent].Pose.ToLocal( parentFrame ) )
				.WithSwingLimit( swing ).WithTwistLimit( -twist, twist );
		}

		// Bends one way only. Angles towards it are negative.
		void Hinge( Vector3 direction, Vector3 flex, float max, float back )
		{
			var axis = Vector3.Cross( direction, flex ).Normal;
			var frame = new Transform( anchor, Rotation.LookAt( Vector3.Cross( flex, axis ).Normal, axis ) );
			builder.AddHingeJoint( childBody, parentBody, bones[child].Pose.ToLocal( frame ), bones[parent].Pose.ToLocal( frame ) ).WithTwistLimit( -max, back );
		}

		// Bends up to an angle between the bone and the one above, and back until they're straight.
		void Bend( Vector3 usual, float max )
		{
			var upper = bones[child].Parent < 0 ? along : Direction( bones[child].Parent, child, along );
			bool isClear = Vector3.GetAngle( upper, along ) > ClearBend;
			var flex = Across( isClear ? along : usual, upper );
			if ( flex.Length < 0.1f ) flex = Across( forward, upper );
			flex = flex.Normal;
			float bend = MathF.Atan2( along.Dot( flex ), along.Dot( upper ) ).RadianToDegree();
			Hinge( upper, flex, Math.Max( max - bend, 10 ), Math.Max( bend, 0 ) + 4 );
		}

		static Vector3 Across( Vector3 direction, Vector3 axis ) => direction - axis * direction.Dot( axis );
	}

	static Rotation Around( Vector3 axis ) => Rotation.LookAt( Vector3.Cross( axis, Math.Abs( axis.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal, axis );

	/// <summary>Turns a direction towards another.</summary>
	static Vector3 Lean( Vector3 direction, Vector3 towards, float degrees )
	{
		var axis = Vector3.Cross( direction, towards );
		return axis.Length < 0.01f ? direction : Rotation.FromAxis( axis.Normal, degrees ) * direction;
	}

	/// <summary>From the right one of a pair to the left one.</summary>
	Vector3? Across( Part part )
	{
		int left = Array.FindIndex( bones, b => PartOf( b.Name ) == part && SideOf( b.Name ) == 'l' );
		int right = Array.FindIndex( bones, b => PartOf( b.Name ) == part && SideOf( b.Name ) == 'r' );
		if ( left < 0 || right < 0 ) return null;
		var across = (bones[left].Pose.Position - bones[right].Pose.Position).WithZ( 0 );
		return across.Length > 0.1f ? across.Normal : null;
	}

	Vector3 Side( int bone )
	{
		var left = Vector3.Cross( Vector3.Up, forward );
		return SideOf( bones[bone].Name ) switch { 'l' => left, 'r' => -left, _ => bones[bone].Pose.Position.Dot( left ) < 0 ? -left : left };
	}

	bool IsBelowChest( int bone )
	{
		for ( ; bone >= 0; bone = bones[bone].Parent )
			if ( parts[bone] is Part.Spine or Part.Clavicle ) return true;
		return false;
	}

	bool IsSpider( int bone ) => spiderLeg.IsMatch( bones[bone].Name );

	bool Next( int bone, Part part, Func<int, bool> hasBody )
	{
		for ( int i = 0; i < bones.Length; i++ )
			if ( parts[i] == part && bones[i].Parent == bone && hasBody( i ) ) return true;
		return false;
	}

	/// <summary>Where a bone points: at the one that continues the limb, or at its furthest one.</summary>
	Vector3 Along( int bone )
	{
		Part[] next = parts[bone] switch
		{
			Part.Clavicle => [Part.Shoulder],
			Part.Shoulder => [Part.Elbow],
			Part.Elbow => [Part.Wrist],
			Part.Wrist or Part.Palm => [Part.Palm, Part.Finger],
			Part.Hip => [Part.Knee],
			Part.Knee => [Part.Ankle],
			Part.Ankle => [Part.Toe],
			Part.Spine => [Part.Spine, Part.Neck, Part.Head],
			Part.Neck => [Part.Neck, Part.Head],
			_ => []
		};
		var usual = parts[bone] is Part.Spine or Part.Neck or Part.Head ? Vector3.Up
			: bones[bone].Parent < 0 ? Vector3.Down : Direction( bones[bone].Parent, bone, Vector3.Down );
		if ( parts[bone] == Part.Head ) return usual;
		foreach ( var part in next )
			for ( int i = 0; i < bones.Length; i++ )
				if ( parts[i] == part && bones[i].Parent == bone ) return Direction( bone, i, usual );
		int furthest = -1;
		for ( int i = 0; i < bones.Length; i++ )
			if ( bones[i].Parent == bone && parts[i] != Part.Rigid && (furthest < 0 || Distance( i ) > Distance( furthest )) ) furthest = i;
		return furthest < 0 ? usual : Direction( bone, furthest, usual );

		float Distance( int other ) => bones[other].Pose.Position.Distance( bones[bone].Pose.Position );
	}

	Vector3 Direction( int from, int to, Vector3 otherwise )
	{
		var direction = bones[to].Pose.Position - bones[from].Pose.Position;
		return direction.Length > 0.05f ? direction.Normal : otherwise;
	}

	static readonly Regex spiderLeg = new( "^(front|mid|back)_[lr]_", RegexOptions.IgnoreCase );

	/// <summary>Things around names that don't tell what a bone is.</summary>
	static readonly Regex extras = new( @"_jnt\d*$|^(front|mid|back)_(?=[lr]_)|^(quickrigcharacter|scaled|c)_(?!jnt)", RegexOptions.IgnoreCase );

	static readonly Regex sideMark = new( @"^([lr])\d*_|_([lr])\d*$" );

	static string Clean( string name ) => extras.Replace( name, "" ).ToLowerInvariant();

	/// <summary>Either l, r or nothing.</summary>
	static char SideOf( string name )
	{
		var match = sideMark.Match( Clean( name ) );
		return !match.Success ? '\0' : match.Groups[1].Success ? match.Groups[1].Value[0] : match.Groups[2].Value[0];
	}

	static Part PartOf( string name )
	{
		name = Clean( name );
		bool isPaired = sideMark.IsMatch( name );
		name = sideMark.Replace( name, "" );
		// These only wobble. Bodies that hang from them would come off.
		if ( name.Contains( "jiggle" ) ) return Part.Rigid;
		if ( name.Contains( "tracking" ) ) return Part.None;
		var word = name.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_' );
		if ( isPaired )
		{
			var known = word switch
			{
				"clavicle" => Part.Clavicle,
				"shoulder" or "upperarm" => Part.Shoulder,
				"arm" when name == "arm" => Part.Shoulder,
				"elbow" or "lowerarm" => Part.Elbow,
				// Some hands have two of these.
				"wrist" when name != "wrist" => Part.Palm,
				"wrist" or "hand" => Part.Wrist,
				"curlpivota" or "curlpivotb" or "legc" or "leg2c" or "leg3c" => Part.Palm,
				"upperleg" or "thigh" => Part.Hip,
				"knee" or "calf" => Part.Knee,
				"ankle" or "foot" => Part.Ankle,
				"toe" or "toes" or "toes_all" or "ball" => Part.Toe,
				_ => Part.None
			};
			if ( known != Part.None ) return known;
			if ( word.StartsWith( "thumb" ) ) return Part.Thumb;
			if ( word.StartsWith( "index" ) || word.StartsWith( "middle" ) || word.StartsWith( "ring" ) || word.StartsWith( "pinky" ) ) return Part.Finger;
			if ( word is "shoulderpad" or "shouldershell" || word.Contains( "faceplate" ) || word.Contains( "faceshell" ) ) return Part.Rigid;
		}
		if ( word.StartsWith( "eye" ) || word.EndsWith( "lid" ) ) return Part.Eye;
		// Fringes would keep rubbing against the head.
		if ( word.StartsWith( "fronthair" ) ) return Part.Rigid;
		if ( word is "ear" or "eara" or "earb" or "earc" or "bunnyeara" or "bunnyearb" ) return Part.Ear;
		return word switch
		{
			"spine" or "mid" => Part.Spine,
			"neck" => Part.Neck,
			"head" => Part.Head,
			"jaw" or "exojaw" or "mouthlower" => Part.Jaw,
			"tie" or "hair" or "tail" or "earing" => Part.Loose,
			"hat" or "hatc" or "headphones" or "nose" or "bowtie" or "glassespivot" or "suncenter" or "tutu" or "mouthupper" or "mask" => Part.Rigid,
			_ when strand.IsMatch( word ) => Part.Loose,
			_ => Part.None
		};
	}

	static readonly Regex strand = new( "^(hair|tail)([a-h]|base)$" );
}
