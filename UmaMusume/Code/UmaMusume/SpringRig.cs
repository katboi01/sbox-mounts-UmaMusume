using System;
using System.Collections.Concurrent;
using N = System.Numerics;

namespace UmaUnity.UmaMusume;

/// <summary>
/// The game's CySpring setup for one character model: chains of hair, skirt, ribbon, tail and bust bones that swing
/// behind the bone they hang from, and the spheres and capsules on the body that keep them out of it. Read from the
/// cloth prefabs beside the body, head and tail (<c>clothes/pfb_*_cloth00</c>) and laid onto the model's bones in its
/// bind pose, in s&amp;box space and inches. <see cref="UmaSpringBones"/> simulates it.
/// </summary>
internal sealed class SpringRig
{
	/// <summary>Unity meters to inches, as the model is built.</summary>
	const float Scale = 39.3701f;

	internal sealed class Link
	{
		public int Bone;
		/// <summary>The bone this one turns with: the chain's previous link, or for the first the model parent.</summary>
		public int Parent;
		/// <summary>Bind rotation relative to <see cref="Parent"/>'s.</summary>
		public Rotation InitLocal;
		/// <summary>Bind position relative to <see cref="Parent"/>, for the first link, which hangs where its parent puts it.</summary>
		public Vector3 InitOffset;
		/// <summary>From the bone toward its tip, in the bone's own frame, unit length.</summary>
		public Vector3 Axis;
		/// <summary>Bone to tip, in inches.</summary>
		public float Length;
		/// <summary>False for a chain's last bone when the game leaves it as animated.</summary>
		public bool Simulate;
		public float Stiffness, Drag, Gravity, CollisionRadius, MoveSpringApplyRate;
		public bool IsLimit;
		public Vector3 LimitMin, LimitMax;
		public int[] Colliders;
	}

	internal sealed class Collider
	{
		public string Name;
		public int Bone;
		/// <summary>0 sphere, 2 capsule, 3 plane, as the game numbers them.</summary>
		public int Type;
		/// <summary>Centre (and a capsule's other end) in the bone's bind frame, inches.</summary>
		public Vector3 A, B;
		public float Radius;
		public bool Inner;
		/// <summary>A plane's normal and distance in model space.</summary>
		public Vector3 Normal;
		public float Distance;
	}

	internal sealed class Follower
	{
		public int Bone, Parent;
		public Transform Local;
	}

	public List<Link[]> Chains { get; } = [];
	public List<Collider> Colliders { get; } = [];
	/// <summary>Bones below a simulated bone that aren't simulated themselves, parents first: they keep their bind offset.</summary>
	public List<Follower> Followers { get; } = [];
	public int Hip = -1;
	public bool HipMove;
	public float HipMoveDistance, HipMoveMaxDistance;

	public bool IsEmpty => Chains.Count == 0;

	/// <summary>Spring setups by model path, filled as models load; the component that runs one finds it here.</summary>
	static readonly ConcurrentDictionary<string, SpringRig> byModel = new( StringComparer.OrdinalIgnoreCase );

	public static void Register( string model, SpringRig rig )
	{
		if ( rig is null || rig.IsEmpty ) byModel.TryRemove( model, out _ );
		else byModel[model] = rig;
	}

	public static SpringRig Find( Model model )
	{
		if ( model is null ) return null;
		if ( model.ResourcePath is { } path && byModel.TryGetValue( path, out var rig ) ) return rig;
		return model.Name is { } name && byModel.TryGetValue( name, out rig ) ? rig : null;
	}

	/// <summary>The cloth prefabs a costume's parts carry, for <see cref="Read"/>.</summary>
	public static IEnumerable<string> Bundles( string body, string head, string tail )
	{
		static string Cloth( string prefab, string suffix )
		{
			if ( prefab is null ) return null;
			int slash = prefab.LastIndexOf( '/' );
			return $"{prefab[..slash]}/clothes/{prefab[(slash + 1)..]}{suffix}";
		}
		yield return Cloth( body, "_cloth00" );
		yield return Cloth( body, "_bust_cloth00" );
		if ( head is not null ) yield return Cloth( head, "_cloth00" );
		if ( tail is not null ) yield return Cloth( tail, "_cloth00" );
	}

	/// <summary>The CySpringDataContainers of the bundles that are downloaded, as their fields.</summary>
	public static List<ScriptFields> Read( Mount mount, IEnumerable<string> bundles )
	{
		var containers = new List<ScriptFields>();
		foreach ( var bundle in bundles )
		{
			if ( bundle is null || !mount.IsAvailable( bundle ) ) continue;
			foreach ( var behaviour in mount.Data.All( bundle, ClassId.MonoBehaviour ).Select( b => b.ReadFields() ).Where( f => f is not null ) )
				if ( behaviour.List( "springParam" ) is not null ) containers.Add( behaviour );
		}
		return containers;
	}

