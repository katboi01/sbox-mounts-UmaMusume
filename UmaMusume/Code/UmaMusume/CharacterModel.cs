using System;
using System.Runtime.InteropServices;
using N = System.Numerics;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A character in one costume: body, head and tail prefabs merged into one skinned model in its rest pose.
/// </summary>
internal sealed class CharacterModel( int id, string costume ) : ResourceLoader<Mount>
{
	/// <summary>Unity meters to inches.</summary>
	const float Scale = 39.3701f;

	readonly Dictionary<string, CharacterAssembler.MaterialRef> materials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Unity (x right, y up, z forward) to s&amp;box (x forward, y left, z up). A reflection, as the handedness differs.</summary>
	static Vector3 Convert( N.Vector3 v ) => new( v.Z, -v.X, v.Y );

	protected override object Load()
	{
		var mount = Host;
		var assembler = new CharacterAssembler( mount.Data );
		if ( !assembler.AddPrefab( Mount.BodyBundle( id, costume ) ) ) return null;
		if ( mount.HeadBundle( id, costume ) is { } head ) assembler.AddPrefab( head );
		var tailTexture = AddTail( mount, assembler );

		var builder = Model.Builder.WithName( Path );

		// Only bones that skin something, and their ancestors, so that blend indices fit in a byte.
		var remap = new int[assembler.Bones.Count];
		var poses = new Dictionary<string, Transform>();
		int boneCount = 0;
		for ( int i = 0; i < assembler.Bones.Count; i++ )
		{
			var bone = assembler.Bones[i];
			remap[i] = -1;
			if ( !bone.Used ) continue;
			if ( boneCount >= 256 ) throw new InvalidDataException( "Too many bones" );
			remap[i] = boneCount++;
			var world = bone.World;
			var axisY = Convert( N.Vector3.Normalize( new N.Vector3( world.M21, world.M22, world.M23 ) ) );
			var axisZ = Convert( N.Vector3.Normalize( new N.Vector3( world.M31, world.M32, world.M33 ) ) );
			var position = Convert( world.Translation ) * Scale;
			var rotation = Rotation.LookAt( axisZ, axisY );
			builder.AddBone( bone.Name, position, rotation, bone.Parent >= 0 ? assembler.Bones[bone.Parent].Name : null );
			poses.TryAdd( bone.Name, new Transform( position, rotation ) );
		}
		Ragdoll.Build( builder, poses );

		var bounds = new BBox();
		bool first = true;
		Span<byte> bones = stackalloc byte[4];
		Span<int> weights = stackalloc int[4];
		foreach ( var part in assembler.Parts )
		{
			var vertices = new Vertex[part.Positions.Length];
			for ( int v = 0; v < vertices.Length; v++ )
			{
				var position = Convert( part.Positions[v] ) * Scale;
				bounds = first ? new BBox( position, position ) : bounds.AddPoint( position );
				first = false;
				var uv = part.UVs[v];
				var uv1 = part.UV1s[v];
				int sum = 0, strongest = 0;
				for ( int k = 0; k < 4; k++ )
				{
					float w = part.Weights[v * 4 + k];
					int b = w > 0 ? remap[part.BoneIndices[v * 4 + k]] : -1;
					bones[k] = (byte)Math.Max( b, 0 );
					weights[k] = b < 0 ? 0 : (int)MathF.Round( w * 255 );
					sum += weights[k];
					if ( weights[k] > weights[strongest] ) strongest = k;
				}
				weights[strongest] += 255 - sum;
				vertices[v] = new Vertex(
					position,
					Convert( part.Normals[v] ),
					new Vector2( uv.X, uv.Y ),
					new Vector2( uv1.X, uv1.Y ),
					new Color32( bones[0], bones[1], bones[2], bones[3] ),
					new Color32( (byte)weights[0], (byte)weights[1], (byte)weights[2], (byte)weights[3] ) );
			}

			foreach ( var section in part.Sections )
			{
				if ( section.Material is null || section.Indices.Length == 0 ) continue;
				var material = section.Material;
				// Tears only show while a facial expression animates them in.
				if ( material.Name.EndsWith( "_tear", StringComparison.OrdinalIgnoreCase ) ) continue;
				if ( part.Name.StartsWith( "M_Tail", StringComparison.Ordinal ) && !tailTexture.IsNull && !material.Textures.ContainsKey( "_MainTex" ) )
					material.Textures["_MainTex"] = tailTexture;
				materials[material.Name] = material;

				// Unity's front faces are clockwise in a left-handed space; mirrored into s&box they need reversing.
				var indices = new int[section.Indices.Length];
				for ( int i = 0; i < indices.Length; i += 3 )
				{
					indices[i] = section.Indices[i + 2];
					indices[i + 1] = section.Indices[i + 1];
					indices[i + 2] = section.Indices[i];
				}

				// The game's shaders tile and offset the base texture, which the eyes use to pick one iris from a sheet of them.
				var sectionVertices = vertices;
				if ( material.Tiling.TryGetValue( "_MainTex", out var tiling ) && tiling != new N.Vector4( 1, 1, 0, 0 ) )
				{
					sectionVertices = vertices.AsSpan().ToArray();
					for ( int v = 0; v < sectionVertices.Length; v++ )
					{
						var t = sectionVertices[v].texcoord;
						sectionVertices[v].texcoord = new Vector2( t.x * tiling.X + tiling.Z, t.y * tiling.Y + tiling.W );
					}
				}

				var mesh = new Mesh( Material.Load( $"{Path}/{material.Name}.vmat" ) );
				mesh.CreateVertexBuffer<Vertex>( sectionVertices.Length, sectionVertices );
				mesh.CreateIndexBuffer( indices.Length, indices );
				mesh.Bounds = BBox.FromPoints( section.Indices.Select( i => sectionVertices[i].position ) );
				builder.AddMesh( mesh );
			}
		}

		return builder.Create();
	}

