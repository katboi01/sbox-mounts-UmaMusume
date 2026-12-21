using Sandbox.Movement;
using Sandbox.Rendering;

namespace UnrealEngine4.SecurityBreach;

/// <summary>
/// What a player needs to climb into Freddy and walk around as him. The host decides who's in which Freddy, and keeps him where the player
/// is. The player's own machine moves the two, and shows the game's animations of getting in and out through their eyes.
/// </summary>
[Title( "Freddy Suit" ), Category( "Security Breach" )]
public sealed class FreddySuit : Component, ICameraModifier, Component.IDamageable.IEvents
{
	public enum States { Outside, Entering, Inside, Exiting }

	/// <summary>How long the battery lasts and takes to charge, in seconds.</summary>
	internal const float BatteryTime = 180, RechargeTime = 60;
	const string EnterClip = "Freddy_EnterFreddy", ExitClip = "Freddy_ExitFreddy", SmashClip = "Freddy_1stPerson_Smash";
	const string IdleArms = "Freddy_Walk_1stPerson", WalkArms = "Freddy_Walk_1stPerson", RunArms = "Freddy_Jog_FWD";
	const float EnterTime = 4.33f, ExitTime = 2.67f, BlendTime = 0.4f, UseRange = 160;

	// These are the game's, in our units.
	const float WalkSpeed = 187, RunSpeed = 236, ArmsWalkPace = 69, ArmsRunPace = 174;
	const float SmashInterval = 0.6f, SmashDamage = 60, SmashReach = 85;

	/// <summary>Where the arms are from the camera.</summary>
	static readonly Vector3 armsOffset = Formats.Space.Position( new( -7.79f, 0, -197.5f ) );

	/// <summary>What the game adds to the camera while getting in and out.</summary>
	static readonly Transform hatchCamera = new( Formats.Space.Position( new( 0, 0, -3 ) ), Formats.Space.Rotate( new( 0, 0, -0.70711f, 0.70711f ) ) );

	[Sync] public States State { get; private set; }
	[Sync] public GameObject FreddyObject { get; private set; }

	TimeSince sinceState, sinceSmash = 10, sinceSmashed = 10;
	CameraView from;
	bool isBodyChanged, isHidden, hadShadows, isLeaving;

	/// <summary>The host waits for the player's machine to leave.</summary>
	bool isExitSent;
	(float Radius, float Height, float Eyes, float Walk, float Run, float Jump, float Step, bool ThirdPerson, bool Steps, string Duck) body;
	SkinnedModelRenderer arms;
	static TimeSince sinceAdded = 10;

	internal PlayerController Player => GetComponent<PlayerController>();
	AnimatronicNpc Freddy => FreddyObject.IsValid() ? FreddyObject.GetComponent<AnimatronicNpc>() : null;
	BaseInventoryComponent Inventory => GetComponent<BaseInventoryComponent>();

	/// <summary>Everyone adds this to their own player, so it's theirs over the network.</summary>
	internal static void AddToLocalPlayer( Scene scene )
	{
		if ( sinceAdded < 1 && sinceAdded >= 0 ) return;
		sinceAdded = 0;
		foreach ( var player in scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( player.IsProxy || player.GetComponent<FreddySuit>().IsValid() ) continue;
			player.AddComponent<FreddySuit>();
			if ( player.GameObject.Network.Active ) player.GameObject.Network.Refresh();
		}
	}

	// ---- Getting in ----

	internal void Enter( AnimatronicNpc freddy )
	{
		if ( !IsProxy && State == States.Outside && freddy.IsValid() ) RequestEnter( freddy.GameObject );
	}

