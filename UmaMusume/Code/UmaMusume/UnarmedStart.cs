using Sandbox.Npcs;

namespace UmaUnity.UmaMusume;

/// <summary>
/// Starts a character unarmed unless the player who spawned her picked a weapon in the spawn menu. Her soldier keeps
/// its weapon choices, which the sandbox only arms from a pick when there are some, and this clears them before it would
/// pick one at random: on the host, as she is network spawned (this comes before the soldier on her object) or starts.
/// </summary>
[Title( "Uma Musume Unarmed Start" )]
[Category( "Uma Musume" )]
[Icon( "do_not_touch" )]
public sealed class UmaUnarmedStart : Component, Component.INetworkSpawn
{
	void INetworkSpawn.OnNetworkSpawn( Connection owner ) => Disarm();

	protected override void OnAwake() => Disarm();

	void Disarm()
	{
		if ( !Networking.IsHost || GetComponent<BaseCombatNpc>( true ) is not { } npc || npc.Weapon.IsValid() ) return;
		npc.WeaponChoices = [];
	}
}
