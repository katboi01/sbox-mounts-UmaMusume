namespace UnrealEngine4.SecurityBreach;

/// <summary>One of the things that Gregory finds in the game, along with how it looks in hands.</summary>
internal sealed class EquipmentPrefab( bool isCamera ) : ResourceLoader<Mount>
{
	const string HandsModel = "weapons/shared/first_person/v_first_person_arms_human.vmdl";

	PrefabFile prefab;

	string Title => isCamera ? "Faz-Camera" : "Fazer Blaster";
	string ItemPath => isCamera ? "/Game/Model_Assets/SetsProps/MOD_Freddy_Camera_02" : "/Game/Model_Assets/CharsProps/MOD_PistolRay";

	/// <summary>The weapon of s&amp;box that's held the same way. The camera goes between two hands.</summary>
	string Rig => isCamera ? "physgun" : "usp";

	/// <summary>Where the model is from the bone that holds that weapon.</summary>
	Transform Grip => isCamera ? new( new( -0.8f, 3.4f, -1.6f ), Rotation.FromYaw( 90 ) ) : new( new( 4.9f, 0, -0.4f ), Rotation.Identity );

	/// <summary>The camera would be too low to see its back.</summary>
	Vector3 ViewOffset => isCamera ? new( 1, 0, 1.5f ) : Vector3.Zero;

	float Kick => isCamera ? 0.4f : 0;

	/// <summary>Where the model is from the hand of someone else.</summary>
	Transform Place => isCamera ? new( new( 1, 0, -1 ), Rotation.FromYaw( 90 ) ) : new( new( 4.9f, 0, -0.4f ), Rotation.Identity );

	/// <summary>Where light comes out of the model.</summary>
	Vector3 Muzzle => isCamera ? new( 0, -3.3f, 3.5f ) : new( 6.2f, 0, 2.3f );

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
			item.HoldType = isCamera ? "camera" : WeaponHolds.Pistol;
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
			var builder = new PrefabBuilder().WithName( Path );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var go = new GameObject( true, isView ? "View model" : "Held model" );
				var held = new GameObject( go, true, "Item" );
				if ( !isView ) held.LocalTransform = item.Place;
				var renderer = held.AddComponent<ModelRenderer>();
				renderer.Model = model;
				var muzzle = new GameObject( held, true, "Muzzle" ) { LocalPosition = item.Muzzle };
				BaseWeaponModel appearance;
				if ( isView )
				{
					var pose = new GameObject( go, true, "Pose" ) { LocalPosition = item.ViewOffset }.AddComponent<SkinnedModelRenderer>();
					pose.Model = Model.Load( $"weapons/{item.Rig}/v_{item.Rig}.vmdl" );
					Overlay( pose );
					pose.RenderOptions.Overlay = false;
					var hands = new GameObject( pose.GameObject, true, "Hands" ).AddComponent<SkinnedModelRenderer>();
					hands.Model = Model.Load( HandsModel );
					hands.BoneMergeTarget = pose;
					hands.UseAnimGraph = false;
					Overlay( hands );
					Overlay( renderer );
					var view = go.AddComponent<EquipmentView>();
					view.Graph = $"weapons/{item.Rig}/animations/{item.Rig}.ag";
					view.Held = held;
					view.Grip = item.Grip;
					view.Kick = item.Kick;
					view.Hands = hands;
					view.Renderer = pose;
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
