using UnrealEngine4.Formats;

namespace UnrealEngine4.SecurityBreach;

/// <summary>One of the things that Gregory finds, along with how it looks in hands.</summary>
internal sealed class EquipmentPrefab( bool isCamera ) : ResourceLoader<Mount>
{
	const string HandModel = "/Game/Model_Assets/Chars/Gregory/RIG_FazWatchHand";

	/// <summary>From the wrist to the bone that holds things, which only the skeleton has, and to the socket on it.</summary>
	static readonly Transform prop = new( new( 1.4f, 0, 0 ), Space.Rotate( new( 0.70711f, 0, 0, 0.70711f ) ) );

	PrefabFile prefab;

	string Title => isCamera ? "Faz-Camera" : "Fazer Blaster";
	string ItemPath => isCamera ? "/Game/Model_Assets/SetsProps/MOD_Freddy_Camera_02" : "/Game/Model_Assets/CharsProps/MOD_PistolRay";

	/// <summary>What the animations of hands call it.</summary>
	string ClipName => isCamera ? "Flashbeacon" : "FAZERGUN";

	/// <summary>Where the game puts the model on the socket.</summary>
	Transform Place => isCamera ? Space.Place( new( new( 10, 0, 0 ), new Rotation( 0, 0, 0.70711f, 0.70711f ) ) ) : Space.Place( new( new( 5.81f, 0, 3.79f ), Rotation.Identity ) );

	/// <summary>Where light comes out, from the socket too.</summary>
	Vector3 Muzzle => Space.Position( isCamera ? new( 0, 10, 12.1f ) : new( 15.51f, 0, 5.92f ) );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.PrefabFile;
		return name is "view.prefab" or "held.prefab" ? new Appearance( this, name == "view.prefab" ) : null;
	}

	protected override object Load()
	{
		if ( Host.PathOf( ItemPath ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
			.WithMetadata( "Description", isCamera ? "Its flash stuns animatronics." : "Stuns animatronics, for longer if it hits their eyes." );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title );
			go.Tags.Add( "nocollide_props" );
			var pickup = new GameObject( go, true, "Pickup model" ).AddComponent<ModelRenderer>();
			pickup.Model = model;
			var solid = go.AddComponent<BoxCollider>();
			solid.Center = model.Bounds.Center;
			solid.Scale = model.Bounds.Size;
			var trigger = new GameObject( go, true, "Pickup trigger" );
			trigger.Tags.Add( "trigger" );
			var area = trigger.AddComponent<SphereCollider>();
			area.Radius = 24;
			area.IsTrigger = true;
			go.AddComponent<Rigidbody>();
			Equipment item = isCamera ? go.AddComponent<FazCamera>() : go.AddComponent<FazerBlaster>();
			item.PickupRenderer = pickup;
			item.DisplayName = Title;
			item.PreferredSlot = isCamera ? 5 : 1;
			item.HoldType = WeaponHolds.Pistol;
			item.ViewModelPrefab = GameObject.GetPrefab( $"{Path}/view.prefab" );
			item.WorldModelPrefab = GameObject.GetPrefab( $"{Path}/held.prefab" );
			item.PrimaryDelay = 0.35f;
			item.PrimaryAutomatic = false;
			item.DeployTime = 0.5f;
			item.UsesAmmo = item.UsesClips = !isCamera;
			if ( isCamera )
			{
				item.UseSounds = Host.SoundPaths( "Play_Gregory_FlashBeacon_Trigger" );
				item.EmptySounds = Host.SoundPaths( "Play_sfx_fazcam_trigger_click" );
				item.ChargedSounds = Host.SoundPaths( "Play_sfx_fazcam_recharge" );
			}
			else
			{
				item.ClipMaxSize = 6;
				item.ReloadTime = 6;
				item.UseSounds = Host.SoundPaths( "Play_LazerTagGun_Shoot_3D" );
				if ( item.UseSounds.Count == 0 ) item.UseSounds = Host.SoundPaths( "Play_sfx_fazerblaster_recharge_singleBar" );
				item.ChargedSounds = Host.SoundPaths( "Play_sfx_fazerblaster_recharge_fullyCharged" );
			}
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}

	sealed class Appearance( EquipmentPrefab item, bool isView ) : ResourceLoader<Mount>
	{
		PrefabFile prefab;

		protected override object Load()
		{
			if ( Host.PathOf( item.ItemPath ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return null;
			var hand = isView && Host.PathOf( HandModel ) is { } handPath ? Model.Load( handPath ) : null;
			var builder = new PrefabBuilder().WithName( Path );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var go = new GameObject( true, isView ? "View model" : "Held model" );
				var held = new GameObject( go, true, "Item" );
				var visual = new GameObject( held, true, "Model" ) { LocalTransform = item.Place };
				var renderer = visual.AddComponent<ModelRenderer>();
				renderer.Model = model;
				var muzzle = new GameObject( held, true, "Muzzle" ) { LocalPosition = item.Muzzle };
				BaseWeaponModel appearance;
				if ( hand is not null )
				{
					var arm = new GameObject( go, true, "Hand" ).AddComponent<SkinnedModelRenderer>();
					arm.Model = hand;
					arm.UseAnimGraph = false;
					Overlay( arm );
					Overlay( renderer );
					var view = go.AddComponent<EquipmentView>();
					view.Item = item.ClipName;
					view.Held = held;
					view.Grip = prop;
					view.Renderer = arm;
					appearance = view;
				}
				else appearance = go.AddComponent<BaseWeaponModel>();
				appearance.MuzzleGameObject = muzzle;
				appearance.MuzzleEffect = null;
				appearance.TracerEffect = null;
				appearance.EjectBrass = null;
			}
			return prefab = builder.Create();
		}

		static void Overlay( ModelRenderer renderer )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		protected override void Shutdown()
		{
			if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
			prefab = null;
			base.Shutdown();
		}
	}
}
