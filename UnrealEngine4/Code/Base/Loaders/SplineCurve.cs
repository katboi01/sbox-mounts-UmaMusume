using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>A curve that meshes are bent along, in the space of its component.</summary>
internal sealed class SplineCurve
{
	Vector3 start, startTangent, end, endTangent, up;
	Vector2 startScale, endScale;
	float startRoll, endRoll;
	int axis;

	public static SplineCurve Read( PropertyBag component )
	{
		var curve = component.Struct( "SplineParams" );
		return new()
		{
			start = Space.Position( curve.Get<Vector3>( "StartPos" ) ),
			startTangent = Space.Position( curve.Get( "StartTangent", new Vector3( 100, 0, 0 ) ) ),
			end = Space.Position( curve.Get( "EndPos", new Vector3( 100, 0, 0 ) ) ),
			endTangent = Space.Position( curve.Get( "EndTangent", new Vector3( 100, 0, 0 ) ) ),
			startScale = curve.Get( "StartScale", Vector2.One ),
			endScale = curve.Get( "EndScale", Vector2.One ),
			startRoll = curve.Get( "StartRoll", 0f ),
			endRoll = curve.Get( "EndRoll", 0f ),
			up = Space.Direction( component.Get( "SplineUpDir", Vector3.Up ) ),
			axis = component.Get( "ForwardAxis", "X" )[^1] switch { 'Y' => 1, 'Z' => 2, _ => 0 }
		};
	}

	/// <param name="bounds">That of the whole mesh, which is stretched from one end of the curve to the other.</param>
	public Vertex Bend( Vertex vertex, BBox bounds )
	{
		// Y points the other way than in Unreal, so meshes along it start at their other end.
		float position = vertex.Position[axis];
		float t = axis == 1 ? (bounds.Maxs.y - position) / bounds.Size.y : (position - bounds.Mins[axis]) / bounds.Size[axis];
		if ( !float.IsFinite( t ) ) t = 0;
		float t2 = t * t, t3 = t2 * t;
		var center = (2 * t3 - 3 * t2 + 1) * start + (t3 - 2 * t2 + t) * startTangent + (t3 - t2) * endTangent + (3 * t2 - 2 * t3) * end;
		var forward = ((6 * t2 - 6 * t) * start + (3 * t2 - 4 * t + 1) * startTangent + (3 * t2 - 2 * t) * endTangent + (6 * t - 6 * t2) * end).Normal;

		// Unreal's Y, which is to the right.
		var right = Vector3.Cross( forward, up ).Normal;
		var top = Vector3.Cross( right, forward );
		var (sin, cos) = MathF.SinCos( startRoll + (endRoll - startRoll) * t );
		(right, top) = (cos * right - sin * top, cos * top + sin * right);
		var scale = Vector2.Lerp( startScale, endScale, t );

		// The directions that the axes of the mesh get.
		var (x, y, z) = axis switch
		{
			0 => (forward, -right, top),
			1 => (top, -forward, right),
			_ => (right, -top, forward)
		};
		var (sx, sy, sz) = axis switch { 0 => (0f, scale.x, scale.y), 1 => (scale.y, 0f, scale.x), _ => (scale.x, scale.y, 0f) };
		var p = vertex.Position;
		var tangent = new Vector3( vertex.Tangent.x, vertex.Tangent.y, vertex.Tangent.z );
		return new()
		{
			Position = center + x * p.x * sx + y * p.y * sy + z * p.z * sz,
			Normal = Turn( vertex.Normal ),
			Tangent = new( Turn( tangent ), vertex.Tangent.w ),
			TexCoord = vertex.TexCoord
		};

		Vector3 Turn( Vector3 v ) => (x * v.x + y * v.y + z * v.z).Normal;
	}
}
