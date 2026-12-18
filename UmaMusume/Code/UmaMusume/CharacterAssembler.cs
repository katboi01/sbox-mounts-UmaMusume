using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace UmaUnity.UmaMusume;

using Matrix4x4 = System.Numerics.Matrix4x4;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>
/// Merges Unity prefabs (a body, then a head and a tail) into one skeleton the way the game does, by bone name, and
/// bakes every renderer's vertices into that skeleton's rest pose. Everything stays in Unity space (left-handed, Y up,
/// meters, row-vector matrices); conversion to s&amp;box happens when the model is built.
/// </summary>
internal sealed class CharacterAssembler
{
	public sealed class Bone
	{
		public string Name;
		/// <summary>The path below the prefab's root, as animation clips name transforms: "Position/Hip".</summary>
		public string Path;
		public int Parent = -1;
		public Matrix4x4 Local;
		public Matrix4x4 World;
		public bool Used;
	}

	public sealed class Section
	{
		public MaterialRef Material;
		public int[] Indices;
	}

	public sealed class MeshPart
	{
		public string Name;
		public Vector3[] Positions;
		public Vector3[] Normals;
		public Vector2[] UVs;
		/// <summary>The second UV set, where the eyes place their highlights; the first set when the mesh has none.</summary>
		public Vector2[] UV1s;
		public int[] BoneIndices; // 4 per vertex, into Bones
		public float[] Weights;   // 4 per vertex
		public List<Section> Sections = [];
	}

	/// <param name="Tiling">Each texture slot's scale (x, y) and offset (z, w), which the game's shaders apply to the UVs.</param>
	public sealed record MaterialRef( string Name, Dictionary<string, ObjectRef> Textures, Dictionary<string, Vector4> Tiling, Dictionary<string, float> Floats, Dictionary<string, Vector4> Colors );

	readonly UnityData game;
	public List<Bone> Bones { get; } = [];
	public List<MeshPart> Parts { get; } = [];
	readonly Dictionary<string, int> boneByName = new( StringComparer.Ordinal );
	/// <summary>Bones by the game object they came from.</summary>
	readonly Dictionary<ObjectRef, int> boneByObject = [];

	public CharacterAssembler( UnityData game ) => this.game = game;

	/// <summary>Whether a prefab added has an animator or a renderer skinned to more than one bone: something the game moves.</summary>
	public bool Animated { get; private set; }

	/// <summary>Adds a prefab's transforms to the skeleton and its renderers as mesh parts.</summary>
	public bool AddPrefab( string bundle )
	{
		var files = game.Load( bundle );
		if ( files is not { Length: > 0 } ) return false;
		foreach ( var file in files )
			foreach ( var root in SceneNode.Roots( file ).ToList() )
				AddNode( root, -1 );
		foreach ( var file in files )
		{
			if ( file.All( ClassId.Animator ).Any() ) Animated = true;
			foreach ( var renderer in file.All( ClassId.SkinnedMeshRenderer ) ) AddSkinned( new RendererData( renderer ) );
			foreach ( var renderer in file.All( ClassId.MeshRenderer ) ) AddRigid( new RendererData( renderer ) );
		}
		return true;
	}

	void AddNode( SceneNode node, int parent )
	{
		var name = node.Name;

		int index;
		if ( boneByName.TryGetValue( name, out var existing ) ) index = existing;
		else if ( parent < 0 && Bones.Count > 0 ) index = 0; // a later prefab's root joins the first prefab's root
		else
		{
			index = Bones.Count;
			var local = node.UnityLocal;
			Bones.Add( new Bone
			{
				Name = name,
				Path = parent < 0 ? "" : Bones[parent].Path.Length == 0 ? name : $"{Bones[parent].Path}/{name}",
				Parent = parent,
				Local = local,
				World = parent >= 0 ? local * Bones[parent].World : local,
			} );
			boneByName[name] = index;
		}
		boneByObject[node.Object] = index;

		foreach ( var child in node.Children )
			if ( child.Object.File == node.Object.File ) AddNode( child, index );
	}

	/// <summary>A bone's index by its Unity name, or -1.</summary>
	public int FindBone( string name ) => boneByName.TryGetValue( name, out var index ) ? index : -1;

	/// <summary>The bone of a transform, or of another component on the same game object.</summary>
	int BoneOf( ObjectRef component ) =>
		!component.IsNull && boneByObject.TryGetValue( component.Open().Reference(), out var index ) ? index : -1;

