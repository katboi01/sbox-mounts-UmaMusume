using System.Runtime.InteropServices;
using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>One of the game's stages or skies as a single static model, with collision on the solid parts of a stage.</summary>
internal sealed class StageModel( string bundle, bool solid ) : ResourceLoader<GameMount>
{
	readonly Dictionary<string, CharacterMaterial> materials = new( StringComparer.OrdinalIgnoreCase );

	sealed class Batch
	{
		public string Material;
		public bool Solid;
		public readonly List<Vertex> Vertices = [];
		public readonly List<int> Indices = [];
	}

	protected override object Load()
	{
		if ( Host.Data.Load( bundle ) is not { } files ) return null;
		var batches = new Dictionary<ObjectRef, Batch>();
		foreach ( var file in files )
			foreach ( var root in SceneNode.Roots( file ).ToList() )
				Collect( root, N.Matrix4x4.Identity, batches );

		var builder = Model.Builder.WithName( Path );
		var vertices = new List<Vector3>();
		var indices = new List<int>();
		bool any = false;
		foreach ( var batch in batches.Values )
		{
			if ( batch.Indices.Count == 0 ) continue;
			var mesh = new Mesh( Material.Load( batch.Material ) );
			mesh.CreateVertexBuffer( batch.Vertices.Count, batch.Vertices );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			mesh.Bounds = BBox.FromPoints( batch.Vertices.Select( v => v.position ) );
			builder.AddMesh( mesh );
			any = true;
			if ( !solid || !batch.Solid ) continue;
			int offset = vertices.Count;
			vertices.AddRange( batch.Vertices.Select( v => v.position ) );
			indices.AddRange( batch.Indices.Select( i => i + offset ) );
		}
		if ( indices.Count > 0 ) builder.AddCollisionMesh( vertices, indices );
		return any ? builder.Create() : null;
	}

	void Collect( SceneNode node, N.Matrix4x4 parent, Dictionary<ObjectRef, Batch> batches )
	{
		if ( !node.IsActive ) return;
		var world = node.UnityLocal * parent;
		var component = node.Component( ClassId.MeshRenderer );
		if ( component.IsNull ) component = node.Component( ClassId.SkinnedMeshRenderer );
		if ( !component.IsNull && new RendererData( component ) is { IsEnabled: true } renderer )
		{
			var asset = renderer.SkinnedMesh.IsNull ? CharacterAssembler.MeshOf( renderer ) : renderer.SkinnedMesh;
			if ( !asset.IsNull && new MeshData( Host.Data, asset ) is { Positions: not null } data ) Append( data, renderer.Materials, world, batches );
		}
		foreach ( var child in node.Children )
			if ( child.Object.File == node.Object.File ) Collect( child, world, batches );
	}

	void Append( MeshData data, ObjectRef[] slots, N.Matrix4x4 world, Dictionary<ObjectRef, Batch> batches )
	{
		static N.Vector3 Numeric( Vector3 v ) => new( v.x, v.y, v.z );
		// A mirrored transform turns the triangles inside out; Unity flips them back, and so must we.
		bool flip = world.GetDeterminant() < 0;
		for ( int s = 0; s < data.SubMeshes.Length && s < slots.Length; s++ )
		{
			if ( slots[s].IsNull ) continue;
			var source = CharacterAssembler.ReadMaterial( slots[s] );
			// Without a texture they are placeholders.
			if ( !source.Textures.ContainsKey( "_MainTex" ) && !source.Textures.ContainsKey( "_BaseMap" ) ) continue;
			if ( !batches.TryGetValue( slots[s], out var batch ) )
			{
				var kind = CharacterMaterial.KindOf( source );
				var name = GameMount.FileName( source.Name );
				for ( int n = 2; !materials.TryAdd( name, new CharacterMaterial( source, kind ) ) && !materials[name].Is( source, kind ); n++ ) name = $"{GameMount.FileName( source.Name )}_{n}";
				batches[slots[s]] = batch = new Batch { Material = $"{Path}/{name}.vmat", Solid = !CharacterMaterial.HasClear( source ) };
			}

			var tiling = source.Tiling.GetValueOrDefault( "_MainTex", new N.Vector4( 1, 1, 0, 0 ) );
			var known = new Dictionary<int, int>();
			int Vertex( int v )
			{
				if ( known.TryGetValue( v, out var index ) ) return index;
				var position = CharacterModel.Convert( N.Vector3.Transform( Numeric( data.Positions[v] ), world ) ) * CharacterModel.Scale;
				var normal = data.Normals is null ? Vector3.Up : CharacterModel.Convert( N.Vector3.Normalize( N.Vector3.TransformNormal( Numeric( data.Normals[v] ), world ) ) );
				var uv = data.TexCoords?[v] ?? default;
				var uv1 = data.TexCoords1?[v] ?? uv;
				batch.Vertices.Add( new Vertex( position, normal, new( uv.x * tiling.X + tiling.Z, uv.y * tiling.Y + tiling.W ), uv1 ) );
				return known[v] = batch.Vertices.Count - 1;
			}
			var range = data.SubMeshes[s];
			// Unity's front faces are clockwise in a left-handed space; mirrored into s&box they need reversing.
			for ( int i = range.FirstIndex; i + 2 < range.FirstIndex + range.IndexCount; i += 3 )
			{
				int a = Vertex( data.Indices[i] ), b = Vertex( data.Indices[i + 1] ), c = Vertex( data.Indices[i + 2] );
				batch.Indices.AddRange( flip ? [a, b, c] : [c, b, a] );
			}
		}
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Material;
		return name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ? materials.GetValueOrDefault( name[..^5] ) : null;
	}

	[StructLayout( LayoutKind.Sequential )]
	struct Vertex( Vector3 position, Vector3 normal, Vector2 texcoord, Vector2 texcoord1 )
	{
		[VertexLayout.Position] public Vector3 position = position;
		[VertexLayout.Normal] public Vector3 normal = normal;
		[VertexLayout.TexCoord( 0 )] public Vector2 texcoord = texcoord;
		[VertexLayout.TexCoord( 1 )] public Vector2 texcoord1 = texcoord1;
	}
}
