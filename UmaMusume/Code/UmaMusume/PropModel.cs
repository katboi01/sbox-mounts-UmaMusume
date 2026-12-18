using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using N = System.Numerics;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A prop the characters hold or wear in live shows (microphones, fans, glow sticks, bouquets), in its rest pose. One the
/// game animates or skins to a skeleton (wings, creatures) keeps its bones and gets a ragdoll fitted to them; the rest are
/// rigid, with a hull around them to pick up and throw. The game attaches these to the hand's Hand_Attach bones, so each
/// model's origin is the grip.
/// </summary>
internal sealed class PropModel( string bundle ) : ResourceLoader<Mount>
{
	/// <summary>Unity meters to inches.</summary>
	const float Scale = 39.3701f;

	readonly Dictionary<string, CharacterAssembler.MaterialRef> materials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The prop bundles, as UmaViewer and the game's ResourcePath name them: hand props, their toon and rich variants,
	/// and the stage's shared ones.
	/// </summary>
	static readonly Regex pattern = new( @"^3d/(chara/(prop|toonprop|richprop)/[^/]+|env/live/common/prop)/pfb_(?<name>[^/]+)$" );

	/// <summary>The spawn menu path of a prop bundle, or null if it isn't one: a folder per kind, named by the prefab.</summary>
	internal static string MenuPath( string bundle )
	{
		var match = pattern.Match( bundle );
		if ( !match.Success ) return null;
		var name = match.Groups["name"].Value;
		var folder = match.Groups[2].Value switch
		{
			"prop" => "hand",
			"toonprop" => "toon",
			"richprop" => "rich",
			_ => "stage",
		};
		return $"props/{folder}/{name}.vmdl";
	}

	static Vector3 Convert( N.Vector3 v ) => new( v.Z, -v.X, v.Y );

	/// <summary>The most bones a skinned vertex can point at: blend indices are bytes.</summary>
	const int MaxBones = 256;

	/// <summary>The thinnest a collider is made, in inches: thinner and the physics lets it fall through the floor.</summary>
	const float MinThickness = 0.5f;

	/// <summary>The bones of a rigged prop: the model's bone of each of the assembler's (or -1), and the model's bones in their rest pose.</summary>
	sealed record PropRig( int[] Remap, (string Name, int Parent, Transform Pose)[] Bones );

	protected override object Load()
	{
		var assembler = new CharacterAssembler( Host.Data );
		if ( !assembler.AddPrefab( bundle ) || assembler.Parts.Count == 0 ) return null;

		var rig = Rig( assembler );
		var skin = rig?.Bones.Select( _ => new List<Vector3>() ).ToArray();
		var meshes = new List<Mesh>();
		var points = new List<Vector3>();
		foreach ( var part in assembler.Parts )
		{
			var positions = Array.ConvertAll( part.Positions, p => Convert( p ) * Scale );
			var normals = Array.ConvertAll( part.Normals, Convert );
			var (bones, weights) = rig is null ? (null, null) : Weights( part, rig.Remap, positions, skin );

			foreach ( var section in part.Sections )
			{
				if ( section.Material is null || section.Indices.Length == 0 ) continue;
				var material = section.Material;
				materials[material.Name] = material;

				// Unity's front faces are clockwise in a left-handed space; mirrored into s&box they need reversing.
				var indices = new int[section.Indices.Length];
				for ( int i = 0; i + 2 < indices.Length; i += 3 )
				{
					indices[i] = section.Indices[i + 2];
					indices[i + 1] = section.Indices[i + 1];
					indices[i + 2] = section.Indices[i];
				}

				// The game's shaders tile and offset the base texture.
				var uvs = part.UVs;
				if ( material.Tiling.TryGetValue( "_MainTex", out var tiling ) && tiling != new N.Vector4( 1, 1, 0, 0 ) )
					uvs = Array.ConvertAll( uvs, t => new N.Vector2( t.X * tiling.X + tiling.Z, t.Y * tiling.Y + tiling.W ) );

				var mesh = new Mesh( Material.Load( $"{Path}/{material.Name}.vmat" ) );
				int count = positions.Length;
				if ( rig is null )
				{
					var vertices = new Vertex[count];
					for ( int v = 0; v < count; v++ )
						vertices[v] = new Vertex( positions[v], normals[v], new( uvs[v].X, uvs[v].Y ), new( part.UV1s[v].X, part.UV1s[v].Y ) );
					mesh.CreateVertexBuffer<Vertex>( count, vertices );
				}
				else
				{
					var vertices = new SkinnedVertex[count];
					for ( int v = 0; v < count; v++ )
						vertices[v] = new SkinnedVertex( positions[v], normals[v], new( uvs[v].X, uvs[v].Y ), new( part.UV1s[v].X, part.UV1s[v].Y ), bones[v], weights[v] );
					mesh.CreateVertexBuffer<SkinnedVertex>( count, vertices );
				}
				mesh.CreateIndexBuffer( indices.Length, indices );
				mesh.Bounds = BBox.FromPoints( section.Indices.Select( i => positions[i] ) );
				meshes.Add( mesh );
				points.AddRange( section.Indices.Select( i => positions[i] ) );
			}
		}
		if ( points.Count == 0 ) return null;

		// A builder keeps the shapes added to it, so each try starts again from the meshes and bones.
		Model Create( Action<ModelBuilder> physics )
		{
			var builder = Model.Builder.WithName( Path );
			if ( rig is not null )
				foreach ( var (name, parent, pose) in rig.Bones )
					builder.AddBone( name, pose.Position, pose.Rotation, parent >= 0 ? rig.Bones[parent].Name : null );
			foreach ( var mesh in meshes ) builder.AddMesh( mesh );
			physics( builder );
			return builder.Create();
		}
		static bool HasPhysics( Model model ) => model.Physics is { Parts.Count: > 0 };

		// A rigged prop gets a ragdoll fitted to what each bone carries, to pose it and throw it around limp.
		if ( rig is not null && Create( b => UmaUnity.Ragdoll.Add( b, rig.Bones, skin ) ) is var ragdoll && HasPhysics( ragdoll ) )
			return ragdoll;

		// Otherwise one body around it all: a hull around the prop's outermost points (given every vertex of a large
		// prop, thousands, the engine built none), or a box where that hull would be flat or still isn't built, so every
		// prop can be picked up.
		var bounds = BBox.FromPoints( points );
		var outline = Outline( points );
		var size = bounds.Size;
		if ( outline.Count >= 4 && size.x >= MinThickness && size.y >= MinThickness && size.z >= MinThickness
			&& Create( b => b.AddCollisionHull( outline ) ) is var hull && HasPhysics( hull ) )
			return hull;
		var extents = new Vector3( MathF.Max( size.x, MinThickness ), MathF.Max( size.y, MinThickness ), MathF.Max( size.z, MinThickness ) ) / 2;
		return Create( b => b.AddCollisionBox( extents, bounds.Center ) );
	}

