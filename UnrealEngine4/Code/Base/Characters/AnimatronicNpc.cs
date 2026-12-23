using Sandbox.Npcs;
using UnrealEngine4.SecurityBreach;

namespace UnrealEngine4;

/// <summary>
/// An animatronic that walks around until it sees an enemy, and lunges at those it catches. The host thinks for it. Everyone else sees its
/// movement and the clips it plays.
/// </summary>
[Title( "Animatronic" ), Category( "Five Nights at Freddy's" )]
public sealed class AnimatronicNpc : BaseNpc, Component.IPressable, Component.IDamageable.IEvents
{
	internal const string ColliderName = "colliders";

	/// <summary>Lunges are the first part of jumpscares, which hit right as they reach the camera.</summary>
	const float StrikeTime = 0.35f, LungeLength = 0.9f, AttackInterval = 1.6f;
	const float LongestFall = 4000;
	const float WanderRadius = 600, FollowDistance = 110, MemoryTime = 6;

	[Property] public string Character { get; set; }
	[Property] public bool IsEnemy { get; set; }
	[Property] public List<string> Steps { get; set; } = [];
	[Property] public List<string> StunSounds { get; set; } = [];
	[Property] public List<string> ScareSounds { get; set; } = [];
	[Property] public List<string> OpenSounds { get; set; } = [];
	[Property] public List<string> CloseSounds { get; set; } = [];
	[Property] public List<string> SwingSounds { get; set; } = [];

	/// <summary>What players see of him from inside.</summary>
	[Property] public string ArmsModel { get; set; }

	[Sync( SyncFlags.FromHost )] public GameObject Leader { get; set; }

	/// <summary>The player inside, from climbing in until being out again.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject Pilot { get; set; }

	/// <summary>From 0 to 1. It's only used up with someone inside.</summary>
	[Sync( SyncFlags.FromHost )] public float Battery { get; set; } = 1;
	[Sync( SyncFlags.FromHost )] string Action { get; set; }
	[Sync( SyncFlags.FromHost )] int ActionCount { get; set; }
	[Sync( SyncFlags.FromHost )] bool IsActionLoop { get; set; }

	Animatronic animatronic;
	internal Animatronic Animatronic => animatronic ??= Animatronic.Find( Character );

	TimeUntil actionEnd, stunEnd, nextWander, nextPath;
	TimeSince sinceAttack = 10, sinceSeen = 100, sinceStep;
	GameObject strikeTarget;
	Vector3 lastSeen;
	int shownAction;
	string clip;
	SoundHandle stunSound;
	readonly bool[] raised = new bool[2];

	/// <summary>Nobody has anything against children.</summary>
	const string ChildFaction = "child";
	const float FleeRange = 420, FleeDistance = 380;

	public override string Faction => Animatronic is { IsChild: true } ? ChildFaction : IsEnemy ? Factions.Monster : Factions.Ally;
	internal bool IsStunned => stunEnd > 0;
	internal bool CanEnter => Animatronic is { IsSuit: true } && !IsEnemy && !Pilot.IsValid() && Health >= 1 && !IsStunned && !IsAirborne && Battery > 0.1f;
	internal FreddySuit PilotSuit => Pilot.IsValid() ? Pilot.GetComponent<FreddySuit>() : null;

	protected override void SetupRelationships()
	{
		if ( Animatronic is { IsChild: true } ) return;
		if ( IsEnemy )
		{
			SetRelationship( Factions.Player, Disposition.Hostile );
			SetRelationship( Factions.Ally, Disposition.Hostile );
			SetRelationship( Factions.Citizen, Disposition.Hostile );
			SetRelationship( Factions.Enemy, Disposition.Hostile );
			return;
		}
		SetRelationship( Factions.Enemy, Disposition.Hostile );
		SetRelationship( Factions.Monster, Disposition.Hostile );
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Land();
		base.OnStart();
		shownAction = ActionCount;
	}

