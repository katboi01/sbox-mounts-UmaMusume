namespace UnrealEngine4;

/// <summary>A character that walks around by itself. Clips have the names of the game's animations.</summary>
/// <param name="Name">Tells it from those of all the games.</param>
/// <param name="Model">The package with its mesh.</param>
/// <param name="WalkPace">How fast the feet move along the ground as the clip plays, in units per second.</param>
internal sealed record Animatronic( string Name, string Title, string Model, string Idle, string Walk, float WalkPace, string Run, float RunPace, string Jumpscare )
{
	public string Stun { get; init; }

	/// <summary>What it attacks with, where that isn't how the jumpscare looks to its victim.</summary>
	public string Lunge { get; init; } = Jumpscare ?? Run ?? Idle;

	/// <summary>What it plays as an NPC.</summary>
	public string[] Clips => [Idle, Walk, Run, Stun, Lunge];

	/// <summary>The character's name among the switches of footsteps.</summary>
	public string Footsteps { get; init; }
	public string JumpscareSound { get; init; }

	/// <summary>How fast it moves when it runs, where that isn't how fast its feet do. The clip plays faster or slower then.</summary>
	public float RunSpeed { get => runSpeed ?? RunPace; init => runSpeed = value; }
	readonly float? runSpeed;

	/// <summary>The bone that the camera stays in front of in its jumpscare, where the clip doesn't move the camera.</summary>
	public string Face { get; init; }
	public float Health { get; init; } = 400;
	public float Damage { get; init; } = 35;
	public float Radius { get; init; } = 16;
	public float Reach { get; init; } = 70;

	/// <summary>Only runs from danger, and can't be hurt. There's no enemy like this.</summary>
	public bool IsChild { get; init; }

	/// <summary>Players can climb into him.</summary>
	public bool IsSuit { get; init; }

	/// <summary>How the camera sits on the bone that moves it.</summary>
	public static readonly Rotation Camera = new( 0.70711f, 0, 0, 0.70711f );

	/// <summary>Where a model's eyes are, or about where they'd be.</summary>
	public static Vector3 Eyes( Model model ) =>
		model.GetAttachment( "eyes" ) is { } eyes && model.Bones.GetBone( "head" ) is { } head ? head.LocalTransform.PointToWorld( eyes.Position ) : Vector3.Up * model.Bounds.Maxs.z * 0.8f;

	public static Animatronic Find( string name ) => SecurityBreach.Mount.Characters.Concat( HelpWanted.Mount.Characters ).FirstOrDefault( a => a.Name == name );
}