	[Rpc.Host]
	void RequestEnter( GameObject target )
	{
		if ( Rpc.Caller != (Network.Owner ?? Connection.Local) || State != States.Outside || !target.IsValid() ) return;
		if ( target.GetComponent<AnimatronicNpc>() is not { CanEnter: true } freddy || target.WorldPosition.Distance( WorldPosition ) > UseRange ) return;
		freddy.Admit( GameObject );
		var direction = (WorldPosition - target.WorldPosition).WithZ( 0 );
		if ( direction.Length > 1 ) target.WorldRotation = Rotation.LookAt( direction );
		freddy.Play( EnterClip, EnterTime );
		freddy.PlayHatch( true );
		Inventory?.ForceHolster();
		Begin( States.Entering, target );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void Begin( States state, GameObject freddy )
	{
		State = state;
		FreddyObject = freddy;
		sinceState = 0;
		isLeaving = false;
		if ( Scene.Camera is { } camera ) from = new() { Position = camera.WorldPosition, Rotation = camera.WorldRotation, FieldOfView = camera.FieldOfView, ZNear = camera.ZNear };
		Lock( true );
	}

	void Drive()
	{
		var player = Player;
		player.WorldPosition = FreddyObject.WorldPosition;
		player.EyeAngles = new( 0, FreddyObject.WorldRotation.Yaw(), 0 );
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		State = States.Inside;
		sinceState = 0;
		Lock( false );
		Started();
	}

	[Rpc.Host]
	void Started()
	{
		if ( Rpc.Caller != (Network.Owner ?? Connection.Local) || Freddy is not { } freddy || freddy.Pilot != GameObject ) return;
		freddy.StopAction();
		freddy.PlayHatch( false );
	}

	// ---- Getting out ----

	[Rpc.Host]
	internal void RequestExit()
	{
		if ( Rpc.Caller != (Network.Owner ?? Connection.Local) && !Rpc.Caller.IsHost ) return;
		if ( State != States.Inside || Freddy is not { } freddy || freddy.Pilot != GameObject || isExitSent ) return;
		isExitSent = true;
		freddy.Animation?.SetMove( Vector3.Zero );
		freddy.Play( ExitClip, ExitTime );
		freddy.PlayHatch( true );
		Begin( States.Exiting, FreddyObject );
	}

	void StepOut()
	{
		RestoreBody();
		var player = Player;
		var freddy = FreddyObject.WorldTransform;
		// In front of him if there's space, or else wherever there is.
		var spots = new[] { 0f, 45, -45, 90, -90, 135, -135, 180 }.Select( yaw => freddy.Position + Rotation.FromYaw( freddy.Rotation.Yaw() + yaw ).Forward * 45 );
		foreach ( var spot in spots )
		{
			var trace = Scene.Trace.Box( BBox.FromHeightAndRadius( 60, 14 ), freddy.Position + Vector3.Up * 12, spot + Vector3.Up * 12 )
				.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( FreddyObject ).WithoutTags( "trigger" ).Run();
			if ( trace.Hit ) continue;
			player.WorldPosition = spot + Vector3.Up * 2;
			break;
		}
		player.EyeAngles = new( 0, freddy.Rotation.Yaw(), 0 );
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		State = States.Outside;
		Lock( false );
		Left();
	}

	[Rpc.Host]
	void Left()
	{
		if ( Rpc.Caller != (Network.Owner ?? Connection.Local) ) return;
		isExitSent = false;
		if ( Freddy is not { } freddy || freddy.Pilot != GameObject ) return;
		freddy.StopAction();
		freddy.PlayHatch( false );
		freddy.Pilot = null;
	}

	/// <summary>For the host, when there's no Freddy anymore to climb out of.</summary>
	internal void ForceOut()
	{
		isExitSent = false;
		if ( Freddy is { } freddy ) freddy.Pilot = null;
		if ( IsValid && !GameObject.IsDestroyed ) Out();
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void Out()
	{
		if ( State == States.Outside ) return;
		RestoreBody();
		State = States.Outside;
		FreddyObject = null;
		Lock( false );
	}

	// ---- Every frame ----

	protected override void OnUpdate()
	{
		if ( Player is not { } player ) return;
		Hide( player, State != States.Outside );
		// Everyone has to know how large the player is.
		if ( State == States.Inside && !isBodyChanged ) ChangeBody( player );
		else if ( State != States.Inside && isBodyChanged ) RestoreBody();
		if ( IsProxy ) return;

		if ( State != States.Outside && !FreddyObject.IsValid() )
		{
			Out();
			return;
		}
		switch ( State )
		{
			case States.Entering:
				HoldStill( player );
				if ( sinceState >= EnterTime ) Drive();
				break;
			case States.Inside:
				if ( sinceState > 0.5f && !isLeaving && player.IsOnGround && Input.Pressed( player.UseButton ) )
				{
					isLeaving = true;
					RequestExit();
				}
				if ( Input.Pressed( "attack1" ) && sinceSmash > SmashInterval )
				{
					sinceSmash = 0;
					Smash( player.EyeAngles );
				}
				break;
			case States.Exiting:
				HoldStill( player );
				if ( sinceState >= ExitTime ) StepOut();
				break;
		}
		UpdateArms( player );
	}

	/// <summary>Keeps the player with Freddy, without gathering speed as if they fell.</summary>
	void HoldStill( PlayerController player )
	{
		player.WorldPosition = FreddyObject.WorldPosition;
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
	}

	[Rpc.Host]
	void Smash( Angles aim )
	{
		if ( Rpc.Caller != (Network.Owner ?? Connection.Local) || State != States.Inside || sinceSmashed < SmashInterval * 0.8f || Freddy is not { } freddy ) return;
		sinceSmashed = 0;
		freddy.PlaySwing();
		var eye = freddy.EyePosition;
		var trace = Scene.Trace.Ray( eye, eye + aim.ToRotation().Forward * SmashReach ).Radius( 12 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( FreddyObject ).WithoutTags( "trigger" ).UseHitboxes().Run();
		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		freddy.Hurt( trace.GameObject, SmashDamage, eye, trace.EndPosition, GameObject );
		if ( trace.Body.IsValid() ) trace.Body.ApplyImpulseAt( trace.EndPosition, aim.ToRotation().Forward * SmashDamage * 200 );
	}

	void Lock( bool isLocked )
	{
		if ( Player is { } player ) player.UseInputControls = player.UseLookControls = !isLocked;
	}

	void Hide( PlayerController player, bool hide )
	{
		if ( player.Renderer.IsValid() && player.Renderer.RenderOptions.Game == hide )
			foreach ( var renderer in player.Renderer.GetComponentsInChildren<ModelRenderer>( true ) ) renderer.RenderOptions.Game = !hide;
		if ( hide == isHidden ) return;
		isHidden = hide;
		if ( hide ) hadShadows = player.CastShadowsInFirstPerson;
		player.CastShadowsInFirstPerson = !hide && hadShadows;
	}

	void ChangeBody( PlayerController player )
	{
		var walk = GetComponent<MoveModeWalk>();
		isBodyChanged = true;
		body = (player.BodyRadius, player.BodyHeight, player.EyeDistanceFromTop, player.WalkSpeed, player.RunSpeed, player.JumpSpeed,
			walk?.StepUpHeight ?? 18, player.ThirdPerson, player.EnableFootstepSounds, player.DuckButton);
		player.BodyRadius = 16;
		player.EyeDistanceFromTop = 8;
		player.BodyHeight = (Freddy?.EyeHeight ?? 82) + 8;
		player.WalkSpeed = WalkSpeed;
		player.RunSpeed = RunSpeed;
		player.JumpSpeed = 0;
		player.DuckButton = null;
		player.IsDucking = false;
		player.EnableFootstepSounds = false;
		player.ThirdPerson = false;
	}

	void RestoreBody()
	{
		if ( !isBodyChanged ) return;
		isBodyChanged = false;
		var player = Player;
		player.BodyRadius = body.Radius;
		player.BodyHeight = body.Height;
		player.EyeDistanceFromTop = body.Eyes;
		player.WalkSpeed = body.Walk;
		player.RunSpeed = body.Run;
		player.JumpSpeed = body.Jump;
		player.DuckButton = body.Duck;
		player.EnableFootstepSounds = body.Steps;
		player.ThirdPerson = body.ThirdPerson;
	}

	/// <summary>Freddy takes the hits while there's someone inside.</summary>
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || e.Victim != GameObject || State == States.Outside || e.DamageInfo is null || Freddy is not { Health: >= 1 } freddy ) return;
		e.Cancelled = true;
		((Component.IDamageable)freddy).OnDamage( e.DamageInfo );
	}

	protected override void OnDestroy()
	{
		if ( arms.IsValid() ) arms.GameObject.Destroy();
		if ( Networking.IsHost && Freddy is { } freddy && freddy.Pilot == GameObject )
		{
			freddy.Pilot = null;
			freddy.StopAction();
		}
	}

	// ---- The view ----

	int ICameraModifier.CameraOrder => 150;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( IsProxy || camera != Scene.Camera || State is not (States.Entering or States.Exiting) ) return;
		if ( Freddy?.Renderer is not { } renderer || !Jumpscare.FindCamera( renderer, out var bone ) ) return;
		var socket = new Transform( bone.Position, bone.Rotation * Jumpscare.Turn( Animatronic.Find( "freddy" ).Camera ) );
		var target = socket.ToWorld( hatchCamera );
		float blend = Math.Clamp( sinceState / BlendTime, 0, 1 );
		blend = blend * blend * (3 - 2 * blend);
		view.Position = Vector3.Lerp( from.Position, target.Position, blend );
		view.Rotation = Rotation.Slerp( from.Rotation, target.Rotation, blend );
		// He's all around the camera.
		view.ZNear = 1;
	}

