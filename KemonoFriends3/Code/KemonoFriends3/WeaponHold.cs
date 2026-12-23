namespace KemonoUnity.KemonoFriends3;

/// <summary>Where a weapon is held when it is up and when it is lowered.</summary>
internal enum HoldPlace
{
	/// <summary>Out in front with straight arms, down in front when lowered.</summary>
	Pistol,
	/// <summary>With its stock at the shoulder, across the body when lowered.</summary>
	Shoulder,
	/// <summary>Resting on top of the shoulder, always.</summary>
	OnShoulder,
	/// <summary>Beside the waist, always.</summary>
	Hip,
	/// <summary>Before the eyes, or before the chest when lowered.</summary>
	Face,
}

/// <summary>
/// How a hand holds a weapon, in the weapon's own space: x along the barrel, y to its left and z up.
/// </summary>
/// <param name="At">What the hand closes around, at the index finger's end of the fist.</param>
/// <param name="Along">The way from the wrist to the knuckles.</param>
/// <param name="Across">The way from the index finger to the others.</param>
/// <param name="Curl">How far the fingers close: 1 around a pistol's grip, less around something thicker.</param>
internal readonly record struct HandHold( Vector3 At, Vector3 Along, Vector3 Across, float Curl = 1 )
{
	public Rotation Rotation { get; } = Rotation.LookAt( Along.Normal, -Across.Normal );
}

/// <summary>
/// How the sandbox's weapons are held, by their hold type. A weapon's model is placed for the citizen's hand, not with
/// its grip at its origin, so these are where the sandbox's human player puts both hands on each of them.
/// </summary>
/// <param name="Left">The other hand's hold, for weapons held with both.</param>
/// <param name="Slide">How far back along the barrel the left hand may hold instead, for arms too short to reach.</param>
internal sealed record WeaponHold( HoldPlace Place, HandHold Right, HandHold Left, float Slide = 0 )
{
	static readonly Vector3 X = Vector3.Forward, Down = Vector3.Down;

	/// <summary>A pistol's grip, straight in the fist.</summary>
	static readonly HandHold grip = new( Vector3.Zero, X, Down );

	/// <summary>A barrel from below: the palm up, and the fingers across it to the right.</summary>
	static HandHold Under( float x, float z ) => new( new( x, 0, z ), new( 0.4f, -0.92f, 0.08f ), new( -0.92f, -0.4f, 0 ), 0.6f );

	static readonly WeaponHold pistol = new( HoldPlace.Pistol, grip with { At = new( 0.1f, 0, -0.4f ) }, new( new( 0.4f, 1, -1.4f ), X, Down ) );
	static readonly WeaponHold rifle = new( HoldPlace.Shoulder, grip with { At = new( -0.7f, 0, -0.7f ) }, Under( 9.4f, 0.9f ), 5.5f );
	static readonly WeaponHold shotgun = new( HoldPlace.Shoulder, grip with { At = new( -1.9f, 0, -1.7f ) }, Under( 10.4f, -0.2f ), 5.5f );
	static readonly WeaponHold launcher = new( HoldPlace.OnShoulder, grip with { At = new( -7.4f, 0, -3.8f ) },
		new( new( 5.6f, 0.4f, -3.8f ), new( 0.9f, -0.43f, 0 ), Down ) );
	static readonly WeaponHold physgun = new( HoldPlace.Hip, new( new( -4.4f, -0.4f, -0.3f ), new( 0.94f, 0.1f, -0.33f ), new( -0.33f, 0, -0.94f ) ),
		new( new( 2.8f, 6.6f, -4.2f ), new( 0.86f, 0, 0.5f ), Vector3.Left ) );
	static readonly WeaponHold camera = new( HoldPlace.Face, new( new( -0.4f, -2.4f, 1.1f ), Vector3.Up, X, 0.5f ),
		new( new( -0.4f, 2.4f, 1.1f ), Vector3.Up, X, 0.5f ) );
	static readonly WeaponHold grenade = new( HoldPlace.Shoulder, new( new( 0.6f, -0.5f, 1.8f ), X, Down, 0.7f ), grip );
	static readonly WeaponHold other = new( HoldPlace.Shoulder, grip, Under( 9.4f, 0.9f ), 5.5f );

	public static WeaponHold Find( string holdType ) => (holdType ?? "").ToLowerInvariant() switch
	{
		var type when type.Contains( "pistol" ) => pistol,
		"rifle" => rifle,
		"smg" => rifle with { Left = Under( 9.4f, 1.8f ) },
		"shotgun" => shotgun,
		"shoulder" or "rpg" => launcher,
		"tool" or "physgun" => physgun,
		"camera" => camera,
		"holditem" => grenade,
		_ => other,
	};
}