	/// <summary>Adds the character's tail and finds its texture, which the game assigns separately per character.</summary>
	ObjectRef AddTail( Mount mount, CharacterAssembler assembler )
	{
		if ( !mount.Characters.TryGetValue( id, out var chara ) || chara.TailModel <= 0 ) return default;
		var name = $"tail{chara.TailModel:0000}_00";
		if ( !assembler.AddPrefab( $"3d/chara/tail/{name}/pfb_{name}" ) ) return default;
		return new[] { $"tex_{name}_{id}_diff", $"tex_{name}_0000_diff" }
			.Select( candidate => mount.Data.All( $"3d/chara/tail/{name}/textures/{candidate}", ClassId.Texture2D ).FirstOrDefault() )
			.FirstOrDefault( texture => !texture.IsNull );
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Material;
		if ( !name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ) return null;
		return materials.TryGetValue( name[..^5], out var material ) ? new CharacterMaterial( material ) : null;
	}
}

internal sealed class CharacterMaterial( CharacterAssembler.MaterialRef source ) : ResourceLoader<Mount>
{
	protected override object Load()
	{
		var material = Material.Create( Path, "shaders/unity/umamusume.shader" );
		// The game multiplies the blush over the face; the shader blends a matching tint instead.
		if ( source.Name.EndsWith( "_cheek", StringComparison.OrdinalIgnoreCase ) ) material.SetFeature( "F_BLUSH", 1 );
		if ( source.Textures.TryGetValue( "_MainTex", out var main ) && TextureLoader.Load( Host.Data, main ) is { } texture )
			material.Set( "g_tColor", texture );

		// Body, hair and face shade in two tones: the painted shadow colour where they turn from the light.
		if ( source.Textures.TryGetValue( "_ToonMap", out var toon ) && TextureLoader.Load( Host.Data, toon ) is { } toonTexture )
		{
			material.SetFeature( "F_TOON", 1 );
			material.Set( "g_tToon", toonTexture );
			if ( source.Textures.TryGetValue( "_TripleMaskMap", out var mask ) && TextureLoader.Load( Host.Data, mask ) is { } maskTexture )
				material.Set( "g_tShadowMask", maskTexture );
			material.Set( "g_flToonStep", source.Floats.GetValueOrDefault( "_ToonStep", 0.4f ) );
			material.Set( "g_flToonFeather", source.Floats.GetValueOrDefault( "_ToonFeather", 0.1f ) );
		}

		// Eyes add two highlight layers on their second UV set, each shown where its texture times its strength passes a limit.
		if ( source.Textures.ContainsKey( "_High0Tex" ) )
		{
			material.SetFeature( "F_EYE", 1 );
			material.Set( "g_flHighLimit", source.Floats.GetValueOrDefault( "_Limit", 0.5f ) );
			for ( int i = 0; i < 2; i++ )
			{
				var strength = source.Colors.TryGetValue( $"_High{i}Param", out var param ) ? param.W : 0;
				if ( !source.Textures.TryGetValue( $"_High{i}Tex", out var high ) || TextureLoader.Load( Host.Data, high ) is not { } highTexture )
					strength = 0;
				else
					material.Set( $"g_tHigh{i}", highTexture );
				material.Set( $"g_flHigh{i}Strength", strength );
			}
		}
		return material;
	}
}

[StructLayout( LayoutKind.Sequential )]
file struct Vertex( Vector3 position, Vector3 normal, Vector2 texcoord, Vector2 texcoord1, Color32 blendIndices, Color32 blendWeights )
{
	[VertexLayout.Position] public Vector3 position = position;
	[VertexLayout.Normal] public Vector3 normal = normal;
	[VertexLayout.TexCoord( 0 )] public Vector2 texcoord = texcoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 texcoord1 = texcoord1;
	[VertexLayout.BlendIndices] public Color32 blendIndices = blendIndices;
	[VertexLayout.BlendWeight] public Color32 blendWeights = blendWeights;
}
