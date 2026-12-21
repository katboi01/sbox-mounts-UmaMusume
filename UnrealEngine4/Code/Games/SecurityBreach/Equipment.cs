using Sandbox.Rendering;

namespace UnrealEngine4.SecurityBreach;

/// <summary>Something that Gregory carries. It works without ammunition, but takes time to charge.</summary>
public abstract class Equipment : BaseCombatWeapon
{
	[Property] public ModelRenderer PickupRenderer { get; set; }
	[Property] public List<string> UseSounds { get; set; } = [];
	[Property] public List<string> EmptySounds { get; set; } = [];
	[Property] public List<string> ChargedSounds { get; set; } = [];

	/// <summary>How much is charged, from 0 to 1.</summary>
	protected abstract float Charge { get; }

	protected override void OnEnabled()
	{
		base.OnEnabled();
		UpdatePickup();
	}

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		UpdatePickup();
	}

	void UpdatePickup()
	{
		if ( PickupRenderer.IsValid() ) PickupRenderer.Enabled = !IsHeld;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel.IsValid() && ViewModel.GetComponentInChildren<EquipmentView>( true ) is { } view && Owner is { } player )
			view.Speed = player.IsOnGround ? player.Velocity.WithZ( 0 ).Length : 0;
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( ViewModel.IsValid() ) ViewModel.WorldTransform = new( view.Position, view.Rotation );
	}

	/// <summary>Where light comes from, for whoever watches.</summary>
	protected Vector3 Muzzle
	{
		get
		{
			var model = !IsProxy && Owner is { ThirdPerson: false } ? ViewModel : WorldModel;
			var muzzle = model.IsValid() ? model.GetComponentInChildren<BaseWeaponModel>( true )?.MuzzleGameObject : null;
			return muzzle.IsValid() ? muzzle.WorldPosition : WorldPosition;
		}
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		base.DrawHud( painter, center );
		if ( Charge >= 1 ) return;
		using var scope = painter.Scope();
		float scale = painter.Bounds.Height / 1080, width = 90 * scale;
		var start = center + new Vector2( -width / 2, 45 * scale );
		painter.Stroke = Stroke.Solid( Color.Black.WithAlpha( 0.6f ), 8 * scale );
		painter.Line( start, start + Vector2.Right * width );
		painter.Stroke = Stroke.Solid( new Color( 1, 0.64f, 0.1f ), 5 * scale );
		if ( Charge > 0 ) painter.Line( start, start + Vector2.Right * width * Charge );
	}
}

/// <summary>Fires harmless light at people, which isn't harmless to animatronics.</summary>
[Title( "Fazer Blaster" ), Category( "Security Breach" )]
public sealed class FazerBlaster : Equipment
{
	const float Range = 4000, HitDamage = 12, BodyStun = 2, HeadStun = 5, BeamTime = 0.12f, FlashTime = 0.25f, FlashRadius = 206;
	static readonly Color beamColor = Color.FromBytes( 255, 0, 80 );

	TimeSince sinceReload = 100;
	bool wasReloading;

