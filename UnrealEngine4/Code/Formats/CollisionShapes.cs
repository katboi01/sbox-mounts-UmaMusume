namespace UnrealEngine4.Formats;

/// <summary>Simple shapes that stand for a mesh or a bone in collisions, already in the space of s&amp;box.</summary>
internal sealed class CollisionShapes
{
	public readonly record struct Hull( Vector3[] Points, Transform Transform );
	public readonly record struct Box( Vector3 Extents, Transform Transform );
	public readonly record struct Sphere( Vector3 Center, float Radius );
	public readonly record struct Capsule( Vector3 Start, Vector3 End, float Radius );

	public List<Hull> Hulls { get; } = [];
	public List<Box> Boxes { get; } = [];
	public List<Sphere> Spheres { get; } = [];
	public List<Capsule> Capsules { get; } = [];
	public bool IsEmpty => Hulls.Count + Boxes.Count + Spheres.Count + Capsules.Count == 0;

	public static CollisionShapes Read( PropertyBag body )
	{
		var shapes = new CollisionShapes();
		var geometry = body?.Struct( "AggGeom" ) ?? PropertyBag.Empty;
		foreach ( var hull in geometry.Array<PropertyBag>( "ConvexElems" ) )
		{
			var points = hull.Array<Vector3>( "VertexData" ).Select( Space.Position ).ToArray();
			if ( points.Length >= 4 ) shapes.Hulls.Add( new( points, Space.Place( hull.Get( "Transform", Transform.Zero ) ) ) );
		}
		foreach ( var box in geometry.Array<PropertyBag>( "BoxElems" ) )
		{
			var extents = new Vector3( box.Get( "X", 1f ), box.Get( "Y", 1f ), box.Get( "Z", 1f ) ) * Space.Scale / 2;
			shapes.Boxes.Add( new( extents, new( Center( box ), Turn( box ) ) ) );
		}
		foreach ( var sphere in geometry.Array<PropertyBag>( "SphereElems" ) )
			shapes.Spheres.Add( new( Center( sphere ), sphere.Get( "Radius", 1f ) * Space.Scale ) );
		foreach ( var capsule in geometry.Array<PropertyBag>( "SphylElems" ) )
		{
			var half = Turn( capsule ) * new Vector3( 0, 0, capsule.Get( "Length", 1f ) * Space.Scale / 2 );
			shapes.Capsules.Add( new( Center( capsule ) - half, Center( capsule ) + half, capsule.Get( "Radius", 1f ) * Space.Scale ) );
		}
		return shapes;
	}

	static Vector3 Center( PropertyBag shape ) => Space.Position( shape.Get<Vector3>( "Center" ) );
	static Rotation Turn( PropertyBag shape ) => Space.Rotate( shape.Get( "Rotation", Rotation.Identity ) );
}
