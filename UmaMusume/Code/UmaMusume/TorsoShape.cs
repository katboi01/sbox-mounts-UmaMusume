using System;
using System.Collections.Concurrent;

namespace UmaUnity.UmaMusume;

/// <summary>
/// How far a character's torso and what she wears on it reach to the front and back, measured from the costume's own
/// vertices at rest. <see cref="UmaWeaponPose"/> keeps guns and arms out of it.
/// </summary>
internal sealed class TorsoShape
{
	/// <summary>The bones of the torso, from the bottom up.</summary>
	public static readonly string[] Spine = ["pelvis", "spine_0", "spine_1", "spine_2"];

	/// <summary>The grid's cells, an inch square: across from the right side to the left, and up from below the hips.</summary>
	const int Half = 12, Across = Half * 2 + 1;

	/// <summary>How far below the hips the shape reaches, in inches.</summary>
	const float Below = 5;

	/// <summary>How far back the front falls with each inch past its edge.</summary>
	const float EdgeSlope = 3;

	/// <summary>Where a cell holds nothing.</summary>
	const float None = -1000;

	static readonly ConcurrentDictionary<string, TorsoShape> byModel = new( StringComparer.OrdinalIgnoreCase );

	readonly Transform[] rest;
	readonly float bottom;
	readonly int rows;
	readonly float[] front, back;

	/// <summary>The front, falling away past its edges instead of ending, so what is kept off it slides round them without a jump.</summary>
	float[] sloped;

	TorsoShape( Transform[] rest, float bottom, int rows )
	{
		this.rest = rest;
		this.bottom = bottom;
		this.rows = rows;
		front = new float[rows * Across];
		back = new float[rows * Across];
		Array.Fill( front, None );
		Array.Fill( back, -None );
	}

	public static TorsoShape Find( Model model ) => model?.Name is { } name && byModel.TryGetValue( name, out var shape ) ? shape : null;

	/// <param name="model">The model's path.</param>
	/// <param name="poses">The model's bones at rest, by name.</param>
	/// <param name="position">A vertex's place in the model, from the game's.</param>
	public static void Register( string model, CharacterAssembler assembler, IReadOnlyDictionary<string, Transform> poses, Func<System.Numerics.Vector3, Vector3> position )
	{
		byModel.TryRemove( model, out _ );
		if ( !Spine.All( poses.ContainsKey ) || !poses.TryGetValue( "neck_0", out var neck ) ) return;
		var rest = Spine.Select( s => poses[s] ).ToArray();
		float bottom = rest[0].Position.z - Below;
		int rows = (int)MathF.Ceiling( neck.Position.z - bottom ) + 1;
		if ( rows < 2 ) return;
		var shape = new TorsoShape( rest, bottom, rows );

		// What moves with the torso: skinned to it, or to a spring of it such as a coat's.
		var torso = new bool[assembler.Bones.Count];
		for ( int i = 0; i < torso.Length; i++ ) torso[i] = IsTorso( assembler, i );

		foreach ( var part in assembler.Parts )
		{
			var points = part.Positions.Select( position ).ToArray();
			bool On( int v )
			{
				int strongest = 0;
				for ( int k = 1; k < 4; k++ ) if ( part.Weights[v * 4 + k] > part.Weights[v * 4 + strongest] ) strongest = k;
				return part.BoneIndices[v * 4 + strongest] is >= 0 and var bone && bone < torso.Length && torso[bone];
			}
			foreach ( var section in part.Sections )
			{
				if ( section.Material is null ) continue;
				for ( int i = 0; i + 2 < section.Indices.Length; i += 3 )
				{
					int a = section.Indices[i], b = section.Indices[i + 1], c = section.Indices[i + 2];
					if ( On( a ) && On( b ) && On( c ) ) shape.Add( points[a], points[b], points[c] );
				}
			}
		}
		shape.Slope();
		byModel[model] = shape;
	}

	static bool IsTorso( CharacterAssembler assembler, int bone )
	{
		for ( ; bone >= 0; bone = assembler.Bones[bone].Parent )
		{
			var name = BoneNames.ToSbox( assembler.Bones[bone].Name );
			if ( Spine.Contains( name ) || name.StartsWith( "clavicle_", StringComparison.Ordinal ) ) return true;
			if ( Ragdoll.Required.Contains( name ) ) return false;
		}
		return false;
	}

