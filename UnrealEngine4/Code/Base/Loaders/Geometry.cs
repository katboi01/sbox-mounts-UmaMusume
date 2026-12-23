using System.Runtime.InteropServices;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

[StructLayout( LayoutKind.Sequential )]
internal struct Vertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
}

[StructLayout( LayoutKind.Sequential )]
internal struct SkinnedVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.BlendIndices] public Color32 BlendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights;
}

/// <summary>Converts meshes and collision shapes.</summary>
internal static class Geometry
{
	/// <summary>In units. Some meshes have broken vertices far away from the rest.</summary>
	const float Furthest = 100000;

	/// <summary>A vertex in s&amp;box space.</summary>
	public static Vertex Vertex( MeshLod mesh, int i )
	{
		var tangent = mesh.Tangents[i];
		var uv = mesh.TexCoords.Length == 0 ? default : mesh.TexCoords[0][i];
		return new()
		{
			Position = Space.Position( mesh.Positions[i] ),
			Normal = Space.Direction( mesh.Normals[i] ),
			// The other side of the mirror has the binormal the other way around.
			Tangent = new( tangent.x, -tangent.y, tangent.z, -tangent.w ),
			TexCoord = float.IsFinite( uv.x ) && float.IsFinite( uv.y ) ? uv : default
		};
	}

	public static Vertex[] Vertices( MeshLod mesh, MeshSection section )
	{
		var vertices = new Vertex[section.LastVertex - section.FirstVertex + 1];
		for ( int i = 0; i < vertices.Length; i++ ) vertices[i] = Vertex( mesh, section.FirstVertex + i );
		return vertices;
	}

	/// <summary>The triangles of a section, counted from its own first vertex.</summary>
	public static int[] Indices( MeshLod mesh, MeshSection section )
	{
		var indices = new List<int>( section.IndexCount );
		for ( int i = 0; i + 2 < section.IndexCount; i += 3 )
		{
			int a = mesh.Indices[section.FirstIndex + i], b = mesh.Indices[section.FirstIndex + i + 1], c = mesh.Indices[section.FirstIndex + i + 2];
			if ( !IsValid( mesh.Positions[a] ) || !IsValid( mesh.Positions[b] ) || !IsValid( mesh.Positions[c] ) ) continue;
			indices.Add( a - section.FirstVertex );
			indices.Add( b - section.FirstVertex );
			indices.Add( c - section.FirstVertex );
		}
		return [.. indices];

		static bool IsValid( Vector3 v ) => v.Length < Furthest;
	}

	/// <summary>The space that triangles take up.</summary>
	public static BBox Bounds( Vertex[] vertices, int[] indices ) =>
		indices.Length == 0 ? default : BBox.FromPoints( indices.Select( i => vertices[i].Position ) );

	public static void Flip( Span<int> indices )
	{
		for ( int i = 0; i + 2 < indices.Length; i += 3 ) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
	}

	/// <summary>Adds simple shapes, scaled by the transform.</summary>
	public static void AddShapes( PhysicsBodyBuilder body, CollisionShapes shapes, Transform transform )
	{
		var size = transform.Scale.Abs();
		float round = Math.Max( size.x, Math.Max( size.y, size.z ) );
		foreach ( var hull in shapes.Hulls ) AddHull( body, [.. hull.Points.Select( p => transform.PointToWorld( hull.Transform.PointToWorld( p ) ) )] );
		foreach ( var box in shapes.Boxes )
		{
			// A turned box doesn't stay one when it's scaled.
			var corners = new Vector3[8];
			for ( int i = 0; i < 8; i++ )
				corners[i] = transform.PointToWorld( box.Transform.PointToWorld( box.Extents * new Vector3( (i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2) * 2 - 1 ) ) );
			AddHull( body, corners );
		}
		foreach ( var sphere in shapes.Spheres )
			if ( sphere.Radius * round > 0.01f ) body.AddSphere( new( transform.PointToWorld( sphere.Center ), sphere.Radius * round ) );
		foreach ( var capsule in shapes.Capsules )
		{
			if ( capsule.Radius * round <= 0.01f ) continue;
			Vector3 start = transform.PointToWorld( capsule.Start ), end = transform.PointToWorld( capsule.End );
			if ( start.AlmostEqual( end, 0.01f ) ) body.AddSphere( new( start, capsule.Radius * round ) );
			else body.AddCapsule( new( start, end, capsule.Radius * round ) );
		}
	}