	/// <summary>
	/// Keeps the bones the springs move and the colliders hang from in the model, whether or not they skin anything:
	/// collider bones first, then chain by chain while <paramref name="boneCount"/> stays within <paramref name="limit"/>.
	/// A chain that won't fit is left as it was, ending at its last bone that skins something.
	/// </summary>
	/// <param name="boneCount">How many bones the model would have with the bones marked so far.</param>
	public static void MarkUsed( CharacterAssembler assembler, List<ScriptFields> containers, Func<int> boneCount, int limit )
	{
		var groups = new List<List<int>>();
		var colliders = new List<int>();
		foreach ( var container in containers )
		{
			foreach ( ScriptFields collision in container.List( "collisionParam" ) ?? Array.Empty<object>() )
				Add( colliders, collision.String( "_targetObjectName" ) );
			foreach ( ScriptFields element in container.List( "springParam" ) ?? Array.Empty<object>() )
			{
				var chain = new List<int>();
				Add( chain, element.String( "_boneName" ) );
				foreach ( ScriptFields child in element.List( "_childElements" ) ?? Array.Empty<object>() ) Add( chain, child.String( "_boneName" ) );
				groups.Add( chain );
			}
		}
		groups.Insert( 0, colliders );

		var before = new bool[assembler.Bones.Count];
		foreach ( var group in groups )
		{
			for ( int i = 0; i < before.Length; i++ ) before[i] = assembler.Bones[i].Used;
			foreach ( var bone in group ) assembler.MarkUsed( bone );
			if ( boneCount() <= limit ) continue;
			for ( int i = 0; i < before.Length; i++ ) assembler.Bones[i].Used = before[i];
		}

		void Add( List<int> list, string name )
		{
			if ( name is not null && assembler.FindBone( name ) is var index and >= 0 ) list.Add( index );
		}
	}