	protected override float Charge => IsReloading ? Math.Min( sinceReload / ReloadTime, 0.99f ) : 1;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsReloading == wasReloading ) return;
		wasReloading = IsReloading;
		if ( IsReloading ) sinceReload = 0;
		else if ( Clip1 >= ClipMaxSize ) Sounds.Play( GameObject, ChargedSounds, 0.6f );
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( Clip1 == 0 && !IsReloading && CanReload() ) Reload();
	}

	public override void PrimaryAttack()
	{
		NextPrimaryFire = PrimaryDelay;
		TakePrimaryAmmo( 1 );
		var ray = AimRay;
		var hit = Scene.Trace.Ray( ray, Range ).IgnoreGameObjectHierarchy( Owner.IsValid() ? Owner.GameObject : GameObject )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes().Run();
		ShootEffects();
		Shoot( ray.Position, hit.EndPosition, hit.Hit ? hit.GameObject : null, hit.Hitbox?.Tags.Has( "head" ) == true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Shoot( Vector3 start, Vector3 end, GameObject target, bool isHead )
	{
		Show( end );
		if ( !target.IsValid() || start.Distance( WorldPosition ) > 200 || start.Distance( end ) > Range + 10 ) return;
		Blinded.Stun( target, isHead ? HeadStun : BodyStun );
		// It's a toy to anyone else.
		if ( target.GetComponentInParent<PlayerController>().IsValid() ) return;
		var damage = new DamageInfo { Damage = HitDamage, Attacker = Attacker, Weapon = GameObject, Origin = start, Position = end };
		damage.Tags.Add( "laser" );
		target.GetComponentInParent<Component.IDamageable>()?.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Show( Vector3 end )
	{
		if ( Application.IsHeadless ) return;
		Sounds.Play( GameObject, UseSounds );
		var start = Muzzle;
		var beam = new GameObject( true, "Fazer beam" ) { NetworkMode = NetworkMode.Never, WorldPosition = start };
		var line = beam.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [start, end];
		line.Color = beamColor;
		line.Width = 0.7f;
		line.Additive = true;
		line.CastShadows = false;
		beam.AddComponent<TemporaryEffect>().DestroyAfterSeconds = BeamTime;
		LightFlash.Show( start, beamColor * 4, FlashRadius, FlashTime );
		LightFlash.Show( end, beamColor * 3, FlashRadius / 2, FlashTime );
	}
}

/// <summary>Its flash stuns every animatronic in front of it.</summary>
[Title( "Faz-Camera" ), Category( "Security Breach" )]
public sealed class FazCamera : Equipment
{
	const float ChargeTime = 10, StunTime = 5, Range = 787, HalfAngle = 45, FlashTime = 0.35f;

	[Sync( SyncFlags.FromHost )] TimeSince SinceFlash { get; set; } = 100;
	bool wasCharged = true;

	protected override float Charge => SinceFlash / ChargeTime;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		bool isCharged = Charge >= 1;
		if ( isCharged && !wasCharged && !IsProxy ) Sounds.Play( GameObject, ChargedSounds, 0.6f, isLocal: true );
		wasCharged = isCharged;
	}

	public override void PrimaryAttack()
	{
		NextPrimaryFire = PrimaryDelay;
		if ( Charge < 1 )
		{
			Sounds.Play( GameObject, EmptySounds, 0.6f, isLocal: true );
			return;
		}
		ShootEffects();
		Flash( AimRay );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Flash( Ray aim )
	{
		if ( Charge < 1 || aim.Position.Distance( WorldPosition ) > 200 ) return;
		SinceFlash = 0;
		Show( aim );
		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().ToArray() )
		{
			var direction = npc.EyePosition - aim.Position;
			if ( direction.Length > Range || Vector3.GetAngle( aim.Forward, direction ) > HalfAngle ) continue;
			if ( Scene.Trace.Ray( aim.Position, npc.EyePosition ).WithTag( "world" ).Run().Hit ) continue;
			Blinded.Stun( npc.GameObject, StunTime );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Show( Ray aim )
	{
		if ( Application.IsHeadless ) return;
		Sounds.Play( GameObject, UseSounds );
		LightFlash.Show( aim.Position + aim.Forward * 12, Color.FromBytes( 255, 225, 170 ) * 12, Range, FlashTime, Rotation.LookAt( aim.Forward ) );
	}
}

/// <summary>Light that's gone right after it shows up.</summary>
[Title( "Light Flash" ), Category( "Security Breach" )]
public sealed class LightFlash : Component
{
	Light light;
	Color color;
	float length;
	TimeSince start = 0;

	/// <summary>It shines everywhere unless there's a direction.</summary>
	internal static void Show( Vector3 position, Color color, float radius, float length, Rotation? direction = null )
	{
		var go = new GameObject( true, "Flash" ) { NetworkMode = NetworkMode.Never, WorldPosition = position };
		var flash = go.AddComponent<LightFlash>();
		(flash.color, flash.length) = (color, length);
		if ( direction is { } rotation )
		{
			go.WorldRotation = rotation;
			var spot = go.AddComponent<SpotLight>();
			(spot.ConeInner, spot.ConeOuter, spot.Radius) = (19, 45, radius);
			flash.light = spot;
		}
		else
		{
			var point = go.AddComponent<PointLight>();
			point.Radius = radius;
			flash.light = point;
		}
		flash.light.LightColor = color;
	}

	protected override void OnUpdate()
	{
		if ( start > length ) GameObject.Destroy();
		else light.LightColor = color * (1 - start / length);
	}
}