	/// <summary>Whether two turned boxes touch each other, which they do unless there's a direction in which one is past the other.</summary>
	public static bool Overlap( BBox first, Transform firstPlace, BBox second, Transform secondPlace )
	{
		Vector3[] a = Axes( firstPlace ), b = Axes( secondPlace );
		var between = secondPlace.PointToWorld( second.Center ) - firstPlace.PointToWorld( first.Center );
		Vector3 sizeA = first.Size / 2, sizeB = second.Size / 2;
		foreach ( var axis in a.Concat( b ).Concat( a.SelectMany( x => b.Select( y => x.Cross( y ) ) ) ) )
		{
			if ( axis.Length < 0.01f ) continue;
			var way = axis.Normal;
			if ( Math.Abs( between.Dot( way ) ) > Reach( a, sizeA, way ) + Reach( b, sizeB, way ) ) return false;
		}
		return true;

		static Vector3[] Axes( Transform place ) => [place.Rotation.Forward, place.Rotation.Left, place.Rotation.Up];
		static float Reach( Vector3[] axes, Vector3 size, Vector3 way ) => Math.Abs( axes[0].Dot( way ) ) * size.x + Math.Abs( axes[1].Dot( way ) ) * size.y + Math.Abs( axes[2].Dot( way ) ) * size.z;
	}

	/// <summary>Adds the same shapes to what weapons hit.</summary>
	public static void AddHitboxes( HitboxSetBuilder set, string bone, string[] tags, CollisionShapes shapes, Transform transform )
	{
		var size = transform.Scale.Abs();
		float round = Math.Max( size.x, Math.Max( size.y, size.z ) );
		int count = 0;
		string Name() => $"{bone}_{count++}";
		foreach ( var hull in shapes.Hulls )
		{
			Vector3[] points = [.. hull.Points.Select( p => transform.PointToWorld( hull.Transform.PointToWorld( p ) ) )];
			set.AddHull( Name(), bone, points ).AddTags( tags );
		}
		foreach ( var box in shapes.Boxes )
		{
			var corners = new Vector3[8];
			for ( int i = 0; i < 8; i++ )
				corners[i] = transform.PointToWorld( box.Transform.PointToWorld( box.Extents * new Vector3( (i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2) * 2 - 1 ) ) );
			set.AddHull( Name(), bone, corners ).AddTags( tags );
		}
		foreach ( var sphere in shapes.Spheres )
			set.AddSphere( Name(), bone, new( transform.PointToWorld( sphere.Center ), sphere.Radius * round ) ).AddTags( tags );
		foreach ( var capsule in shapes.Capsules )
		{
			Vector3 start = transform.PointToWorld( capsule.Start ), end = transform.PointToWorld( capsule.End );
			if ( start.AlmostEqual( end, 0.01f ) ) set.AddSphere( Name(), bone, new( start, capsule.Radius * round ) ).AddTags( tags );
			else set.AddCapsule( Name(), bone, new( start, end, capsule.Radius * round ) ).AddTags( tags );
		}
	}

	/// <summary>Adds the triangles of a mesh, which only what doesn't move can have.</summary>
	public static void AddTriangles( PhysicsBodyBuilder body, MeshLod mesh, Transform transform )
	{
		foreach ( var section in mesh.Sections )
		{
			var indices = Indices( mesh, section );
			if ( indices.Length == 0 ) continue;
			if ( transform.Scale.x * transform.Scale.y * transform.Scale.z < 0 ) Flip( indices );
			var points = new Vector3[section.LastVertex - section.FirstVertex + 1];
			for ( int i = 0; i < points.Length; i++ ) points[i] = transform.PointToWorld( Space.Position( mesh.Positions[section.FirstVertex + i] ) );
			body.AddMesh( points, Array.ConvertAll( indices, i => (uint)i ), default );
		}
	}

	const int DetailedHull = 32;

	/// <summary>Hulls are made around their own centre, because they lose accuracy far from the origin.</summary>
	static void AddHull( PhysicsBodyBuilder body, Vector3[] points )
	{
		var bounds = BBox.FromPoints( points );
		// Flat shapes have no volume.
		if ( Math.Min( bounds.Size.x, Math.Min( bounds.Size.y, bounds.Size.z ) ) < 0.05f )
			points = [.. points.Select( p => p - 0.05f ), .. points.Select( p => p + 0.05f )];
		// Physics leaves out hulls that are too detailed.
		PhysicsBodyBuilder.HullSimplify? simplify = points.Length <= DetailedHull ? null
			: new() { Method = PhysicsBodyBuilder.SimplifyMethod.IVR, AngleTolerance = 5, DistanceTolerance = 0.1f, MaxFaces = 64, MaxEdges = 96, MaxVerts = 48 };
		body.AddHull( Array.ConvertAll( points, p => p - bounds.Center ), new Transform( bounds.Center ), simplify );
	}
}
