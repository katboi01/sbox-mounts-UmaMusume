namespace UnrealEngine4.SecurityBreach;

/// <summary>Gregory's hand with something in it, as he sees it himself.</summary>
[Title( "Equipment View" ), Category( "Security Breach" )]
public sealed class EquipmentView : BaseWeaponModel
{
	const float WalkSpeed = 20, RunSpeed = 200;

	/// <summary>What the game's animations call the item.</summary>
	[Property] public string Item { get; set; }

	/// <summary>The object with the item, which follows the hand.</summary>
	[Property] public GameObject Held { get; set; }

	/// <summary>Where the item is from the wrist.</summary>
	[Property] public Transform Grip { get; set; } = global::Transform.Zero;

	/// <summary>How fast the player walks.</summary>
	public float Speed { get; set; }

	string action;
	TimeUntil actionEnd;
	string clip;

	string Clip( string name ) => $"Gregory_FirstPerson_{name}";

	protected override void OnStart()
	{
		base.OnStart();
		if ( action is null ) Play( $"{Item}_UP", 1.2f );
	}

	public override void OnDeploy()
	{
		base.OnDeploy();
		Play( $"{Item}_UP", 1.2f );
	}

	public override void OnAttack( Vector3? hit, Vector3? origin )
	{
		base.OnAttack( hit, origin );
		Play( $"FIRE_{Item}", 0.55f );
	}

	void Play( string name, float seconds )
	{
		action = Clip( name );
		actionEnd = seconds;
		clip = null;
	}

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || Renderer.SceneModel is null ) return;
		bool isAction = action is not null && actionEnd > 0;
		string name = isAction ? action : Clip( Speed < WalkSpeed ? $"IDLE_{Item}" : Speed < RunSpeed ? $"Walk_{Item}" : $"Run_{Item}" );
		var sequence = Renderer.Sequence;
		if ( clip != name )
		{
			sequence.Blending = true;
			sequence.Name = name;
			sequence.Time = 0;
			clip = name;
		}
		sequence.Looping = !isAction;
	}

	protected override void OnPreRender()
	{
		if ( !Renderer.IsValid() || !Held.IsValid() || !Renderer.TryGetBoneTransform( "hand_L", out var hand ) ) return;
		Held.WorldTransform = hand.WithScale( 1 ).ToWorld( Grip );
	}
}
