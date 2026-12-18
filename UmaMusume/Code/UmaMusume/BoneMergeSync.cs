namespace UmaUnity.UmaMusume;

/// <summary>
/// Copies a character's finished pose onto the models bone merged to her, such as the wound layers a gore addon lays
/// over a body that's been shot. The engine merges them as it animates her, before her arms are bent to the gun, her
/// head turned and her hair swung (<see cref="UmaWeaponPose"/>, <see cref="UmaLook"/>, <see cref="UmaSpringBones"/>),
/// so without this a copy shows the plain animation beside her: a second pair of arms, a second head.
/// </summary>
internal sealed class UmaBoneMergeSystem : GameObjectSystem<UmaBoneMergeSystem>
{
	public UmaBoneMergeSystem( Scene scene ) : base( scene )
	{
		// After every pose change of ours (the last, the head's turn, runs at 15).
		Listen( Stage.UpdateBones, 20, Merge, "UmaBoneMerge" );
	}

	readonly Dictionary<SkinnedModelRenderer, List<SkinnedModelRenderer>> children = [];

	void Merge()
	{
		children.Clear();
		foreach ( var renderer in Scene.GetAllComponents<SkinnedModelRenderer>() )
		{
			if ( !renderer.BoneMergeTarget.IsValid() ) continue;
			if ( !children.TryGetValue( renderer.BoneMergeTarget, out var list ) ) children[renderer.BoneMergeTarget] = list = [];
			list.Add( renderer );
		}

		foreach ( var target in children.Keys )
			if ( !target.BoneMergeTarget.IsValid() && IsCharacter( target.Model ) )
				MergeOnto( target );
	}

	void MergeOnto( SkinnedModelRenderer target )
	{
		if ( !children.TryGetValue( target, out var list ) || target.SceneModel is not { } parent || !parent.IsValid() ) return;
		foreach ( var child in list )
		{
			if ( child.SceneModel is not { } model || !model.IsValid() ) continue;
			model.Transform = parent.Transform;
			model.MergeBones( parent );
			MergeOnto( child );
		}
	}

	static bool IsCharacter( Model model ) =>
		model is not null && model.Name.StartsWith( "mount://umamusume/", StringComparison.OrdinalIgnoreCase );
}
