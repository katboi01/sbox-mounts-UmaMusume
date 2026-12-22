namespace UnrealEngine4.SecurityBreach;

/// <summary>The player's own hands holding something. They're s&amp;box's, posed by one of its weapons that isn't shown.</summary>
[Title( "Equipment View" ), Category( "Security Breach" )]
public sealed class EquipmentView : BaseWeaponModel
{
	const string GripBone = "weapon_root_children";
	const float RunSpeed = 200, StrideRate = 0.045f, Sway = 0.25f, KickLength = 0.25f;

	/// <summary>Where the item is when the game has no animations for hands, so there are none.</summary>
	static readonly Vector3 handless = new( 15, -5, -5 );

	/// <summary>The animation graph of the weapon that poses the hands. Only games with weapons have these.</summary>
	[Property] public string Graph { get; set; }

	[Property] public SkinnedModelRenderer Hands { get; set; }

	/// <summary>The object with the item, which follows the hands.</summary>
	[Property] public GameObject Held { get; set; }

	/// <summary>Where the item is from the bone that holds the weapon.</summary>
	[Property] public Transform Grip { get; set; } = global::Transform.Zero;

	/// <summary>How far using the item pushes it back.</summary>
	[Property] public float Kick { get; set; }

	/// <summary>How fast the player walks.</summary>
	public float Speed { get; set; }

	Vector3 origin;
	float stride, pace;
	TimeSince sinceUse = 100;
	bool hasHands;

	protected override void OnAwake()
	{
		base.OnAwake();
		if ( !Renderer.IsValid() ) return;
		origin = Renderer.LocalPosition;
		var graph = ResourceLibrary.Get<Sandbox.Animation.Graph>( Graph );
		hasHands = graph.IsValid();
		if ( hasHands ) Renderer.Animation.Graph = graph;
		if ( Hands.IsValid() ) Hands.Enabled = hasHands;
		Hold();
	}

	/// <summary>
	/// Attaches the item to the bone's own object. Where bones are in the world is only known from before the view moved along with the
	/// player, so anything placed there stays behind while walking.
	/// </summary>
	void Hold()
	{
		if ( !Held.IsValid() ) return;
		if ( hasHands ) Renderer.CreateBoneObjects = true;
		var bone = hasHands ? Renderer.GetBoneObject( GripBone ) : null;
		Held.SetParent( bone.IsValid() ? bone : Renderer.GameObject, false );
		Held.LocalTransform = bone.IsValid() ? Grip : new Transform( handless, Grip.Rotation );
	}

	public override void OnAttack( Vector3? hit, Vector3? start )
	{
		base.OnAttack( hit, start );
		sinceUse = 0;
	}

	/// <summary>Things charge by themselves, there's no magazine to change.</summary>
	public override void OnReloadStart() { }

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() ) return;
		pace = pace.LerpTo( Math.Min( Speed / RunSpeed, 1.3f ), Math.Min( Time.Delta * 8, 1 ) );
		stride += Speed * StrideRate * Time.Delta;
		float kick = sinceUse < KickLength ? MathF.Sin( MathF.PI * MathF.Sqrt( sinceUse / KickLength ) ) * Kick : 0;
		Renderer.LocalPosition = origin + new Vector3( -kick, MathF.Sin( stride ) * Sway * pace, -MathF.Abs( MathF.Cos( stride ) ) * Sway * pace );
	}
}