	/// <summary>
	/// The bones to build a prop with, or null to build it rigid: when the game animates it or skins it to a skeleton, and
	/// its vertices follow more than one bone.
	/// </summary>
	static PropRig Rig( CharacterAssembler assembler )
	{
		if ( !assembler.Animated ) return null;
		var weighted = new HashSet<int>();
		foreach ( var part in assembler.Parts )
			for ( int i = 0; i < part.Weights.Length; i++ )
				if ( part.Weights[i] > 0 ) weighted.Add( part.BoneIndices[i] );
		if ( weighted.Count < 2 ) return null;

		// The bones that skin something and their ancestors, which all lead to the first prefab's root.
		var remap = new int[assembler.Bones.Count];
		var bones = new List<(string, int, Transform)>();
		for ( int i = 0; i < assembler.Bones.Count; i++ )
		{
			var bone = assembler.Bones[i];
			remap[i] = -1;
			if ( !bone.Used ) continue;
			if ( bones.Count >= MaxBones ) return null;
			remap[i] = bones.Count;
			bones.Add( (bone.Name, bone.Parent >= 0 ? remap[bone.Parent] : -1, CharacterModel.ConvertBone( bone.World )) );
		}
		return bones.Count > 1 ? new PropRig( remap, [.. bones] ) : null;
	}

	/// <summary>Each vertex's bones and weights as the model's bytes, and the vertex added to what its strongest bone carries.</summary>
	static (Color32[] Bones, Color32[] Weights) Weights( CharacterAssembler.MeshPart part, int[] remap, Vector3[] positions, List<Vector3>[] skin )
	{
		var bones = new Color32[positions.Length];
		var weights = new Color32[positions.Length];
		Span<byte> b = stackalloc byte[4];
		Span<int> w = stackalloc int[4];
		for ( int v = 0; v < positions.Length; v++ )
		{
			int sum = 0, strongest = 0;
			for ( int k = 0; k < 4; k++ )
			{
				float weight = part.Weights[v * 4 + k];
				int bone = weight > 0 ? remap[part.BoneIndices[v * 4 + k]] : -1;
				b[k] = (byte)Math.Max( bone, 0 );
				w[k] = bone < 0 ? 0 : (int)MathF.Round( weight * 255 );
				sum += w[k];
				if ( w[k] > w[strongest] ) strongest = k;
			}
			w[strongest] += 255 - sum;
			bones[v] = new Color32( b[0], b[1], b[2], b[3] );
			weights[v] = new Color32( (byte)w[0], (byte)w[1], (byte)w[2], (byte)w[3] );
			skin[b[strongest]].Add( positions[v] );
		}
		return (bones, weights);
	}

	/// <summary>The points furthest out in a spread of directions: the corners of a hull around all of them.</summary>
	static List<Vector3> Outline( List<Vector3> points )
	{
		const int Steps = 8;
		var result = new HashSet<Vector3>();
		for ( int a = 0; a < Steps; a++ )
		{
			for ( int b = 0; b <= Steps; b++ )
			{
				// Around and from pole to pole, so every side gets points.
				float yaw = MathF.PI * 2 * a / Steps, pitch = MathF.PI * b / Steps - MathF.PI / 2;
				var direction = new Vector3( MathF.Cos( pitch ) * MathF.Cos( yaw ), MathF.Cos( pitch ) * MathF.Sin( yaw ), MathF.Sin( pitch ) );
				var furthest = points[0];
				float best = float.MinValue;
				foreach ( var point in points )
				{
					float d = Vector3.Dot( point, direction );
					if ( d > best ) (best, furthest) = (d, point);
				}
				result.Add( furthest );
			}
		}
		return [.. result];
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Material;
		if ( !name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ) return null;
		return materials.TryGetValue( name[..^5], out var material ) ? new CharacterMaterial( material ) : null;
	}

	[StructLayout( LayoutKind.Sequential )]
	struct SkinnedVertex( Vector3 position, Vector3 normal, Vector2 texcoord, Vector2 texcoord1, Color32 blendIndices, Color32 blendWeights )
	{
		[VertexLayout.Position] public Vector3 position = position;
		[VertexLayout.Normal] public Vector3 normal = normal;
		[VertexLayout.TexCoord( 0 )] public Vector2 texcoord = texcoord;
		[VertexLayout.TexCoord( 1 )] public Vector2 texcoord1 = texcoord1;
		[VertexLayout.BlendIndices] public Color32 blendIndices = blendIndices;
		[VertexLayout.BlendWeight] public Color32 blendWeights = blendWeights;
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
