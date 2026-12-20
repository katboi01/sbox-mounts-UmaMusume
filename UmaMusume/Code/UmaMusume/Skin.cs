namespace UmaUnity.UmaMusume;

/// <summary>
/// Switches a character NPC between her skins from the sandbox's context menu. The menu offers a model's skins itself,
/// but only for a model on the object that is clicked, and an NPC's is on a child of it.
/// </summary>
[Title( "Uma Musume Skin" )]
[Category( "Uma Musume" )]
[Icon( "checkroom" )]
public sealed class UmaSkin : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	public enum Skins
	{
		Normal,

		/// <summary>Soaked and glossy, as in a race in the rain.</summary>
		Wet,

		/// <summary>Soaked and caked in mud, as after a race on a heavy track.</summary>
		Muddy,
	}

	[Property, ClientEditable]
	public Skins Skin
	{
		get => skin;
		set
		{
			skin = value;
			Apply();
		}
	}

	Skins skin;

	protected override void OnEnabled() => Apply();

	// A change reaches the other players by the NPC being sent again, which may set the renderer after this.
	protected override void OnValidate() => Apply();

	void Apply()
	{
		if ( !Renderer.IsValid() ) return;
		Renderer.MaterialGroup = skin switch
		{
			Skins.Wet => CharacterModel.WetSkin,
			Skins.Muddy => CharacterModel.MuddySkin,
			_ => CharacterModel.DrySkin,
		};
	}
}