	void AddSkinned( RendererData renderer )
	{
		if ( !renderer.IsEnabled || renderer.SkinnedMesh.IsNull ) return;
		var data = new MeshData( game, renderer.SkinnedMesh );
		if ( data.Positions is null ) return;

		var boneTransforms = renderer.Bones;
		if ( boneTransforms.Length > 1 ) Animated = true;
		var bindPoses = data.UnityBindPoses;
		int root = BoneOf( renderer.RootBone );
		if ( root < 0 ) root = BoneOf( renderer.Self );
		if ( root < 0 ) root = 0;

		var boneMap = new int[boneTransforms.Length];
		var skin = new Matrix4x4[boneTransforms.Length];
		for ( int i = 0; i < boneTransforms.Length; i++ )
		{
			boneMap[i] = BoneOf( boneTransforms[i] );
			if ( boneMap[i] < 0 ) boneMap[i] = root;
			var bind = i < bindPoses.Length ? bindPoses[i] : Matrix4x4.Identity;
			skin[i] = bind * Bones[boneMap[i]].World;
		}

		var rendererWorld = Bones[Math.Max( 0, BoneOf( renderer.Self ) )].World;
		Bake( data, renderer, ( int vertex, out int[] bones, out float[] weights, out Matrix4x4 transform ) =>
		{
			bones = new int[4];
			weights = new float[4];
			var m = new Matrix4x4();
			float total = 0;
			var influence = data.Skins is null ? default : data.Skins[vertex];
			for ( int k = 0; k < 4; k++ )
			{
				var (b, w) = k switch
				{
					0 => (influence.Bone0, influence.Weights.x),
					1 => (influence.Bone1, influence.Weights.y),
					2 => (influence.Bone2, influence.Weights.z),
					_ => (influence.Bone3, influence.Weights.w)
				};
				if ( w <= 0 || b >= skin.Length ) continue;
				m += skin[b] * w;
				total += w;
				bones[k] = boneMap[b];
				weights[k] = w;
			}
			if ( total <= 0 )
			{
				bones[0] = root;
				weights[0] = 1;
				transform = rendererWorld;
			}
			else transform = m * (1 / total);
		} );
	}

	void AddRigid( RendererData renderer )
	{
		if ( !renderer.IsEnabled ) return;
		var mesh = MeshOf( renderer );
		if ( mesh.IsNull ) return;
		var data = new MeshData( game, mesh );
		if ( data.Positions is null ) return;
		int bone = BoneOf( renderer.Self );
		if ( bone < 0 ) return;
		var world = Bones[bone].World;
		Bake( data, renderer, ( int vertex, out int[] bones, out float[] weights, out Matrix4x4 transform ) =>
		{
			bones = [bone, 0, 0, 0];
			weights = [1, 0, 0, 0];
			transform = world;
		} );
	}

	/// <summary>The mesh of the filter beside a renderer.</summary>
	internal static ObjectRef MeshOf( RendererData renderer )
	{
		var node = new SceneNode( renderer.Self.Open().Reference() );
		var filter = node.Component( ClassId.MeshFilter );
		if ( filter.IsNull ) return default;
		var reader = filter.Open();
		reader.Skip( 12 ); // owner
		return reader.Reference();
	}

	delegate void Skinning( int vertex, out int[] bones, out float[] weights, out Matrix4x4 transform );

	void Bake( MeshData data, RendererData renderer, Skinning skinning )
	{
		int count = data.VertexCount;
		static Vector2[] Numeric( global::Vector2[] values ) => values is null ? null : Array.ConvertAll( values, v => new Vector2( v.x, v.y ) );
		var uvs = Numeric( data.TexCoords );
		var part = new MeshPart
		{
			Name = data.Name,
			Positions = new Vector3[count],
			Normals = new Vector3[count],
			UVs = uvs ?? new Vector2[count],
			UV1s = Numeric( data.TexCoords1 ) ?? uvs ?? new Vector2[count],
			BoneIndices = new int[count * 4],
			Weights = new float[count * 4],
		};
		for ( int v = 0; v < count; v++ )
		{
			skinning( v, out var bones, out var weights, out var transform );
			var position = data.Positions[v];
			part.Positions[v] = Vector3.Transform( new Vector3( position.x, position.y, position.z ), transform );
			var normal = data.Normals is null ? default : data.Normals[v];
			part.Normals[v] = data.Normals is null ? Vector3.UnitY : Vector3.Normalize( Vector3.TransformNormal( new Vector3( normal.x, normal.y, normal.z ), transform ) );
			for ( int k = 0; k < 4; k++ )
			{
				part.BoneIndices[v * 4 + k] = bones[k];
				part.Weights[v * 4 + k] = weights[k];
				if ( weights[k] > 0 ) MarkUsed( bones[k] );
			}
		}

		var materials = renderer.Materials;
		for ( int s = 0; s < data.SubMeshes.Length; s++ )
		{
			var material = s < materials.Length ? materials[s] : default;
			var range = data.SubMeshes[s];
			part.Sections.Add( new Section
			{
				Material = material.IsNull ? null : ReadMaterial( material ),
				Indices = data.Indices.AsSpan( range.FirstIndex, range.IndexCount ).ToArray(),
			} );
		}
		Parts.Add( part );
	}

	/// <summary>Keeps <paramref name="bone"/> and its ancestors in the model, whether or not they skin anything.</summary>
	public void MarkUsed( int bone )
	{
		while ( bone >= 0 && !Bones[bone].Used )
		{
			Bones[bone].Used = true;
			bone = Bones[bone].Parent;
		}
	}
	internal static MaterialRef ReadMaterial( ObjectRef material )
	{
		var data = new MaterialData( material.Open() );
		var textures = new Dictionary<string, ObjectRef>();
		var tiling = new Dictionary<string, Vector4>();
		foreach ( var (slot, texture) in data.Textures )
		{
			tiling[slot] = new Vector4( texture.Scale.x, texture.Scale.y, texture.Offset.x, texture.Offset.y );
			if ( texture.Texture.Class == ClassId.Texture2D ) textures[slot] = texture.Texture;
		}
		var colors = data.Colors.ToDictionary( c => c.Key, c => new Vector4( c.Value.r, c.Value.g, c.Value.b, c.Value.a ) );
		return new MaterialRef( material.Name, textures, tiling, data.Floats, colors );
	}

}
