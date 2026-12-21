using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace UnrealEngine4.SecurityBreach;

/// <summary>Keeps an NPC from seeing, hearing and walking for a while. Animatronics have a way of their own to be stunned.</summary>
[Title( "Blinded" ), Category( "Security Breach" )]
public sealed class Blinded : Component
{
	TimeUntil end;
	SensesLayer senses;

	/// <summary>Works on whatever NPC an object is a part of. Only the host can do this. Returns whether there was one.</summary>
	internal static bool Stun( GameObject target, float seconds )
	{
		if ( !Networking.IsHost || !target.IsValid() || target.GetComponentInParent<BaseNpc>() is not { Health: >= 1 } npc ) return false;
		if ( npc is AnimatronicNpc animatronic )
		{
			animatronic.Stun( seconds );
			return true;
		}
		var blinded = npc.GetOrAddComponent<Blinded>();
		blinded.end = Math.Max( blinded.end, seconds );
		if ( npc.Movement is { } movement ) movement.Stop();
		if ( npc.GetComponent<NavigationLayer>() is { } navigation ) navigation.HoldMovement( seconds );
		if ( npc.Senses is not { Enabled: true } layer ) return true;
		blinded.senses = layer;
		layer.Enabled = false;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && end <= 0 ) Destroy();
	}

	protected override void OnDestroy()
	{
		if ( senses.IsValid() ) senses.Enabled = true;
	}
}