	void ICameraModifier.PostCameraSetup( CameraComponent camera, in CameraView view )
	{
		if ( IsProxy || camera != Scene.Camera || !arms.IsValid() ) return;
		arms.WorldTransform = new( view.Position + view.Rotation * (Facing * armsOffset), view.Rotation * Facing );
	}

	/// <summary>From the way that models face to the way that cameras do.</summary>
	static Rotation Facing => Rotation.LookAt( SkeletalModelLoader.Forward ).Inverse;

	void UpdateArms( PlayerController player )
	{
		bool isShown = State == States.Inside && !player.ThirdPerson && Freddy?.ArmsModel is { Length: > 0 };
		if ( isShown != arms.IsValid() )
		{
			if ( arms.IsValid() )
			{
				arms.GameObject.Destroy();
				arms = null;
				return;
			}
			var go = new GameObject( true, "Freddy's arms" ) { NetworkMode = NetworkMode.Never };
			go.Tags.Add( "firstperson" );
			arms = go.AddComponent<SkinnedModelRenderer>();
			arms.Model = Model.Load( Freddy.ArmsModel );
			arms.UseAnimGraph = false;
			arms.RenderOptions.Game = false;
			arms.RenderOptions.Overlay = true;
			arms.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		if ( !arms.IsValid() || arms.SceneModel is null ) return;
		float speed = player.Velocity.WithZ( 0 ).Length;
		bool isSmash = sinceSmash < 0.23f, isRun = speed > (WalkSpeed + RunSpeed) / 2;
		string clip = isSmash ? SmashClip : speed < 10 ? IdleArms : isRun ? RunArms : WalkArms;
		var sequence = arms.Sequence;
		if ( sequence.Name != clip )
		{
			sequence.Blending = true;
			sequence.Name = clip;
			sequence.Time = 0;
		}
		sequence.Looping = !isSmash;
		// There's no clip for standing, so he takes the pose of a slow walk.
		sequence.PlaybackRate = isSmash ? 1 : speed < 10 ? 0.1f : Math.Min( speed / (isRun ? ArmsRunPace : ArmsWalkPace), 1.6f );
	}

	protected override void OnPreRender()
	{
		if ( IsProxy || State != States.Inside || Scene.Camera is not { } camera || Freddy is not { } freddy ) return;
		var hud = camera.Hud;
		float scale = Screen.Height / 1080f, width = 260 * scale, height = 14 * scale;
		var frame = new Rect( 48 * scale, Screen.Height - 150 * scale, width, height );
		var color = freddy.Battery < 0.2f ? Color.Red : new Color( 0.3f, 0.85f, 1 );
		hud.DrawRect( frame.Grow( 3 * scale ), Color.Black.WithAlpha( 0.6f ) );
		hud.DrawRect( frame with { Width = width * freddy.Battery }, color );
		hud.DrawText( new TextRendering.Scope( $"Battery {freddy.Battery:P0}    Freddy {Math.Max( freddy.Health, 0 ):0}", Color.White, 20 * scale ),
			new Rect( frame.Left, frame.Top - 32 * scale, width * 2, 28 * scale ), TextFlag.LeftCenter );
	}
}
