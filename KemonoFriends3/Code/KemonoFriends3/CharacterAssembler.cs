using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace KemonoUnity.KemonoFriends3;

using Matrix4x4 = System.Numerics.Matrix4x4;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>
/// Puts a character's prefabs (a body, ears and a tail) together into one skeleton the way the game does, hanging the
/// ears from the head and the tail from the hips, and bakes every renderer's vertices into that skeleton's rest pose. Everything stays in Unity space (left-handed, Y up,
/// meters, row-vector matrices); conversion to s&amp;box happens when the model is built.
/// </summary>
internal sealed class CharacterAssembler
{
	public sealed class Bone
	{
		public string Name;
		/// <summary>The prefab it came from, in the order they were added.</summary>
		public int Prefab;
		/// <summary>The path below the prefab's animated root, as its clips name transforms: "pelvis/j_lowerbody". Null above that.</summary>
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
		/// <summary>The game object that draws it.</summary>
		public string Name;
		public Vector3[] Positions;
		public Vector3[] Normals;
		public Vector2[] UVs;
		/// <summary>The second UV set, where the eyes place their highlights; the first set when the mesh has none.</summary>
		public Vector2[] UV1s;
		public int[] BoneIndices; // 4 per vertex, into Bones
		public float[] Weights;   // 4 per vertex
		/// <summary>Red and green say how thick the outline is, blue where a Cellien is see-through.</summary>
		public Color32[] Colors;
		public List<Morph> Morphs = [];
		public List<Section> Sections = [];
	}

	/// <summary>One of the mesh's blend shapes, in the skeleton's rest pose.</summary>
	public sealed record Morph( string Name, (int Vertex, Vector3 Position, Vector3 Normal)[] Deltas );

	/// <param name="Tiling">Each texture slot's scale (x, y) and offset (z, w), which the game's shaders apply to the UVs.</param>
	public sealed record MaterialRef( ObjectRef Self, string Name, Dictionary<string, ObjectRef> Textures, Dictionary<string, Vector4> Tiling, Dictionary<string, float> Floats, Dictionary<string, Vector4> Colors );

	readonly UnityData game;
	public List<Bone> Bones { get; } = [];
	public List<MeshPart> Parts { get; } = [];
	/// <summary>The bones and animations each prefab came with.</summary>
	public List<MotionSet> Motions { get; } = [];
	/// <summary>Bones by the game object they came from.</summary>
	readonly Dictionary<ObjectRef, int> boneByObject = [];

	public CharacterAssembler( UnityData game ) => this.game = game;

	/// <summary>Whether a prefab added has an animator or a renderer skinned to more than one bone: something the game moves.</summary>
	public bool Animated { get; private set; }

	/// <summary>Adds a prefab's transforms to the skeleton and its renderers as mesh parts.</summary>
	/// <param name="motions">What the prefab's own <c>_mot</c> says about it: how big its bones are.</param>
	/// <param name="parent">The bone to hang it from, or -1.</param>
	public bool AddPrefab( string bundle, MotionSet motions = null, int parent = -1 )
	{
		var files = game.Load( bundle );
		if ( files is not { Length: > 0 } ) return false;
		foreach ( var file in files )
			foreach ( var root in SceneNode.Roots( file ).ToList() )
				AddNode( root, parent, motions, null, true );
		Motions.Add( motions );
		foreach ( var file in files )
		{
			if ( file.All( ClassId.Animator ).Any() ) Animated = true;
			foreach ( var renderer in file.All( ClassId.SkinnedMeshRenderer ) ) AddSkinned( new RendererData( renderer ) );
			foreach ( var renderer in file.All( ClassId.MeshRenderer ) ) AddRigid( new RendererData( renderer ) );
		}
		return true;
	}

	void AddNode( SceneNode node, int parent, MotionSet motions, string path, bool top )
	{
		var name = node.Name;
		var local = node.UnityLocal;
		// Hung from another prefab's bone, it goes right where that is.
		if ( top && parent >= 0 ) local = Matrix4x4.Identity;
		if ( path is null && name == "root" ) path = "";
		else if ( path is not null ) path = path.Length == 0 ? name : $"{path}/{name}";

		// The game makes every bone its plain size and then those it has a size for that size, which is what makes some
		// characters taller than others.
		if ( motions is not null && (name.StartsWith( "j_", StringComparison.Ordinal ) || name is "root" or "pelvis") )
		{
			Matrix4x4.Decompose( local, out _, out var rotation, out var position );
			if ( name == "root" ) position = motions.Scales.Count > 0 ? new( position.X, motions.RootHeight, position.Z ) : Vector3.Zero;
			local = Matrix4x4.CreateScale( motions.Scales.GetValueOrDefault( name, Vector3.One ) ) * Matrix4x4.CreateFromQuaternion( rotation ) * Matrix4x4.CreateTranslation( position );
		}

		int index = Bones.Count;
		Bones.Add( new Bone
		{
			Name = name,
			Prefab = Motions.Count,
			Path = path,
			Parent = parent,
			Local = local,
			World = parent >= 0 ? local * Bones[parent].World : local,
		} );
		boneByObject[node.Object] = index;

		foreach ( var child in node.Children )
			if ( child.Object.File == node.Object.File ) AddNode( child, index, motions, path, false );
	}

	/// <summary>The index of a bone of one of the prefabs, the first unless told otherwise, by its Unity name, or -1.</summary>
	public int FindBone( string name, int prefab = 0 ) => Bones.FindIndex( b => b.Prefab == prefab && b.Name == name );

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
			Name = BoneOf( renderer.Self ) is >= 0 and var node ? Bones[node].Name : data.Name,
			Colors = data.Colors,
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

		foreach ( var shape in data.BlendShapes ?? [] )
		{
			var deltas = new List<(int, Vector3, Vector3)>();
			foreach ( var delta in shape.Deltas.Span )
			{
				skinning( delta.Vertex, out _, out _, out var transform );
				deltas.Add( (delta.Vertex, Turned( delta.Position, transform ), Turned( delta.Normal, transform )) );
			}
			part.Morphs.Add( new Morph( shape.Name, [.. deltas] ) );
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

	static Vector3 Turned( global::Vector3 v, Matrix4x4 transform ) => Vector3.TransformNormal( new Vector3( v.x, v.y, v.z ), transform );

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
		return new MaterialRef( material, material.Name, textures, tiling, data.Floats, colors );
	}

}
