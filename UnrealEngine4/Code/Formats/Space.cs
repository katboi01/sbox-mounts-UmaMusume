using System.Numerics;

namespace UnrealEngine4.Formats;

/// <summary>
/// Unreal is left-handed with Y to the right, and measures in centimeters. s&amp;box is right-handed with Y to the left, and
/// measures in inches.
/// </summary>
internal static class Space
{
	public const float Scale = 1 / 2.54f;

	public static Vector3 Position( Vector3 v ) => new( v.x * Scale, -v.y * Scale, v.z * Scale );
	public static Vector3 Direction( Vector3 v ) => new( v.x, -v.y, v.z );
	public static Rotation Rotate( Rotation r ) => new( -r.x, r.y, -r.z, r.w );
	public static Transform Place( Transform t ) => new( Position( t.Position ), Rotate( t.Rotation ).Normal, t.Scale );

	/// <summary>Turns pitch, yaw and roll in degrees into Unreal's rotation, still in its own space.</summary>
	public static Rotation Angles( Vector3 v )
	{
		const float half = MathF.PI / 360;
		var (sp, cp) = MathF.SinCos( v.x * half );
		var (sy, cy) = MathF.SinCos( v.y * half );
		var (sr, cr) = MathF.SinCos( v.z * half );
		return new( cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy );
	}

	public static Matrix4x4 ToMatrix( this Transform t )
	{
		var matrix = Matrix4x4.CreateScale( t.Scale.x, t.Scale.y, t.Scale.z )
			* Matrix4x4.CreateFromQuaternion( new( t.Rotation.x, t.Rotation.y, t.Rotation.z, t.Rotation.w ) );
		matrix.Translation = new( t.Position.x, t.Position.y, t.Position.z );
		return matrix;
	}

	/// <summary>
	/// Puts something into its parent the way that Unreal does. It multiplies scales whichever way they face, so nothing ever gets skewed.
	/// </summary>
	public static Transform Within( this Transform local, Transform parent )
	{
		var position = parent.Position + parent.Rotation * (parent.Scale * local.Position);
		var scale = parent.Scale * local.Scale;
		if ( Math.Min( Lowest( parent.Scale ), Lowest( local.Scale ) ) >= 0 ) return new( position, parent.Rotation * local.Rotation, scale );
		// Mirrors change the direction of turns. The rotation is what's left when the scale is taken out.
		var matrix = local.ToMatrix() * parent.ToMatrix();
		var x = new Vector3( matrix.M11, matrix.M12, matrix.M13 ).Normal * MathF.Sign( scale.x );
		var y = new Vector3( matrix.M21, matrix.M22, matrix.M23 ).Normal * MathF.Sign( scale.y );
		return new( position, Rotation.LookAt( x, Vector3.Cross( x, y ) ), scale );

		static float Lowest( Vector3 v ) => Math.Min( v.x, Math.Min( v.y, v.z ) );
	}

	/// <summary>Splits a matrix into position, rotation and scale. Returns false if it's skewed, so no scale can match it.</summary>
	public static bool TryDecompose( this Matrix4x4 matrix, out Transform transform )
	{
		var x = new Vector3( matrix.M11, matrix.M12, matrix.M13 );
		var y = new Vector3( matrix.M21, matrix.M22, matrix.M23 );
		var z = new Vector3( matrix.M31, matrix.M32, matrix.M33 );
		var scale = new Vector3( x.Length, y.Length, z.Length );
		var position = new Vector3( matrix.M41, matrix.M42, matrix.M43 );

		// Flattened objects have no direction left on the flat axis.
		if ( scale.x < 1e-6f || scale.y < 1e-6f || scale.z < 1e-6f )
		{
			transform = new( position, Rotation.Identity, 0 );
			return false;
		}

		x /= scale.x;
		y /= scale.y;
		z /= scale.z;
		if ( Vector3.Dot( Vector3.Cross( x, y ), z ) < 0 )
		{
			scale.x = -scale.x;
			x = -x;
		}

		var rotation = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new(
			x.x, x.y, x.z, 0,
			y.x, y.y, y.z, 0,
			z.x, z.y, z.z, 0,
			0, 0, 0, 1 ) ) );
		transform = new( position, new( rotation.X, rotation.Y, rotation.Z, rotation.W ), scale );
		const float tolerance = 0.01f;
		return MathF.Abs( Vector3.Dot( x, y ) ) < tolerance && MathF.Abs( Vector3.Dot( y, z ) ) < tolerance && MathF.Abs( Vector3.Dot( x, z ) ) < tolerance;
	}
}
