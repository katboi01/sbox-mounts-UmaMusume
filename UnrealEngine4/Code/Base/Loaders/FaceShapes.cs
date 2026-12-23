namespace UnrealEngine4;

/// <summary>
/// Expressions for the sandbox's face poser. The games move faces with bones and have no shapes for them, so these are made from what the
/// face looks like with its jaw, lids, brows and lips turned. They have the names that the poser looks for.
/// </summary>
internal sealed class FaceShapes
{
	const float JawAngle = 24, JawSideAngle = 7;
	const float SkinGap = 34, SkinBulge = 0.03f;
	const float SmallestGap = 4, WideAngle = 14, TiltAngle = 16;

	/// <summary>Where lids meet, from the lower one to the upper one.</summary>
	const float Meeting = 0.25f;

	/// <summary>The edge of a lid is where only a few of its vertices are further.</summary>
	const float EdgeShare = 0.03f;

	static readonly string[] jaws = ["jaw", "exojaw", "exojaw2", "jawouter", "jawinner", "innerjaw", "inner_jaw", "jaw1", "jawlower", "mouthlower", "teeth_lower", "teethlower", "lowerteeth", "jaw_jiggle"];
	static readonly string[] upperLids = ["upperlid", "uppereyelid", "eyelid_upper", "upper_eye"];
	static readonly string[] lowerLids = ["lowerlid", "lowereyelid", "eyelid_lower", "lower_eye", "rower_eye"];
	static readonly string[] brows = ["brow", "eyebrow", "browmid"];
	static readonly string[] corners = ["cornerlip", "lipscorner"];
	static readonly string[] upperLips = ["upperlipa", "upperlipb", "lipsupper"];
	static readonly string[] lowerLips = ["lowerlipa", "lowerlipb", "lipslower"];

	/// <summary>How a bone and all that hangs from it moves, in the space of the model.</summary>
	readonly record struct Motion( Vector3 Pivot, Rotation Turn, Vector3 Shift )
	{
		public Vector3 Move( Vector3 point ) => Pivot + Turn * (point - Pivot) + Shift;
	}

	readonly (string Name, string Side)[] names;
	readonly int[] parents;
	readonly Transform[] poses;
	readonly List<SkinnedVertex[]> meshes;
	readonly Rotation front = Rotation.Identity;
	readonly List<(string Name, Motion?[] Bones)> shapes = [];

	/// <param name="bones">The names of the bones in the game.</param>
	public FaceShapes( string[] bones, int[] parents, Transform[] poses, List<SkinnedVertex[]> meshes )
	{
		names = [.. bones.Select( CharacterBones.Split )];
		this.parents = parents;
		this.poses = poses;
		this.meshes = meshes;
		int left = Find( "L", "eye" ), right = Find( "R", "eye" );
		float width = 0;
		if ( left >= 0 && right >= 0 )
		{
			var across = (poses[left].Position - poses[right].Position).WithZ( 0 );
			width = across.Length;
			if ( width > 0.1f ) front = Rotation.LookAt( Vector3.Cross( across, Vector3.Up ) );
		}
		AddJaw();
		foreach ( var side in new[] { "L", "R" } )
		{
			AddLids( side );
			if ( width > 0.1f ) AddBrow( side, width );
			AddLips( side );
		}
	}

	/// <summary>Adds what the expressions change about a mesh.</summary>
	public void AddTo( Mesh mesh, SkinnedVertex[] vertices )
	{
		foreach ( var (name, motions) in shapes )
		{
			var deltas = new List<MorphDelta>();
			for ( int i = 0; i < vertices.Length; i++ )
			{
				Vector3 moved = default, turned = default;
				for ( int j = 0; j < 4; j++ )
				{
					var (bone, weight) = Skin( vertices[i], j );
					if ( weight == 0 || motions[bone] is not { } motion ) continue;
					moved += (motion.Move( vertices[i].Position ) - vertices[i].Position) * weight;
					turned += (motion.Turn * vertices[i].Normal - vertices[i].Normal) * weight;
				}
				if ( moved.LengthSquared > 1e-8f || turned.LengthSquared > 1e-6f ) deltas.Add( new( i, moved, turned ) );
			}
			if ( deltas.Count > 0 ) mesh.AddMorph( name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan( deltas ) );
		}
	}

	static (int Bone, float Weight) Skin( SkinnedVertex vertex, int i )
	{
		Color32 bones = vertex.BlendIndices, weights = vertex.BlendWeights;
		return i switch { 0 => (bones.r, weights.r / 255f), 1 => (bones.g, weights.g / 255f), 2 => (bones.b, weights.b / 255f), _ => (bones.a, weights.a / 255f) };
	}