	/// <summary>
	/// NPCs are spawned with the lowest point of their model on the ground. The hands of some reach below it until they move, and they
	/// would stay in the air. Large ones may also be moved over an edge to where there's room.
	/// </summary>
	void Land()
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } model || model.Bounds.Mins.z > -1 ) return;
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * LongestFall )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit && !trace.StartedSolid ) WorldPosition = trace.EndPosition;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Animatronic is { IsSuit: true } && !IsEnemy ) FreddySuit.AddToLocalPlayer( Scene );
		UpdatePiloted();
		Animate();
		UpdateSteps();
	}

	// ---- Thinking, on the host ----

	protected override void Think()
	{
		if ( Animatronic is null || Pilot.IsValid() ) return;
		Battery = Math.Min( Battery + Time.Delta / FreddySuit.RechargeTime, 1 );
		if ( IsStunned )
		{
			strikeTarget = null;
			Movement?.Stop();
			return;
		}
		if ( Action is not null && actionEnd <= 0 ) Action = null;

		if ( strikeTarget.IsValid() )
		{
			Face( strikeTarget.WorldPosition );
			if ( sinceAttack >= StrikeTime ) Strike();
		}
		if ( Action is not null )
		{
			Movement?.Stop();
			return;
		}

		if ( Animatronic.IsChild && Flee() ) return;

		var target = Animatronic.IsChild ? null : Senses?.FindBestTarget();
		if ( target.IsValid() )
		{
			lastSeen = target.WorldPosition;
			sinceSeen = 0;
			Chase( target );
		}
		else if ( sinceSeen < MemoryTime && WorldPosition.Distance( lastSeen ) > Animatronic.Reach ) Go( lastSeen, 20, Animatronic.RunSpeed );
		else if ( Leader.IsValid() )
		{
			float distance = WorldPosition.Distance( Leader.WorldPosition );
			if ( distance > FollowDistance ) Go( Leader.WorldPosition, FollowDistance * 0.8f, distance > 300 ? Animatronic.RunSpeed : Math.Max( Animatronic.WalkPace, 90 ), Leader );
			else Movement?.Stop();
		}
		else if ( nextWander <= 0 )
		{
			nextWander = Game.Random.Float( 6, 14 );
			if ( Scene.NavMesh.GetRandomPoint( WorldPosition, WanderRadius ) is { } point ) Movement?.MoveTo( point, 16, Animatronic.WalkPace );
		}
	}

	void Chase( GameObject target )
	{
		float distance = (target.WorldPosition - WorldPosition).WithZ( 0 ).Length;
		bool isLevel = Math.Abs( target.WorldPosition.z - WorldPosition.z ) < 90;
		if ( distance > Animatronic.Reach || !isLevel )
		{
			Go( target.WorldPosition, Animatronic.Reach * 0.7f, Animatronic.RunSpeed, target );
			return;
		}
		Movement?.Stop();
		Face( target.WorldPosition );
		if ( sinceAttack < AttackInterval ) return;
		sinceAttack = 0;
		strikeTarget = target;
		Play( Animatronic.Lunge, LungeLength );
	}

	/// <summary>Runs from the nearest animatronic that's up to something. Returns whether there is one.</summary>
	bool Flee()
	{
		var danger = Scene.GetAllComponents<AnimatronicNpc>().Where( n => n.IsEnemy && n.Health >= 1 && !n.IsStunned && n.WorldPosition.Distance( WorldPosition ) < FleeRange )
			.MinBy( n => n.WorldPosition.Distance( WorldPosition ) );
		if ( danger is null ) return false;
		if ( nextPath > 0 ) return true;
		var away = (WorldPosition - danger.WorldPosition).WithZ( 0 ).Normal;
		if ( away.Length < 0.5f ) away = WorldRotation.Forward;
		// Straight away from it, or to the side when there's a wall.
		foreach ( float yaw in new[] { 0f, 50, -50, 95, -95 } )
		{
			var goal = WorldPosition + Rotation.FromYaw( yaw ) * away * FleeDistance;
			if ( Scene.NavMesh.GetClosestPoint( goal, 120 ) is not { } point || point.Distance( WorldPosition ) < FleeDistance / 3 ) continue;
			nextPath = 0.5f;
			Movement?.MoveTo( point, 16, Animatronic.RunSpeed * 1.4f );
			break;
		}
		return true;
	}

	void Go( Vector3 goal, float stop, float speed, GameObject target = null )
	{
		if ( nextPath > 0 ) return;
		nextPath = 0.3f;
		Movement?.MoveTo( goal, stop, speed, target );
	}

	void Face( Vector3 point )
	{
		var direction = (point - WorldPosition).WithZ( 0 );
		if ( direction.Length > 1 ) WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( direction ), Math.Min( Time.Delta * 12, 1 ) );
	}

	void Strike()
	{
		var target = strikeTarget;
		strikeTarget = null;
		var start = EyePosition;
		var end = target.GetBounds().Center;
		if ( (target.WorldPosition - WorldPosition).WithZ( 0 ).Length > Animatronic.Reach + 30 ) return;
		var trace = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( GameObject ).WithTag( "world" ).Run();
		if ( trace.Hit ) return;
		Hurt( target, Animatronic.Damage, start, end );
	}

	internal void Hurt( GameObject target, float amount, Vector3 origin, Vector3 position, GameObject attacker = null )
	{
		var damage = new DamageInfo { Damage = amount, Attacker = attacker ?? GameObject, Weapon = GameObject, Origin = origin, Position = position,
			Impulse = (position - origin).WithZ( 0 ).Normal * amount * 300 };
		damage.Tags.Add( "melee" );
		target.GetComponentInParent<Component.IDamageable>()?.OnDamage( damage );
	}

	/// <summary>Shuts it down for a while.</summary>
	public void Stun( float seconds )
	{
		if ( !Networking.IsHost || Health < 1 || Pilot.IsValid() || Animatronic is null or { IsChild: true } ) return;
		stunEnd = Math.Max( stunEnd, seconds );
		strikeTarget = null;
		Movement?.Stop();
		if ( Action != StunClip ) Play( StunClip, seconds, isLoop: true );
		actionEnd = stunEnd;
	}

	string StunClip => Animatronic.Stun ?? Animatronic.Idle;

	internal void Play( string name, float seconds, bool isLoop = false )
	{
		Action = name;
		IsActionLoop = isLoop;
		ActionCount++;
		actionEnd = seconds;
	}

	internal void StopAction() => Action = null;

	protected override void OnDamaged( Component.IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		var attacker = e.Instigator;
		if ( !attacker.IsValid() || attacker == GameObject || attacker == Pilot || Health < 1 ) return;
		// Friends forgive players.
		if ( !IsEnemy && attacker.GetComponent<PlayerController>().IsValid() ) return;
		SetRelationship( attacker, Disposition.Hostile, 10 );
		lastSeen = attacker.WorldPosition;
		sinceSeen = 0;
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( e.Victim == GameObject && Animatronic is { IsChild: true } ) e.Cancelled = true;
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent e )
	{
		PilotSuit?.ForceOut();
		base.OnDeath( e );
	}

	protected override void OnDestroy()
	{
		// The body stays, but nothing moves parts without physics anymore, such as fingers and faces.
		if ( Renderer.IsValid() && Health < 1 ) Renderer.Sequence.PlaybackRate = 0;
		stunSound?.Stop();
		if ( Networking.IsHost ) PilotSuit?.ForceOut();
		base.OnDestroy();
	}

	/// <summary>The host tells the victim of a killing blow about it.</summary>
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( !Networking.IsHost || !IsEnemy || !e.Victim.IsValid() || e.DamageInfo?.Attacker != GameObject ) return;
		if ( !e.Victim.GetComponent<PlayerController>().IsValid() ) return;
		using ( Rpc.FilterInclude( e.Victim.Network.Owner ?? Connection.Local ) ) Scare( e.Victim.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Scare( Vector3 victim )
	{
		var direction = (victim - WorldPosition).WithZ( 0 );
		var place = new Transform( WorldPosition, Rotation.LookAt( direction.Length > 1 ? direction : WorldRotation.Forward ) );
		Jumpscare.Show( Scene, Animatronic, Renderer.Model, place, victim, ScareSounds, Renderer );
	}

	// ---- What everyone sees ----

	void Animate()
	{
		if ( Animatronic is null || !Renderer.IsValid() || Renderer.SceneModel is null ) return;
		var velocity = Animation?.MoveVelocity.WithZ( 0 ) ?? Vector3.Zero;
		float speed = velocity.Length;
		string name;
		float rate = 1;
		bool isLoop = true;
		if ( Action is not null ) (name, isLoop) = (Action, IsActionLoop);
		else if ( speed < 8 )
		{
			name = Animatronic.Idle;
			// Some have nothing to do while they wait, and only sway in the middle of a step.
			if ( name == Animatronic.Walk ) rate = 0.15f;
		}
		else
		{
			// Halfway in how many times faster it is, as some walk very slowly.
			bool isRun = speed > MathF.Sqrt( Animatronic.WalkPace * Animatronic.RunSpeed );
			name = (isRun ? Animatronic.Run : Animatronic.Walk) ?? Animatronic.Idle;
			if ( name != Animatronic.Idle ) rate = Math.Clamp( speed / (isRun ? Animatronic.RunPace : Animatronic.WalkPace), 0.5f, 2 );
			if ( velocity.Dot( WorldRotation.Forward ) < -speed * 0.5f ) rate = -rate;
		}
		var sequence = Renderer.Sequence;
		if ( clip != name || (Action is not null && shownAction != ActionCount) )
		{
			sequence.Blending = true;
			sequence.Name = name;
			sequence.Time = 0;
			clip = name;
		}
		shownAction = ActionCount;
		sequence.Looping = isLoop;
		sequence.PlaybackRate = rate;

		bool isStunShown = Action is not null && Action == StunClip;
		if ( isStunShown == stunSound.IsValid() ) return;
		if ( isStunShown && StunSounds.Count > 0 ) stunSound = PlayFrom( StunSounds, 0.5f );
		else
		{
			stunSound?.Stop( 0.2f );
			stunSound = null;
		}
	}

	/// <summary>Steps are heard as ankles come down.</summary>
	void UpdateSteps()
	{
		if ( Steps.Count == 0 || !Renderer.IsValid() || (Animation?.MoveVelocity.Length ?? 0) < 20 ) return;
		for ( int i = 0; i < 2; i++ )
		{
			if ( !Renderer.TryGetBoneTransform( i == 0 ? "ankle_L" : "ankle_R", out var ankle ) || Renderer.Model.Bones.GetBone( i == 0 ? "ankle_L" : "ankle_R" ) is not { } bone ) continue;
			float height = ankle.Position.z - WorldPosition.z - bone.LocalTransform.Position.z;
			if ( height > 3 ) raised[i] = true;
			else if ( raised[i] && height < 1.5f && sinceStep > 0.12f )
			{
				raised[i] = false;
				sinceStep = 0;
				PlayFrom( Steps, 0.6f );
			}
		}
	}

	SoundHandle PlayFrom( List<string> sounds, float volume = 1 ) => Sounds.Play( GameObject, sounds, volume );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void PlayHatch( bool isOpen ) => PlayFrom( isOpen ? OpenSounds : CloseSounds );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void PlaySwing() => PlayFrom( SwingSounds );

	// ---- With a player inside ----

	/// <summary>Holds still for a player to climb in. He follows them once they're out.</summary>
	internal void Admit( GameObject player )
	{
		EndCurrentSchedule();
		Movement?.Stop();
		Animation?.ClearLookTarget();
		strikeTarget = null;
		Pilot = Leader = player;
	}

	/// <summary>Goes where the player inside goes. Their body takes the place of his in collisions.</summary>
	void UpdatePiloted()
	{
		var suit = PilotSuit;
		bool isInside = suit is { State: FreddySuit.States.Inside };
		if ( GameObject.Children.FirstOrDefault( c => c.Name == ColliderName ) is { } colliders ) colliders.Enabled = !Pilot.IsValid();
		if ( Renderer.IsValid() )
		{
			if ( Renderer.GetComponent<ModelHitboxes>( true ) is { } hitboxes ) hitboxes.Enabled = !isInside;
			var shadows = isInside && !suit.IsProxy && suit.Player is { ThirdPerson: false } ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
			if ( Renderer.RenderType != shadows ) Renderer.RenderType = shadows;
		}
		if ( !Networking.IsHost ) return;
		if ( Pilot is not null && !Pilot.IsValid() )
		{
			Pilot = null;
			StopAction();
		}
		if ( !isInside ) return;
		if ( Action is not null && actionEnd <= 0 ) Action = null;
		WorldPosition = suit.WorldPosition;
		WorldRotation = Rotation.FromYaw( suit.Player.EyeAngles.yaw );
		GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
		Animation?.SetMove( suit.Player.Velocity.WithZ( 0 ) );
		Battery = Math.Max( Battery - Time.Delta / FreddySuit.BatteryTime, 0 );
		if ( Battery <= 0 ) suit.RequestExit();
	}

	// ---- Using ----

	bool Component.IPressable.CanPress( Component.IPressable.Event e ) => !IsEnemy && !Pilot.IsValid() && Health >= 1;

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e )
	{
		if ( IsEnemy || Pilot.IsValid() || Animatronic is null ) return null;
		if ( Animatronic.IsSuit )
			return CanEnter ? new( $"Enter {DisplayName}", "login", $"Battery {Battery:P0}" ) : new( DisplayName, "battery_charging_full", $"Recharging, {Battery:P0}" );
		return Leader == e.Source.GameObject ? new( $"Tell {DisplayName} to stay", "pan_tool", "" ) : new( $"Ask {DisplayName} to follow", "directions_walk", "" );
	}

	bool Component.IPressable.Press( Component.IPressable.Event e )
	{
		if ( Animatronic is not { IsSuit: true } )
		{
			Follow( e.Source.GameObject );
			return true;
		}
		e.Source.GetComponentInParent<FreddySuit>()?.Enter( this );
		return true;
	}

	[Rpc.Host]
	void Follow( GameObject source )
	{
		if ( IsEnemy || !source.IsValid() || source.GetComponentInParent<PlayerController>() is not { } player || player.Network.Owner != Rpc.Caller ) return;
		if ( player.WorldPosition.Distance( WorldPosition ) > 250 ) return;
		Leader = Leader == player.GameObject ? null : player.GameObject;
		Movement?.Stop();
	}
}