	/// <param name="remap">Model bone by Unity bone, -1 where the model left it out.</param>
	/// <param name="parents">Model parent by model bone.</param>
	/// <param name="bind">Model-space bind pose by model bone.</param>
	public static SpringRig Build( CharacterAssembler assembler, List<ScriptFields> containers, int[] remap, IReadOnlyList<int> parents, IReadOnlyList<Transform> bind )
	{
		var rig = new SpringRig();
		if ( containers.Count == 0 ) return rig;

		int ModelBone( string name ) => name is not null && assembler.FindBone( name ) is var u and >= 0 ? remap[u] : -1;
		static float LossyY( N.Matrix4x4 m ) => new N.Vector3( m.M21, m.M22, m.M23 ).Length();

		// Colliders by name, across every container: hair asks for the chest's and arms' colliders the body defines.
		var colliderByName = new Dictionary<string, int>( StringComparer.Ordinal );
		foreach ( var container in containers )
		{
			foreach ( ScriptFields data in container.List( "collisionParam" ) ?? Array.Empty<object>() )
			{
				var name = data.String( "_collisionName" );
				if ( name is null || colliderByName.ContainsKey( name ) ) continue;
				int type = data.Int( "_type" );
				if ( type is not (0 or 2 or 3) || data.Bool( "_isOtherTarget" ) ) continue;
				int unity = assembler.FindBone( data.String( "_targetObjectName" ) ?? "" );
				int bone = unity >= 0 ? remap[unity] : -1;
				if ( bone < 0 ) continue;
				var world = assembler.Bones[unity].World;
				var collider = new Collider
				{
					Name = name,
					Bone = bone,
					Type = type,
					Radius = data.Float( "_radius" ) * LossyY( world ) * Scale,
					Inner = data.Bool( "_isInner" ),
				};
				var offset = data.Vector3( "_offset" );
				var offset2 = data.Vector3( "_offset2" );
				collider.A = bind[bone].PointToLocal( ToSbox( N.Vector3.Transform( offset, world ) ) );
				collider.B = bind[bone].PointToLocal( ToSbox( N.Vector3.Transform( offset2, world ) ) );
				if ( type == 3 )
				{
					var normal = data.Vector3( "_normal" );
					collider.Normal = new Vector3( normal.Z, -normal.X, normal.Y ).Normal;
					collider.Distance = data.Float( "_distance" ) * Scale;
				}
				colliderByName[name] = rig.Colliders.Count;
				rig.Colliders.Add( collider );
			}
		}

		var simulated = new HashSet<int>();
		foreach ( var container in containers )
		{
			if ( !rig.HipMove && container.Bool( "IsEnableHipMoveParam" ) )
			{
				rig.HipMove = true;
				rig.HipMoveDistance = container.Float( "HipMoveInfluenceDistance" );
				rig.HipMoveMaxDistance = container.Float( "HipMoveInfluenceMaxDistance" );
			}

			foreach ( ScriptFields root in container.List( "springParam" ) ?? Array.Empty<object>() )
			{
				var elements = new List<ScriptFields> { root };
				foreach ( ScriptFields child in root.List( "_childElements" ) ?? Array.Empty<object>() ) elements.Add( child );
				if ( elements.Any( e => simulated.Contains( ModelBone( e.String( "_boneName" ) ) ) ) ) continue;

				var links = new List<Link>();
				foreach ( var element in elements )
				{
					var name = element.String( "_boneName" );
					int unity = assembler.FindBone( name ?? "" );
					int bone = unity >= 0 ? remap[unity] : -1;
					if ( bone < 0 ) break;
					int parent = links.Count > 0 ? links[^1].Bone : parents[bone];
					if ( parent < 0 ) break;
					if ( links.Count > 0 && parents[bone] != parent && !IsAncestor( parents, parent, bone ) ) break;
					var world = assembler.Bones[unity].World;
					var colliders = (element.List( "_collisionNameList" ) ?? Array.Empty<object>()).Cast<string>()
						.Select( c => colliderByName.TryGetValue( c, out var i ) ? i : -1 ).Where( i => i >= 0 ).Distinct().ToArray();
					links.Add( new Link
					{
						Bone = bone,
						Parent = parent,
						InitLocal = bind[parent].Rotation.Inverse * bind[bone].Rotation,
						InitOffset = bind[parent].PointToLocal( bind[bone].Position ),
						Simulate = true,
						Stiffness = element.Float( "_stiffnessForce" ),
						Drag = element.Float( "_dragForce" ),
						Gravity = element.Float( "_gravity" ),
						CollisionRadius = element.Float( "_collisionRadius" ) * LossyY( world ) * Scale,
						MoveSpringApplyRate = element.Float( "MoveSpringApplyRate" ),
						IsLimit = element.Bool( "_isLimit" ),
						LimitMin = Vec( element.Vector3( "_limitAngleMin" ) ),
						LimitMax = Vec( element.Vector3( "_limitAngleMax" ) ),
						Colliders = colliders,
					} );
				}
				if ( links.Count == 0 ) continue;

				// Each link swings its tip: the next link, or past the last the bone's own child in Unity's skeleton.
				for ( int i = 0; i < links.Count; i++ )
				{
					var link = links[i];
					Vector3? tip = i + 1 < links.Count ? bind[links[i + 1].Bone].Position : null;
					if ( tip is null )
					{
						int unity = assembler.FindBone( elements[i].String( "_boneName" ) );
						for ( int c = 0; c < assembler.Bones.Count; c++ )
							if ( assembler.Bones[c].Parent == unity ) { tip = ToSbox( assembler.Bones[c].World.Translation ); break; }
						link.Simulate = root.Bool( "_needSimulateEndBone" );
					}
					var delta = tip is { } t ? t - bind[link.Bone].Position : Vector3.Zero;
					if ( delta.Length > 0.01f )
					{
						link.Length = delta.Length;
						link.Axis = bind[link.Bone].Rotation.Inverse * delta.Normal;
					}
					else if ( i > 0 )
					{
						// A leaf carries on the way its parent points, as the game sets it up.
						link.Length = links[i - 1].Length;
						link.Axis = link.InitLocal.Inverse * links[i - 1].Axis;
					}
					else link.Simulate = false;
				}
				if ( !links.Any( l => l.Simulate ) ) continue;
				foreach ( var link in links ) simulated.Add( link.Bone );
				rig.Chains.Add( links.ToArray() );
			}
		}

		// Whatever hangs below a simulated bone moves with it.
		var moved = new HashSet<int>( simulated );
		for ( int bone = 0; bone < parents.Count; bone++ )
		{
			int parent = parents[bone];
			if ( parent < 0 || simulated.Contains( bone ) || !moved.Contains( parent ) ) continue;
			moved.Add( bone );
			rig.Followers.Add( new Follower { Bone = bone, Parent = parent, Local = bind[parent].ToLocal( bind[bone] ) } );
		}

		rig.Hip = ModelBone( "Hip" );
		return rig;
	}

	static bool IsAncestor( IReadOnlyList<int> parents, int ancestor, int bone )
	{
		for ( int b = parents[bone]; b >= 0; b = parents[b] )
			if ( b == ancestor ) return true;
		return false;
	}

	static Vector3 Vec( N.Vector3 v ) => new( v.X, v.Y, v.Z );

	/// <summary>A Unity world point as an s&amp;box model-space point in inches, as the model's vertices are.</summary>
	static Vector3 ToSbox( N.Vector3 v ) => new Vector3( v.Z, -v.X, v.Y ) * Scale;
}