	void AddJaw()
	{
		int main = -1;
		foreach ( var jaw in jaws )
			if ( main < 0 ) main = Find( "", jaw );
		if ( main < 0 ) return;
		// Shells around the jaw are bones of their own at times, and go along with it.
		var pivot = poses[main].Position;
		int[] all = [.. Enumerable.Range( 0, names.Length ).Where( i => names[i].Side == "" && jaws.Contains( names[i].Name ) )];
		Add( "jawOpen", all.Select( i => (i, new Motion( pivot, Turn( Rotation.FromPitch( JawAngle ) ), default )) ) );
		Add( "jawLeft", all.Select( i => (i, new Motion( pivot, Turn( Rotation.FromYaw( JawSideAngle ) ), default )) ) );
		Add( "jawRight", all.Select( i => (i, new Motion( pivot, Turn( Rotation.FromYaw( -JawSideAngle ) ), default )) ) );
	}

	/// <summary>Lids are shells around the eye, which they turn about.</summary>
	void AddLids( string side )
	{
		int eye = Find( side, "eye" ), upper = Find( side, upperLids ), lower = Find( side, lowerLids );
		if ( eye < 0 || upper < 0 ) return;
		var pivot = poses[eye].Position;
		if ( Edge( upper, pivot, isUpper: true ) is not { } edge ) return;
		var (top, hold) = edge;
		float? bottom = null;
		float lowerHold = 1;
		if ( lower >= 0 && Edge( lower, pivot, isUpper: false ) is { } other ) (bottom, lowerHold) = other;
		float gap = Math.Clamp( top - (bottom ?? top - 45), 0, 90 );
		// Folds of skin hide where the opening starts. They also stretch less than they should, so the eye would poke through.
		bool isSkin = hold < 0.8f;
		if ( isSkin ) gap = Math.Max( gap, SkinGap );
		var bulge = isSkin ? front * Vector3.Forward * poses[eye].Position.Distance( poses[Find( side == "L" ? "R" : "L", "eye" ) is >= 0 and var next ? next : eye].Position ) * SkinBulge : default;
		float down = gap * (bottom is null ? 1 : 1 - Meeting), up = gap * Meeting;

		if ( gap > SmallestGap )
		{
			Add( $"eyeBlink_{side}", Lids( down, up ) );
			Add( $"eyeSquint_{side}", Lids( down * 0.4f, up * 1.6f ) );
		}
		Add( $"eyeWide_{side}", Lids( -WideAngle, -WideAngle / 3 ) );
		// Without brows, slanted lids tell how someone feels.
		if ( Find( side, brows ) >= 0 ) return;
		Add( $"browDown_{side}", Slanted( TiltAngle, gap * 0.3f ) );
		Add( $"browOuterUp_{side}", Slanted( TiltAngle * 0.4f, -WideAngle * 0.6f ) );
		Add( $"browInnerUp_{side}", Slanted( -TiltAngle, gap * 0.2f ) );

		IEnumerable<(int, Motion)> Lids( float upperDown, float lowerUp )
		{
			yield return (upper, new( pivot, Turn( Rotation.FromPitch( upperDown / hold ) ), upperDown > 0 ? bulge : default ));
			if ( lower >= 0 ) yield return (lower, new( pivot, Turn( Rotation.FromPitch( -lowerUp / lowerHold ) ), upperDown > 0 ? bulge : default ));
		}

		IEnumerable<(int, Motion)> Slanted( float angle, float closed )
		{
			yield return (upper, new( pivot, Turn( Slant( side, angle ) * Rotation.FromPitch( closed ) ), default ));
		}
	}

	void AddBrow( string side, float width )
	{
		int[] all = [.. Enumerable.Range( 0, names.Length ).Where( i => names[i].Side == side && (brows.Contains( names[i].Name ) || names[i].Name is "browleft" or "browright") )];
		if ( all.Length == 0 ) return;
		var pivot = all.Aggregate( Vector3.Zero, ( sum, i ) => sum + poses[i].Position ) / all.Length;
		Move( "browOuterUp", -7, 0.14f );
		Move( "browDown", 14, -0.1f );
		Move( "browInnerUp", -14, 0.08f );

		void Move( string name, float slant, float up ) =>
			Add( $"{name}_{side}", all.Select( i => (i, new Motion( pivot, Turn( Slant( side, slant ) ), Vector3.Up * up * width )) ) );
	}