	/// <summary>Adds a triangle by points spread over it, close enough together to reach every cell it covers.</summary>
	void Add( Vector3 a, Vector3 b, Vector3 c )
	{
		float longest = MathF.Max( (b - a).Length, MathF.Max( (c - a).Length, (c - b).Length ) );
		int steps = Math.Clamp( (int)MathF.Ceiling( longest * 2 ), 1, 32 );
		for ( int i = 0; i <= steps; i++ )
			for ( int j = 0; j <= steps - i; j++ )
			{
				var p = a + (b - a) * ((float)i / steps) + (c - a) * ((float)j / steps);
				int column = (int)MathF.Round( p.y ) + Half, row = (int)MathF.Round( p.z - bottom );
				if ( column < 0 || column >= Across || row < 0 || row >= rows ) continue;
				int cell = row * Across + column;
				front[cell] = MathF.Max( front[cell], p.x );
				back[cell] = MathF.Min( back[cell], p.x );
			}
	}

	void Slope()
	{
		sloped = front.ToArray();
		for ( int pass = 0; pass < 6; pass++ )
		{
			var from = sloped.ToArray();
			for ( int cell = 0; cell < from.Length; cell++ )
			{
				if ( from[cell] > None ) continue;
				int row = cell / Across, column = cell % Across;
				float most = None;
				if ( column > 0 ) most = MathF.Max( most, from[cell - 1] );
				if ( column < Across - 1 ) most = MathF.Max( most, from[cell + 1] );
				if ( row > 0 ) most = MathF.Max( most, from[cell - Across] );
				if ( row < rows - 1 ) most = MathF.Max( most, from[cell + Across] );
				if ( most > None ) sloped[cell] = most - EdgeSlope;
			}
		}
	}

	/// <summary>How far forward a point has to move to be this far in front of the torso; none where the torso isn't.</summary>
	/// <param name="spine">Where the <see cref="Spine"/>'s bones are now.</param>
	public float InFront( Transform[] spine, Vector3 point, float margin )
	{
		var p = ToRest( spine, point );
		return Sample( sloped, p ) is { } x ? MathF.Max( x + margin - p.x, 0 ) : 0;
	}

	/// <summary>How deep inside the torso a point is, counting this far around it as inside.</summary>
	/// <param name="spine">Where the <see cref="Spine"/>'s bones are now.</param>
	public float Inside( Transform[] spine, Vector3 point, float margin )
	{
		var p = ToRest( spine, point );
		if ( Sample( front, p ) is not { } x || Sample( back, p ) is not { } y ) return 0;
		return MathF.Max( MathF.Min( x + margin - p.x, p.x - (y - margin) ), 0 );
	}

	/// <summary>A point beside the torso as it is now, moved to where it would be beside the torso at rest.</summary>
	Vector3 ToRest( Transform[] spine, Vector3 point )
	{
		var sum = Vector3.Zero;
		float total = 0;
		for ( int i = 0; i < rest.Length; i++ )
		{
			var p = rest[i].PointToWorld( new Transform( spine[i].Position, spine[i].Rotation ).PointToLocal( point ) );
			// Each bone carries the torso up to the next one.
			float below = i == 0 ? 0 : MathF.Max( rest[i].Position.z - p.z, 0 );
			float above = i == rest.Length - 1 ? 0 : MathF.Max( p.z - rest[i + 1].Position.z, 0 );
			float w = 1 / ((0.5f + below + above) * (0.5f + below + above));
			sum += p * w;
			total += w;
		}
		return sum / total;
	}

	/// <summary>The grid between its cells' centres, over those of the four around that hold something.</summary>
	float? Sample( float[] grid, Vector3 p )
	{
		float u = p.y + Half, v = p.z - bottom;
		int column = (int)MathF.Floor( u ), row = (int)MathF.Floor( v );
		float sum = 0, total = 0;
		for ( int r = row; r <= row + 1; r++ )
			for ( int c = column; c <= column + 1; c++ )
			{
				if ( r < 0 || r >= rows || c < 0 || c >= Across ) continue;
				float value = grid[r * Across + c];
				if ( MathF.Abs( value ) >= -None ) continue;
				float w = (1 - MathF.Abs( u - c )) * (1 - MathF.Abs( v - r ));
				sum += value * w;
				total += w;
			}
		return total > 0.01f ? sum / total : null;
	}
}
