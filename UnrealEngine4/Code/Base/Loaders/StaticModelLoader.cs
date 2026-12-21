using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal sealed class StaticModelLoader( string package, int export ) : ResourceLoader<GameMount>
{
	/// <summary>In kilograms per cubic unit. It's a guess for things that are mostly hollow.</summary>
	const float Density = 0.002f;
	const float LightestProp = 0.5f, HeaviestProp = 500;

	public StaticMeshData Read() => StaticMeshData.Read( Host.Library.Open( package ), export );

	protected override object Load()
	{
		var data = Read();
		var builder = Model.Builder.WithName( Path );
		if ( data.Lod is not { } lod ) return builder.Create();
		var bounds = new List<BBox>();
		foreach ( var section in lod.Sections )
		{
			var indices = Geometry.Indices( lod, section );
			if ( indices.Length == 0 ) continue;
			var vertices = Geometry.Vertices( lod, section );
			bounds.Add( Geometry.Bounds( vertices, indices ) );
			var mesh = new Mesh( Host.LoadMaterial( data.Materials.ElementAtOrDefault( section.Material ) ) ) { Bounds = bounds[^1] };
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
			builder.AddMesh( mesh );
		}
		if ( bounds.Count == 0 ) return builder.Create();

		var shapes = CollisionShapes.Read( data.Collision );
		var size = bounds.Aggregate( ( a, b ) => a.AddBBox( b ) );
		// Without shapes the mesh gets one box, so that it can still be moved around.
		if ( shapes.IsEmpty ) shapes.Boxes.Add( new( (size.Size / 2).ComponentMax( 0.1f ), new( size.Center ) ) );
		var body = builder.AddBody( Math.Clamp( size.Volume * Density, LightestProp, HeaviestProp ) );
		Geometry.AddShapes( body, shapes, Transform.Zero );
		return builder.Create();
	}
}