	void AddLips( string side )
	{
		int left = Find( "L", corners ), right = Find( "R", corners ), corner = side == "L" ? left : right;
		if ( left < 0 || right < 0 ) return;
		float width = poses[left].Position.Distance( poses[right].Position );
		var outward = front * (side == "L" ? Vector3.Left : Vector3.Right);
		var back = front * Vector3.Backward;
		int[] top = All( upperLips ), bottom = All( lowerLips );
		int[] cheek = All( ["cheek"] );
		Move( "mouthSmile", (corner, outward * 0.12f + Vector3.Up * 0.16f + back * 0.06f), (top, outward * 0.04f + Vector3.Up * 0.05f), (bottom, outward * 0.04f + Vector3.Up * 0.03f), (cheek, Vector3.Up * 0.07f) );
		Move( "mouthFrown", (corner, outward * 0.03f + Vector3.Down * 0.15f), (top, Vector3.Down * 0.02f), (bottom, Vector3.Down * 0.04f) );
		Move( "mouthStretch", (corner, outward * 0.17f + back * 0.05f), (top, outward * 0.05f), (bottom, outward * 0.05f) );
		Move( "mouthUpperUp", (top, Vector3.Up * 0.12f) );
		Move( "mouthLowerDown", (bottom, Vector3.Down * 0.12f) );
		Move( "cheekPuff", (cheek, outward * 0.1f) );

		int[] All( string[] wanted ) => [.. Enumerable.Range( 0, names.Length ).Where( i => names[i].Side == side && wanted.Contains( names[i].Name ) )];

		void Move( string name, params (OneOrMore Bones, Vector3 Shift)[] parts ) =>
			Add( $"{name}_{side}", parts.SelectMany( p => p.Bones.All.Select( i => (i, new Motion( default, Rotation.Identity, p.Shift * width )) ) ) );
	}

	readonly record struct OneOrMore( int[] All )
	{
		public static implicit operator OneOrMore( int bone ) => new( [bone] );
		public static implicit operator OneOrMore( int[] bones ) => new( bones );
	}

	/// <summary>Adds a shape. What hangs from a bone moves along with it, unless it has a motion of its own.</summary>
	void Add( string name, IEnumerable<(int Bone, Motion Motion)> moved )
	{
		var motions = new Motion?[names.Length];
		foreach ( var (bone, motion) in moved ) motions[bone] = motion;
		// Parents come before their children.
		for ( int i = 0; i < motions.Length; i++ )
			if ( parents[i] >= 0 ) motions[i] ??= motions[parents[i]];
		if ( motions.Any( m => m is not null ) ) shapes.Add( (name, motions) );
	}

	/// <summary>
	/// The angle at which the opening between the lids starts, seen from the middle of the eye, and how much of a turn of the lid the skin
	/// there goes along with. Up is positive.
	/// </summary>
	(float Angle, float Weight)? Edge( int lid, Vector3 eye, bool isUpper )
	{
		var parts = new bool[names.Length];
		for ( int i = 0; i < parts.Length; i++ ) parts[i] = i == lid || (parents[i] >= 0 && parts[parents[i]]);
		var points = new List<(Vector3 Place, float Weight)>();
		foreach ( var vertices in meshes )
			foreach ( var vertex in vertices )
			{
				float weight = 0;
				for ( int j = 0; j < 4; j++ )
				{
					var (bone, part) = Skin( vertex, j );
					if ( parts[bone] ) weight += part;
				}
				if ( weight > 0.2f ) points.Add( (front.Inverse * (vertex.Position - eye), weight) );
			}
		if ( points.Count == 0 ) return null;
		// Skin around the eye may never go along entirely.
		float share = points.Max( p => p.Weight ) / 2;
		points.RemoveAll( p => p.Weight < share );
		// Only the middle of the lid counts, since its ends are closer to each other.
		float radius = points.Max( p => Math.Abs( p.Place.y ) );
		(float Angle, float Weight)[] angles = [.. points.Where( p => p.Place.x > 0 && Math.Abs( p.Place.y ) < radius * 0.35f )
			.Select( p => (MathF.Atan2( p.Place.z, p.Place.x ).RadianToDegree(), p.Weight) ).OrderBy( p => p.Item1 )];
		if ( angles.Length == 0 ) return null;
		int at = (int)(angles.Length * EdgeShare);
		return angles[isUpper ? at : ^(at + 1)];
	}

	Rotation Turn( Rotation rotation ) => front * rotation * front.Inverse;

	/// <summary>Lowers the end that's next to the nose.</summary>
	static Rotation Slant( string side, float angle )
	{
		var turn = Rotation.FromRoll( angle );
		var inner = side == "L" ? Vector3.Right : Vector3.Left;
		return (turn * inner).z < 0 == angle > 0 ? turn : turn.Inverse;
	}

	int Find( string side, params string[] wanted ) => Array.FindIndex( names, n => n.Side == side && wanted.Contains( n.Name ) );
}
